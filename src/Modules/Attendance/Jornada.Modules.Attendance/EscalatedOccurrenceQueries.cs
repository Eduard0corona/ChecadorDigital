using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance;

/// <summary>
/// The reads of the open and escalated occurrences of <c>att.MissingPunch</c> that the reconciliation of Notifications asks for through
/// <see cref="IAttendanceQueries"/> (RN-025, D59; BLK-F1-017 part 17d-3c), in the tenant of the context (the filter of EF and row-level security). Both read
/// the filtered index of the reconciliation, <c>IX_MissingPunch_Escalated (TenantId, EscalatedAtUtc, OccurrenceId) WHERE Status = 'Open' AND
/// EscalatedAtUtc IS NOT NULL</c> (06 ENT-MissingPunch, part 17d-3a): their predicate repeats its filter with constants, which is what lets SQL Server use a
/// filtered index (a parameter in its place would not), and a page goes in the order of its keys, so it is a seek from the cursor and no sort.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 17d-3c): a row still without an occurrence (written before the column, or by the code of the previous version while both run) is
/// left out of the pages and of the lookup. It cannot be escalated: 06 keeps the escalation off until the backfill has given every such row its
/// occurrence, and the escalation (part 17d-3b) publishes the occurrence of the row, which it needs. Once the backfill gives it <c>OccurrenceId = Id</c>,
/// it is read like any other. Reading it here as <c>?? Id</c> would put in the pages a key no event carries and that the backfill could still change.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 17d-3c): the lookup of one occurrence reads the same filtered index. Its key does not start with <c>OccurrenceId</c>, so the lookup
/// seeks the rows of the tenant in it and compares the occurrence of each: as many as the tenant has open and escalated, never its resolved or recent ones,
/// and without reading the rows until the one that matches. 06 lists no index by occurrence, and a new one is an <i>expand</i> migration (06 §9.1) of its
/// own if the volume asks for it.
/// </para>
/// <para>
/// An occurrence is open and escalated, or it is not: a reopening is another occurrence, not escalated (part 17d-3a), and a move keeps the occurrence and
/// its escalation together, so an occurrence that was escalated never reads open again once it closed. If two rows carry the same occurrence (the code of
/// the previous version can leave that behind, 06), the lookup reads the one escalated first, then by <c>Id</c>.
/// </para>
/// </remarks>
internal static class EscalatedOccurrenceQueries
{
    /// <summary>
    /// The open and escalated rows with an occurrence: the filter of <c>IX_MissingPunch_Escalated</c>, with constants (<see cref="AttendanceVocabulary.Open"/>
    /// is a constant, which EF writes as a literal), plus the occurrence.
    /// </summary>
    internal static IQueryable<MissingPunchRecord> Escalated(AttendanceDbContext context) =>
        context.MissingPunches.AsNoTracking()
            .Where(static row => row.Status == AttendanceVocabulary.Open && row.EscalatedAtUtc != null && row.OccurrenceId != null);

    /// <summary>
    /// A page of <see cref="Escalated"/>: within the window, strictly after the cursor in the order <c>(EscalatedAtUtc, OccurrenceId)</c> of SQL Server, and at
    /// most <paramref name="take"/> rows in that order. The cursor is a range on <c>EscalatedAtUtc</c> from it (the seek) and then the tie on the occurrence.
    /// </summary>
    internal static IQueryable<EscalatedRow> Page(AttendanceDbContext context, Interval escalated, EscalatedOccurrenceCursor? after, int take)
    {
        var rows = Escalated(context);
        if (escalated.HasStart)
        {
            var from = Column(escalated.Start);
            rows = rows.Where(row => row.EscalatedAtUtc >= from);
        }

        if (escalated.HasEnd)
        {
            var to = Column(escalated.End);
            rows = rows.Where(row => row.EscalatedAtUtc < to);
        }

        if (after is not null)
        {
            // An instant between two milliseconds is after every row escalated at or before it: from the next millisecond, whatever the occurrence.
            var at = Column(after.EscalatedAt);
            var occurrence = after.OccurrenceId;
            rows = Instant.FromDateTimeUtc(at) == after.EscalatedAt
                ? rows.Where(row => row.EscalatedAtUtc >= at && (row.EscalatedAtUtc > at || row.OccurrenceId > occurrence))
                : rows.Where(row => row.EscalatedAtUtc >= at);
        }

        return Project(rows.OrderBy(static row => row.EscalatedAtUtc).ThenBy(static row => row.OccurrenceId).Take(take));
    }

