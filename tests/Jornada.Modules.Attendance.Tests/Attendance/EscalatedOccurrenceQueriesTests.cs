using Jornada.Application;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance.Tests.Attendance;

/// <summary>
/// The reads of the open and escalated occurrences for the reconciliation of Notifications (RN-025, D59; BLK-F1-017 part 17d-3c), as EF writes them for SQL
/// Server with no database (nothing connects): the filter of <c>IX_MissingPunch_Escalated</c> with literals, the order of its keys, the window and the
/// cursor, and the arguments they refuse. That they return the right rows under row-level security, and that SQL Server reads the filtered index, is in
/// <c>EscalatedOccurrencesTests</c> of the integration tests.
/// </summary>
public sealed class EscalatedOccurrenceQueriesTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000aaaa"));

    private static readonly Instant Noon = Instant.FromUtc(2027, 3, 12, 18, 0);

    [Fact]
    public void RN_025_a_page_repeats_the_filter_of_the_index_with_literals_and_goes_in_the_order_of_its_keys()
    {
        using var context = Context(Tenant);

        var sql = EscalatedOccurrenceQueries.Page(context, new Interval(Noon - Duration.FromHours(1), Noon), new EscalatedOccurrenceCursor(Noon - Duration.FromMinutes(30), Guid.NewGuid()), 11)
            .ToQueryString();

        sql.ShouldSatisfyAllConditions(
            () => sql.ShouldContain("[m].[Status] = 'Open'", customMessage: "a literal, which matches the filter of the index; a parameter would not"),
            () => sql.ShouldContain("[m].[EscalatedAtUtc] IS NOT NULL"),
            () => sql.ShouldContain("[m].[OccurrenceId] IS NOT NULL"),
            () => sql.ShouldContain("[m].[EscalatedAtUtc] >= @from"),
            () => sql.ShouldContain("[m].[EscalatedAtUtc] < @to"),
            () => sql.ShouldContain("[m].[EscalatedAtUtc] >= @at AND ([m].[EscalatedAtUtc] > @at OR [m].[OccurrenceId] > @occurrence)"),
            () => sql.ShouldContain("ORDER BY [m].[EscalatedAtUtc], [m].[OccurrenceId]"),
            () => sql.ShouldContain("TOP(@p)"),
            () => sql.ShouldNotContain("RowVersion", customMessage: "only the columns of the contract"));
    }

    [Fact]
    public void RN_025_the_backup_pass_from_the_beginning_has_no_bound_and_no_cursor()
    {
        using var context = Context(Tenant);

        var sql = EscalatedOccurrenceQueries.Page(context, new Interval(null, null), after: null, 11).ToQueryString();

        sql.ShouldContain("[m].[Status] = 'Open' AND [m].[EscalatedAtUtc] IS NOT NULL AND [m].[OccurrenceId] IS NOT NULL");
        sql.ShouldNotContain("@from");
        sql.ShouldNotContain("@to");
        sql.ShouldNotContain("@at");
    }

    [Fact]
    public void RN_025_the_lookup_of_an_occurrence_reads_the_same_filter_by_its_occurrence()
    {
        using var context = Context(Tenant);

        var sql = EscalatedOccurrenceQueries.Occurrence(context, Guid.NewGuid()).ToQueryString();

        sql.ShouldContain("[m].[Status] = 'Open' AND [m].[EscalatedAtUtc] IS NOT NULL AND [m].[OccurrenceId] IS NOT NULL AND [m].[OccurrenceId] = @occurrence");
        sql.ShouldContain("TOP(@p)");
    }

    [Fact]
    public void RN_025_an_instant_is_compared_at_the_first_millisecond_at_or_after_it_as_the_column_keeps_it()
    {
        var exact = Instant.FromUtc(2027, 3, 12, 18, 0, 0) + Duration.FromMilliseconds(250);

        EscalatedOccurrenceQueries.Column(exact).ShouldBe(exact.ToDateTimeUtc());
        EscalatedOccurrenceQueries.Column(exact + Duration.FromNanoseconds(1)).ShouldBe((exact + Duration.FromMilliseconds(1)).ToDateTimeUtc());
        EscalatedOccurrenceQueries.Column(exact + Duration.FromTicks(9_999)).ShouldBe((exact + Duration.FromMilliseconds(1)).ToDateTimeUtc());
        EscalatedOccurrenceQueries.Column(exact).Kind.ShouldBe(DateTimeKind.Utc);
    }

    [Fact]
    public void RN_025_a_cursor_between_two_milliseconds_starts_at_the_next_one_whatever_its_occurrence()
    {
        using var context = Context(Tenant);

        var sql = EscalatedOccurrenceQueries.Page(context, new Interval(null, null), new EscalatedOccurrenceCursor(Noon + Duration.FromTicks(1), Guid.NewGuid()), 11)
            .ToQueryString();

        sql.ShouldContain("[m].[EscalatedAtUtc] >= @at");
        sql.ShouldNotContain("@occurrence");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(EscalatedOccurrencePage.MaxLimit + 1)]
    public async Task RN_025_a_page_is_bounded(int limit)
    {
        await using var context = Context(Tenant);

        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () =>
            await EscalatedOccurrenceQueries.ListAsync(context, Tenant, new Interval(null, null), null, limit, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SEC_002_without_a_tenant_in_the_scope_it_fails_instead_of_reading_every_occurrence_as_closed()
    {
        await using var context = Context(tenant: null);

        await Should.ThrowAsync<InvalidOperationException>(async () =>
            await EscalatedOccurrenceQueries.ListAsync(context, null, new Interval(null, null), null, 10, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(async () =>
            await EscalatedOccurrenceQueries.GetAsync(context, null, Guid.NewGuid(), TestContext.Current.CancellationToken));
    }

    private static AttendanceDbContext Context(TenantId? tenant) =>
        new(AttendanceDatabase.Options("Server=design-time;Database=jornada"), new OneTenant(tenant));

    private sealed class OneTenant(TenantId? tenant) : ITenantContext
    {
        public TenantId? TenantId => tenant;
    }
}
