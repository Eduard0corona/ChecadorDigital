using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// The filter of legal holds the pipeline gives each handler (BLK-F1-033 part 33c-2a): <c>IsHeld()</c> bound to the tenant and the category of the
/// operation, counting the questions and the "held" answers, and failing closed when the question cannot be answered (D28).
/// </summary>
public sealed class LegalHoldFilterTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0193b7a0-0000-7000-8000-00000000f001"));
    private static readonly PersonalDataSubject Ana = PersonalDataSubject.Of(EmployeeId.From(Guid.Parse("0193b7a0-0000-7000-8000-000000000001")));
    private static readonly PersonalDataSubject Bruno = PersonalDataSubject.Of(EmployeeId.From(Guid.Parse("0193b7a0-0000-7000-8000-000000000002")));
    private static readonly DateInterval March = new(new LocalDate(2026, 3, 1), new LocalDate(2026, 3, 31));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task D28_the_filter_asks_for_the_tenant_and_category_of_the_operation_and_counts_the_questions_and_the_holds()
    {
        var hold = LegalHoldVerdict.CoveredBy([Guid.CreateVersion7()]);
        var queries = new Queries((subject, _) => subject == Ana ? hold : LegalHoldVerdict.NotHeld);
        var filter = new LegalHoldFilter(queries, Tenant, DataCategory.Location, NullLogger.Instance);

        (await filter.IsHeldAsync(Ana, March, Token)).ShouldBe(hold);
        (await filter.IsHeldAsync(Bruno, null, Token)).ShouldBe(LegalHoldVerdict.NotHeld);

        filter.Asked.ShouldBe(2);
        filter.Held.ShouldBe(1);
        queries.Calls.ShouldBe([(Tenant, Ana, DataCategory.Location, (DateInterval?)March), (Tenant, Bruno, DataCategory.Location, null)]);
    }

    [Fact]
    public async Task D28_a_question_that_cannot_be_answered_holds_the_datum_and_a_cancellation_is_not_an_answer()
    {
        var filter = new LegalHoldFilter(
            new Queries(static (_, _) => throw new TimeoutException("The database did not answer.")), Tenant, DataCategory.Network, NullLogger.Instance);
        (await filter.IsHeldAsync(Ana, null, Token)).ShouldBe(LegalHoldVerdict.Unevaluated);
        LegalHoldVerdict.Unevaluated.IsHeld.ShouldBeTrue();
        LegalHoldVerdict.Unevaluated.Reason.ShouldBe(LegalHoldReason.EvaluationFailed);

        var nothing = new LegalHoldFilter(new Queries(static (_, _) => null!), Tenant, DataCategory.Network, NullLogger.Instance);
        (await nothing.IsHeldAsync(Ana, null, Token)).ShouldBe(LegalHoldVerdict.Unevaluated, "no answer is no permission");
        (filter.Held, nothing.Held).ShouldBe((1, 1));

        var cancelled = new LegalHoldFilter(new Queries(static (_, token) => throw new OperationCanceledException(token)), Tenant, DataCategory.Network, NullLogger.Instance);
        await Should.ThrowAsync<OperationCanceledException>(async () => await cancelled.IsHeldAsync(Ana, null, Token));
        cancelled.Held.ShouldBe(0, "the operation ends, nothing is decided");
    }

    private sealed class Queries(Func<PersonalDataSubject, CancellationToken, LegalHoldVerdict> answer) : ILegalHoldQueries
    {
        public List<(TenantId, PersonalDataSubject, DataCategory, DateInterval?)> Calls { get; } = [];

        public ValueTask<LegalHoldVerdict> IsHeldAsync(
            TenantId tenant, PersonalDataSubject subject, DataCategory category, DateInterval? dataDays, CancellationToken cancellationToken)
        {
            Calls.Add((tenant, subject, category, dataDays));
            return ValueTask.FromResult(answer(subject, cancellationToken));
        }

        public ValueTask<bool> HasAnyHoldAsync(TenantId tenant, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The filter never asks at the level of the tenant.");
    }
}