    /// <summary>The open and escalated row that carries <paramref name="occurrence"/>, if any.</summary>
    internal static IQueryable<EscalatedRow> Occurrence(AttendanceDbContext context, Guid occurrence) =>
        Project(Escalated(context).Where(row => row.OccurrenceId == occurrence).OrderBy(static row => row.EscalatedAtUtc).ThenBy(static row => row.Id).Take(1));

    /// <summary>The page of <see cref="IAttendanceQueries.ListEscalatedOccurrencesAsync"/>; one row more than the limit tells whether another page follows.</summary>
    public static async ValueTask<EscalatedOccurrencePage> ListAsync(
        AttendanceDbContext context,
        TenantId? tenant,
        Interval escalated,
        EscalatedOccurrenceCursor? after,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, EscalatedOccurrencePage.MaxLimit);
        RequireTenant(tenant);
        var rows = await Page(context, escalated, after, limit + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
        List<EscalatedOccurrence> occurrences = [.. rows.Take(limit).Select(static row => row.ToOccurrence())];
        return new EscalatedOccurrencePage(occurrences, rows.Count > limit ? occurrences[^1].Position : null);
    }

    /// <summary>The state of <see cref="IAttendanceQueries.GetEscalatedOccurrenceAsync"/>.</summary>
    public static async ValueTask<EscalatedOccurrenceState> GetAsync(
        AttendanceDbContext context,
        TenantId? tenant,
        Guid occurrence,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        RequireTenant(tenant);
        var row = await Occurrence(context, occurrence).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return row is null ? EscalatedOccurrenceState.Closed : EscalatedOccurrenceState.Open(row.ToOccurrence());
    }

    /// <summary>
    /// An instant as <c>EscalatedAtUtc</c> keeps it (06 §1: <c>datetime2(3)</c>): the first whole millisecond at or after it. The column is compared with that
    /// value exactly as with the instant (no row lies between the two), and the value goes as a parameter without a rounding of its own.
    /// </summary>
    internal static DateTime Column(Instant instant)
    {
        var millisecond = Instant.FromUnixTimeMilliseconds(instant.ToUnixTimeMilliseconds());
        return (millisecond < instant ? millisecond + Duration.FromMilliseconds(1) : millisecond).ToDateTimeUtc();
    }

    /// <summary>
    /// Fails without a tenant: the filter of EF and row-level security would return no row, which would read as every occurrence closed and let the
    /// caller drop notices that still stand (RN-025). It fails closed instead.
    /// </summary>
    private static void RequireTenant(TenantId? tenant)
    {
        if (tenant is null)
        {
            throw new InvalidOperationException("The occurrences of the missing punches are of one tenant: they are read inside the scope of a tenant.");
        }
    }

    private static IQueryable<EscalatedRow> Project(IQueryable<MissingPunchRecord> rows) =>
        rows.Select(static row => new EscalatedRow(
            row.Id, row.OccurrenceId!.Value, row.EmployeeId, row.WorkdayDate, row.MissingType, row.DetectedAtUtc, row.EscalatedAtUtc!.Value));

    /// <summary>The columns of a row that the contract carries: ids, the date, the type and two instants.</summary>
    internal sealed record EscalatedRow(
        Guid Id,
        Guid OccurrenceId,
        EmployeeId EmployeeId,
        DateOnly WorkdayDate,
        string MissingType,
        DateTime DetectedAtUtc,
        DateTime EscalatedAtUtc)
    {
        public EscalatedOccurrence ToOccurrence() => new(
            Id,
            OccurrenceId,
            EmployeeId,
            LocalDate.FromDateOnly(WorkdayDate),
            Enum.Parse<MissingPunchKind>(MissingType),
            Utc(DetectedAtUtc),
            Utc(EscalatedAtUtc));

        private static Instant Utc(DateTime utc) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
    }
}
