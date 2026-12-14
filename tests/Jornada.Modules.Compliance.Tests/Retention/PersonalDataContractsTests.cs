using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// The contract per category of D56 (<see cref="IPersonalDataHandler"/> and <see cref="IRetentionHandler"/>, BLK-F1-033 part 33c-1): what the pipeline
/// and a handler exchange carries ids, enumerations and digests only, each validated where it is built, and its vocabularies are those of the purge log
/// and of the ARCO matrix.
/// </summary>
public sealed class PersonalDataContractsTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0193b7a0-0000-7000-8000-00000000f001"));
    private static readonly EmployeeId Worker = EmployeeId.From(Guid.Parse("0193b7a0-0000-7000-8000-000000000001"));
    private static readonly UserId User = UserId.From(Guid.Parse("0193b7a0-0000-7000-8000-00000000c001"));
    private static readonly byte[] Digest = [.. Enumerable.Range(0, 32).Select(static value => (byte)value)];

    [Fact]
    public void PRV_025_the_media_and_the_actions_are_the_values_of_the_purge_log_and_the_access_adds_only_its_delivery()
    {
        Enum.GetNames<PersonalDataMedium>().ShouldBe(Enum.GetNames<PurgeLogStore>(), "06 ENT-PurgeLogEntry Store, in its order");
        Enum.GetNames<PersonalDataAction>().ShouldBe([.. Enum.GetNames<PurgeLogAction>(), nameof(PersonalDataAction.Delivered)], "06 Action, then the access");
    }

    [Fact]
    public void D56_each_ground_a_handler_declares_is_a_ground_of_the_ARCO_matrix_that_may_found_a_decision()
    {
        foreach (var ground in Enum.GetNames<PersonalDataGround>())
        {
            Enum.TryParse<ArcoGround>(ground, out var arco).ShouldBeTrue(ground);
            ArcoMatrix.IsLegalBasis(arco).ShouldBeTrue(ground);
            arco.ShouldNotBe(ArcoGround.LegalHold, "a legal hold depends on the case: the pipeline establishes it, never a handler");
        }
    }

    [Fact]
    public void D56_a_store_is_a_table_with_its_schema_or_a_container_never_free_text()
    {
        PersonalDataStore.Table("time.PunchLocation").ShouldBe(new PersonalDataStore(PersonalDataMedium.Sql, "time.PunchLocation"));
        PersonalDataStore.Table("identity.Users").ToString().ShouldBe("Sql:identity.Users");
        PersonalDataStore.Container("punch-selfies").ToString().ShouldBe("Blob:punch-selfies");

        foreach (var name in new[] { "PunchLocation", "Time.PunchLocation", "time.punchLocation", "time.Punch Location", "time.Punch;DROP", "", "t.Punch" })
        {
            Should.Throw<ArgumentException>(() => PersonalDataStore.Table(name), name);
        }

        foreach (var name in new[] { "ab", "Punch-Selfies", "punch--selfies", "-selfies", "selfies-", "punch_selfies", new string('a', 64) })
        {
            Should.Throw<ArgumentException>(() => PersonalDataStore.Container(name), name);
        }

        Should.Throw<ArgumentOutOfRangeException>(() => new PersonalDataStore((PersonalDataMedium)7, "time.PunchLocation"));
    }

    [Fact]
    public void D56_the_subject_is_a_worker_a_user_or_both_and_never_nobody()
    {
        PersonalDataSubject.Of(Worker).ShouldBe(new PersonalDataSubject(Worker, null));
        PersonalDataSubject.Of(User).User.ShouldBe(User);
        new PersonalDataSubject(Worker, User).Employee.ShouldBe(Worker);
        Should.Throw<ArgumentException>(() => new PersonalDataSubject(null, null));
    }

    [Fact]
    public void PRV_019_a_rectification_that_does_not_apply_says_why_and_only_it_does()
    {
        PersonalDataRectification.ByCorrectionEvent.ShouldBe(new PersonalDataRectification(RectificationRoute.CorrectionEvent));
        PersonalDataRectification.ByAuditedEdit.Ground.ShouldBeNull();
        PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum).Ground.ShouldBe(PersonalDataGround.CapturedTechnicalDatum);

        Should.Throw<ArgumentException>(() => new PersonalDataRectification(RectificationRoute.NotApplicable), "without its ground");
        Should.Throw<ArgumentException>(() => new PersonalDataRectification(RectificationRoute.AuditedEdit, PersonalDataGround.LegalObligation), "a ground it does not need");
        Should.Throw<ArgumentOutOfRangeException>(() => new PersonalDataRectification((RectificationRoute)9));
        Should.Throw<ArgumentOutOfRangeException>(() => PersonalDataRectification.NotApplicable((PersonalDataGround)9));
    }

    [Fact]
    public void PRV_025_an_outcome_is_a_count_and_the_SHA_256_of_the_ids_and_the_handler_cannot_change_it_after_returning_it()
    {
        var bytes = (byte[])Digest.Clone();
        var outcome = new PersonalDataOutcome(PersonalDataAction.HeldSkipped, Worker.Value, 3, bytes);
        bytes[0] = 0xFF;

        outcome.ItemsSha256.ToArray().ShouldBe(Digest, "a copy");
        outcome.ShouldBe(new PersonalDataOutcome(PersonalDataAction.HeldSkipped, Worker.Value, 3, Digest), "equal by the bytes of the digest");
        outcome.ShouldNotBe(new PersonalDataOutcome(PersonalDataAction.HeldSkipped, Worker.Value, 3, bytes));
        (outcome.Action, outcome.SubjectRef, outcome.ItemCount).ShouldBe((PersonalDataAction.HeldSkipped, (Guid?)Worker.Value, 3));
        new PersonalDataOutcome(PersonalDataAction.Deleted, null, 0, Digest).SubjectRef.ShouldBeNull("a set of several people, or nothing");

        Should.Throw<ArgumentOutOfRangeException>(() => new PersonalDataOutcome(PersonalDataAction.Deleted, null, -1, Digest));
        Should.Throw<ArgumentException>(() => new PersonalDataOutcome(PersonalDataAction.Deleted, null, 1, Digest.AsMemory(0, 31)));
        Should.Throw<ArgumentException>(() => new PersonalDataOutcome(PersonalDataAction.Deleted, Guid.Empty, 1, Digest));
        Should.Throw<ArgumentOutOfRangeException>(() => new PersonalDataOutcome((PersonalDataAction)99, null, 1, Digest));
    }

    [Fact]
    public void D56_an_operation_that_does_not_apply_to_the_category_is_declared_with_its_ground_instead_of_omitted()
    {
        var applied = PersonalDataResult.Of(new PersonalDataOutcome(PersonalDataAction.Blocked, Worker.Value, 2, Digest));
        applied.Applies.ShouldBeTrue();
        applied.Outcomes.Count.ShouldBe(1);
        PersonalDataResult.Of().Outcomes.ShouldBeEmpty("nothing matched");

        var refused = PersonalDataResult.NotApplicable(PersonalDataGround.SecurityAndIntegrity);
        (refused.Applies, refused.NotApplicableGround, refused.Outcomes.Count).ShouldBe((false, (PersonalDataGround?)PersonalDataGround.SecurityAndIntegrity, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => PersonalDataResult.NotApplicable((PersonalDataGround)9));
        Should.Throw<ArgumentException>(() => PersonalDataResult.Of([null!]));
    }

    [Fact]
    public void PRV_023_a_run_selects_by_the_age_of_the_data_or_by_the_people_whose_term_ended_and_carries_the_filter_of_holds()
    {
        var filter = new NoHolds();
        var byAge = new RetentionContext(
            Tenant, Guid.CreateVersion7(), RetentionMeasure.Delete, new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 9, 1, 6, 0)), dryRun: true, filter);
        byAge.Selection.ShouldBeOfType<RetentionSelection.RecordedBefore>().Cutoff.ShouldBe(Instant.FromUtc(2026, 9, 1, 6, 0));
        (byAge.DryRun, byAge.LegalHolds).ShouldBe((true, (ILegalHoldFilter)filter));

        var byPeople = new RetentionSelection.OfSubjects(PersonalDataSubject.Of(Worker));
        byPeople.Subjects.ShouldBe([PersonalDataSubject.Of(Worker)]);
        Should.Throw<ArgumentException>(() => new RetentionSelection.OfSubjects());
        Should.Throw<ArgumentException>(() => new RetentionContext(Tenant, Guid.Empty, RetentionMeasure.Block, byPeople, dryRun: false, filter));
        Should.Throw<ArgumentOutOfRangeException>(() => new RetentionContext(Tenant, Guid.CreateVersion7(), (RetentionMeasure)5, byPeople, dryRun: false, filter));
        Should.Throw<ArgumentNullException>(() => new RetentionContext(Tenant, Guid.CreateVersion7(), RetentionMeasure.Block, byPeople, dryRun: false, null!));
    }

    [Fact]
    public void PRV_020_an_operation_of_a_titular_names_its_request_its_titular_and_the_filter_of_holds()
    {
        var request = Guid.CreateVersion7();
        var context = new PersonalDataContext(Tenant, request, PersonalDataSubject.Of(Worker), dryRun: false, new NoHolds());
        (context.Tenant, context.ArcoRequestId, context.Subject.Employee).ShouldBe((Tenant, request, (EmployeeId?)Worker));

        Should.Throw<ArgumentException>(() => new PersonalDataContext(Tenant, Guid.Empty, PersonalDataSubject.Of(Worker), dryRun: false, new NoHolds()));
        Should.Throw<ArgumentNullException>(() => new PersonalDataContext(Tenant, request, null!, dryRun: false, new NoHolds()));
    }

    [Fact]
    public void D28_a_verdict_is_held_unless_no_hold_covers_the_datum_and_a_covering_one_names_its_holds()
    {
        LegalHoldVerdict.NotHeld.IsHeld.ShouldBeFalse();
        LegalHoldVerdict.Unresolved.IsHeld.ShouldBeTrue();
        var hold = Guid.CreateVersion7();
        LegalHoldVerdict.CoveredBy(hold).ShouldSatisfyAllConditions(
            verdict => verdict.IsHeld.ShouldBeTrue(),
            verdict => verdict.Reason.ShouldBe(LegalHoldReason.CoveredByHold),
            verdict => verdict.Holds.ShouldBe([hold]));
        LegalHoldVerdict.CoveredBy(hold).ShouldBe(LegalHoldVerdict.CoveredBy([hold]), "equal by the holds it names, in their order");
        LegalHoldVerdict.CoveredBy(hold, Guid.CreateVersion7()).ShouldNotBe(LegalHoldVerdict.CoveredBy(hold));
        Should.Throw<ArgumentException>(() => LegalHoldVerdict.CoveredBy());
        Should.Throw<ArgumentException>(() => LegalHoldVerdict.CoveredBy(Guid.Empty));
    }

    private sealed class NoHolds : ILegalHoldFilter
    {
        public ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken) =>
            ValueTask.FromResult(LegalHoldVerdict.NotHeld);
    }
}
