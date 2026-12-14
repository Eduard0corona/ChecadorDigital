using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// The legal hold of D28 limited by D56 (06 ENT-LegalHold, PRV-025, RF-AUT-008): what a draft needs, its life, and the rule of <c>IsHeld()</c> that every
/// suppression evaluates first (TST-073, TST-098 (d)).
/// </summary>
public sealed class LegalHoldsTests
{
    private static readonly Guid SiteA = Guid.Parse("0193b7a0-0000-7000-8000-00000000a001");
    private static readonly Guid SiteB = Guid.Parse("0193b7a0-0000-7000-8000-00000000a002");
    private static readonly Guid EmployerX = Guid.Parse("0193b7a0-0000-7000-8000-00000000e001");
    private static readonly Guid EmployerY = Guid.Parse("0193b7a0-0000-7000-8000-00000000e002");
    private static readonly Guid Tenant = Guid.Parse("0193b7a0-0000-7000-8000-00000000f001");
    private static readonly UserId Hr = UserId.From(Guid.Parse("0193b7a0-0000-7000-8000-00000000c001"));
    private static readonly UserId Admin = UserId.From(Guid.Parse("0193b7a0-0000-7000-8000-00000000c002"));
    private static readonly Instant PlacedAt = Instant.FromUtc(2027, 2, 1, 17, 0);

    /// <summary>
    /// Hired by employer X on 2026-01-01 and terminated on 2026-06-30 (inclusive), hired again by employer Y on 2026-08-01; adscribed to work site A until
    /// 2026-03-31 and to work site B from 2026-04-01.
    /// </summary>
    private static readonly EmployeePlacements Worker = new(
        EmployeeId.From(Guid.Parse("0193b7a0-0000-7000-8000-000000000001")),
        [
            new EmploymentPeriod(Guid.NewGuid(), EmployerX, new LocalDate(2026, 1, 1), new LocalDate(2026, 6, 30)),
            new EmploymentPeriod(Guid.NewGuid(), EmployerY, new LocalDate(2026, 8, 1), null),
        ],
        [
            new AdscriptionPeriod(SiteA, "America/Mexico_City", new LocalDate(2026, 1, 1), new LocalDate(2026, 4, 1)),
            new AdscriptionPeriod(SiteB, "America/Mexico_City", new LocalDate(2026, 4, 1), null),
        ],
        [],
        [],
        []);

    /// <summary>Another person of the same tenant, always at work site B with employer Y.</summary>
    private static readonly EmployeePlacements Colleague = new(
        EmployeeId.From(Guid.Parse("0193b7a0-0000-7000-8000-000000000002")),
        [new EmploymentPeriod(Guid.NewGuid(), EmployerY, new LocalDate(2025, 1, 1), null)],
        [new AdscriptionPeriod(SiteB, "America/Mexico_City", new LocalDate(2025, 1, 1), null)],
        [],
        [],
        []);

    [Fact]
    public void D56_a_draft_with_its_scope_categories_case_reference_and_reason_has_no_problems()
    {
        LegalHolds.Check(Draft(LegalHoldScopeType.Employee, Worker.Employee.Value, [DataCategory.TimeRecord])).ShouldBeEmpty();
        LegalHolds.Check(Draft(LegalHoldScopeType.Tenant, Tenant, [.. Enum.GetValues<DataCategory>()], new LocalDate(2026, 1, 1), new LocalDate(2026, 1, 1)))
            .ShouldBeEmpty("a one-day period, and every category named explicitly");
        LegalHolds.Check(Draft(LegalHoldScopeType.WorkSite, SiteA, [DataCategory.Selfie]) with { CaseReference = new string('x', 120), Reason = new string('y', 400) })
            .ShouldBeEmpty("the lengths of the columns of 06");
    }

    [Fact]
    public void D56_a_hold_without_categories_is_refused_instead_of_freezing_everything_or_nothing()
    {
        LegalHolds.Check(Draft(LegalHoldScopeType.Employee, Worker.Employee.Value, [])).ShouldBe([LegalHoldProblem.CategoriesMissing]);
        LegalHolds.Check(Draft(LegalHoldScopeType.Employee, Worker.Employee.Value, [(DataCategory)99])).ShouldBe([LegalHoldProblem.CategoryUnknown]);
        Should.Throw<ArgumentException>(() => LegalHolds.Place(Guid.NewGuid(), Draft(LegalHoldScopeType.Employee, Worker.Employee.Value, []), Hr, PlacedAt));
    }

    [Fact]
    public void D28_a_draft_needs_a_subject_an_ordered_period_a_case_reference_and_a_reason()
    {
        LegalHolds.Check(Draft(LegalHoldScopeType.Employer, Guid.Empty, [DataCategory.TimeRecord])).ShouldBe([LegalHoldProblem.ScopeMissing]);
        LegalHolds.Check(Draft((LegalHoldScopeType)9, EmployerX, [DataCategory.TimeRecord])).ShouldBe([LegalHoldProblem.ScopeTypeUnknown]);
        LegalHolds.Check(Draft(LegalHoldScopeType.Employer, EmployerX, [DataCategory.TimeRecord], new LocalDate(2026, 3, 1), new LocalDate(2026, 2, 28)))
            .ShouldBe([LegalHoldProblem.PeriodInverted]);

        var draft = Draft(LegalHoldScopeType.Employer, EmployerX, [DataCategory.TimeRecord]);
        LegalHolds.Check(draft with { CaseReference = " " }).ShouldBe([LegalHoldProblem.CaseReferenceMissing]);
        LegalHolds.Check(draft with { CaseReference = new string('x', 121) }).ShouldBe([LegalHoldProblem.CaseReferenceTooLong]);
        LegalHolds.Check(draft with { Reason = "" }).ShouldBe([LegalHoldProblem.ReasonMissing]);
        LegalHolds.Check(draft with { Reason = new string('y', 401) }).ShouldBe([LegalHoldProblem.ReasonTooLong]);
        LegalHolds.Check(Draft(LegalHoldScopeType.Employer, Guid.Empty, []) with { CaseReference = "", Reason = "" })
            .ShouldBe([LegalHoldProblem.ScopeMissing, LegalHoldProblem.CategoriesMissing, LegalHoldProblem.CaseReferenceMissing, LegalHoldProblem.ReasonMissing]);
        Should.Throw<ArgumentException>(() => LegalHolds.Place(Guid.Empty, draft, Hr, PlacedAt));
    }

    [Fact]
    public void D56_the_categories_of_a_placed_hold_cannot_change_afterwards()
    {
        // The draft holds this very set (no copy), so a later change to it reaches what Place received.
        var categories = new HashSet<DataCategory> { DataCategory.Selfie };
        var draft = new LegalHoldDraft(
            new LegalHoldScope(LegalHoldScopeType.Employee, Worker.Employee.Value, categories), "Exp. 123/2027 JFCA", "Demanda por horas extra");
        var hold = LegalHolds.Place(Guid.NewGuid(), draft, Hr, PlacedAt);
        categories.Add(DataCategory.TimeRecord);

        draft.Scope.Categories.ShouldContain(DataCategory.TimeRecord);

        hold.Scope.Categories.ShouldBe([DataCategory.Selfie]);
        hold.Status.ShouldBe(LegalHoldStatus.Active);
        hold.PlacedBy.ShouldBe(Hr);
    }

    [Fact]
    public void D28_a_person_with_no_adscriptions_or_employments_is_held_by_a_work_site_or_legal_entity_hold_instead_of_freed()
    {
        var unplaced = Worker with { Employments = [], Adscriptions = [] };
        var onSite = Place(LegalHoldScopeType.WorkSite, SiteA, [DataCategory.Selfie]);
        var onEmployer = Place(LegalHoldScopeType.Employer, EmployerX, [DataCategory.Selfie]);

        LegalHolds.Covers(onSite, unplaced, DataCategory.Selfie, Day(2026, 3, 2), PlacedAt).ShouldBeTrue();
        LegalHolds.Covers(onEmployer, unplaced, DataCategory.Selfie, Day(2026, 3, 2), PlacedAt).ShouldBeTrue();
        LegalHolds.IsHeld([onSite], Worker with { Adscriptions = [] }, DataCategory.Selfie, Day(2026, 9, 1), PlacedAt).ShouldBeTrue();
        LegalHolds.IsHeld([onEmployer], Worker with { Employments = [] }, DataCategory.Selfie, Day(2026, 9, 1), PlacedAt).ShouldBeTrue();

        // Still only the categories it names, and a person who can be placed elsewhere on those days stays free.
        LegalHolds.Covers(onSite, unplaced, DataCategory.Location, Day(2026, 3, 2), PlacedAt).ShouldBeFalse();
        LegalHolds.Covers(onSite, Worker, DataCategory.Selfie, Day(2026, 9, 1), PlacedAt).ShouldBeFalse();
        LegalHolds.Covers(onEmployer, Worker, DataCategory.Selfie, Day(2026, 9, 1), PlacedAt).ShouldBeFalse();
    }

    [Fact]
    public void D28_a_datum_on_a_day_the_person_cannot_be_placed_is_held_by_a_work_site_or_legal_entity_hold()
    {
        // At site A until 2026-03-31, at site B from 2026-04-10: nobody can place the person from 04-01 to 04-09.
        var withGap = Worker with
        {
            Adscriptions =
            [
                new AdscriptionPeriod(SiteA, "America/Mexico_City", new LocalDate(2026, 1, 1), new LocalDate(2026, 4, 1)),
                new AdscriptionPeriod(SiteB, "America/Mexico_City", new LocalDate(2026, 4, 10), null),
            ],
        };
        var onSiteA = Place(LegalHoldScopeType.WorkSite, SiteA, [DataCategory.Selfie]);
        var onSiteB = Place(LegalHoldScopeType.WorkSite, SiteB, [DataCategory.Selfie]);
        var onEmployerY = Place(LegalHoldScopeType.Employer, EmployerY, [DataCategory.Selfie]);

        LegalHolds.Covers(onSiteA, withGap, DataCategory.Selfie, Day(2026, 4, 5), PlacedAt).ShouldBeTrue("in the gap: it may come from site A");
        LegalHolds.Covers(onSiteB, withGap, DataCategory.Selfie, Day(2026, 4, 5), PlacedAt).ShouldBeTrue("in the gap: it may come from site B");
        LegalHolds.Covers(onSiteA, withGap, DataCategory.Selfie, Days(2026, 4, 8, 2026, 4, 12), PlacedAt).ShouldBeTrue("one of its days is in the gap");
        LegalHolds.Covers(onSiteA, withGap, DataCategory.Selfie, Day(2026, 4, 10), PlacedAt).ShouldBeFalse("placed at site B that day");
        LegalHolds.Covers(onSiteA, withGap, DataCategory.Selfie, Day(2025, 12, 31), PlacedAt).ShouldBeTrue("before any adscription");
        LegalHolds.Covers(onEmployerY, Worker, DataCategory.Selfie, Day(2026, 7, 15), PlacedAt).ShouldBeTrue("between two relations");
        LegalHolds.Covers(onEmployerY, Worker, DataCategory.Selfie, Day(2026, 3, 2), PlacedAt).ShouldBeFalse("placed with employer X that day");
        LegalHolds.Covers(onSiteA, withGap, DataCategory.Selfie, null, PlacedAt).ShouldBeTrue("a datum without days of its own: ever at site A");
        LegalHolds.Covers(onEmployerY, Worker with { Employments = [Worker.Employments[0]] }, DataCategory.Selfie, null, PlacedAt)
            .ShouldBeFalse("a datum without days of its own and never with employer Y");
    }

    [Fact]
    public void D56_TST_098_d_a_hold_covers_only_the_categories_it_names()
    {
        var hold = Place(LegalHoldScopeType.Employee, Worker.Employee.Value, [DataCategory.Selfie, DataCategory.Location]);
        var day = Day(2026, 5, 4);

        LegalHolds.Covers(hold, Worker, DataCategory.Selfie, day, PlacedAt).ShouldBeTrue("IsHeld() stops even the suppression of the selfies");
        LegalHolds.Covers(hold, Worker, DataCategory.Location, day, PlacedAt).ShouldBeTrue();
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, day, PlacedAt).ShouldBeFalse("never everything of a person by default");
        LegalHolds.Covers(hold, Worker, DataCategory.Account, null, PlacedAt).ShouldBeFalse();
    }

    [Fact]
    public void PRV_025_a_hold_on_a_person_covers_that_person_and_nobody_else()
    {
        var hold = Place(LegalHoldScopeType.Employee, Worker.Employee.Value, [DataCategory.TimeRecord]);

        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 2, 10), PlacedAt).ShouldBeTrue();
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 7, 15), PlacedAt).ShouldBeTrue("between two relations it is still the person");
        LegalHolds.Covers(hold, Colleague, DataCategory.TimeRecord, Day(2026, 2, 10), PlacedAt).ShouldBeFalse();
    }

    [Fact]
    public void PRV_025_a_hold_on_a_work_site_covers_whoever_was_adscribed_to_it_on_the_days_of_the_datum()
    {
        var hold = Place(LegalHoldScopeType.WorkSite, SiteA, [DataCategory.TimeRecord]);

        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 3, 31), PlacedAt).ShouldBeTrue("the last day at site A");
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 4, 1), PlacedAt).ShouldBeFalse("ValidTo is exclusive: already at site B");
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Days(2026, 3, 30, 2026, 4, 2), PlacedAt).ShouldBeTrue("one of its days was at site A");
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, null, PlacedAt).ShouldBeTrue("a datum without a day of its own: the person was ever there");
        LegalHolds.Covers(hold, Colleague, DataCategory.TimeRecord, null, PlacedAt).ShouldBeFalse("never at site A");
        LegalHolds.Covers(Place(LegalHoldScopeType.WorkSite, SiteB, [DataCategory.TimeRecord]), Worker, DataCategory.TimeRecord, Day(2026, 4, 1), PlacedAt)
            .ShouldBeTrue();
    }

    [Fact]
    public void PRV_025_a_hold_on_a_legal_entity_covers_the_days_of_the_labour_relations_with_it()
    {
        var hold = Place(LegalHoldScopeType.Employer, EmployerX, [DataCategory.TimeRecord, DataCategory.Requests]);

        LegalHolds.Covers(hold, Worker, DataCategory.Requests, Day(2026, 1, 1), PlacedAt).ShouldBeTrue("the hire date");
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 6, 30), PlacedAt).ShouldBeTrue("the termination date is included");
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 7, 15), PlacedAt).ShouldBeTrue("between two relations nobody can place the person: held");
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 8, 5), PlacedAt).ShouldBeFalse("the relation of that day is with employer Y");
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, null, PlacedAt).ShouldBeTrue("a datum without a day of its own");
        LegalHolds.Covers(hold, Colleague, DataCategory.TimeRecord, null, PlacedAt).ShouldBeFalse("never with employer X");
    }

    [Fact]
    public void D28_a_hold_on_a_period_covers_the_data_of_its_days_both_ends_included()
    {
        var hold = Place(LegalHoldScopeType.Employee, Worker.Employee.Value, [DataCategory.TimeRecord], new LocalDate(2026, 2, 1), new LocalDate(2026, 2, 28));

        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 1, 31), PlacedAt).ShouldBeFalse();
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 2, 1), PlacedAt).ShouldBeTrue();
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 2, 28), PlacedAt).ShouldBeTrue();
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 3, 1), PlacedAt).ShouldBeFalse();
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Days(2026, 1, 26, 2026, 2, 1), PlacedAt).ShouldBeTrue("its last day is in the period");
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, null, PlacedAt).ShouldBeTrue("a datum without a day of its own is about every day");

        var upTo = Place(LegalHoldScopeType.Employee, Worker.Employee.Value, [DataCategory.TimeRecord], periodTo: new LocalDate(2026, 2, 28));
        LegalHolds.Covers(upTo, Worker, DataCategory.TimeRecord, Day(2020, 1, 1), PlacedAt).ShouldBeTrue("no lower bound");
        LegalHolds.Covers(upTo, Worker, DataCategory.TimeRecord, Day(2026, 3, 1), PlacedAt).ShouldBeFalse();

        var from = Place(LegalHoldScopeType.Employee, Worker.Employee.Value, [DataCategory.TimeRecord], periodFrom: new LocalDate(2026, 2, 1));
        LegalHolds.Covers(from, Worker, DataCategory.TimeRecord, Day(2026, 1, 31), PlacedAt).ShouldBeFalse();
        LegalHolds.Covers(from, Worker, DataCategory.TimeRecord, Day(2099, 12, 31), PlacedAt).ShouldBeTrue("no upper bound");
    }

    [Fact]
    public void D56_a_hold_on_a_work_site_and_a_period_needs_a_day_in_both()
    {
        // The worker left site A on 2026-03-31; the hold freezes what happened at site A from April on.
        var hold = Place(LegalHoldScopeType.WorkSite, SiteA, [DataCategory.TimeRecord], new LocalDate(2026, 4, 1), new LocalDate(2026, 12, 31));

        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 3, 15), PlacedAt).ShouldBeFalse("at site A, but before the period");
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, Day(2026, 5, 1), PlacedAt).ShouldBeFalse("in the period, but at site B");
        LegalHolds.Covers(hold, Worker, DataCategory.TimeRecord, null, PlacedAt).ShouldBeFalse("never at site A during the period");
    }

    [Fact]
    public void PRV_025_a_hold_on_the_tenant_covers_every_person_for_its_categories_only()
    {
        var hold = Place(LegalHoldScopeType.Tenant, Tenant, [DataCategory.Audit]);

        LegalHolds.Covers(hold, Worker, DataCategory.Audit, null, PlacedAt).ShouldBeTrue();
        LegalHolds.Covers(hold, Colleague, DataCategory.Audit, Day(2026, 9, 1), PlacedAt).ShouldBeTrue();
        LegalHolds.Covers(hold, Colleague, DataCategory.Selfie, Day(2026, 9, 1), PlacedAt).ShouldBeFalse();
    }

    [Fact]
    public void TST_073_RF_AUT_008_nothing_is_suppressed_while_the_hold_is_in_force_and_its_release_is_recorded()
    {
        var hold = Place(LegalHoldScopeType.Employee, Worker.Employee.Value, [.. Enum.GetValues<DataCategory>()]);
        var releasedAt = PlacedAt.Plus(Duration.FromDays(30));

        foreach (var category in Enum.GetValues<DataCategory>())
        {
            LegalHolds.Covers(hold, Worker, category, Day(2026, 2, 10), PlacedAt.Minus(Duration.FromTicks(1))).ShouldBeFalse("not placed yet");
            LegalHolds.Covers(hold, Worker, category, Day(2026, 2, 10), PlacedAt).ShouldBeTrue("from the instant it is placed");
        }

        LegalHolds.DecideRelease(hold, releasedAt, "Concluyó el juicio").ShouldBe(LegalHoldRefusal.None);
        var released = LegalHolds.Release(hold, Admin, releasedAt, "Concluyó el juicio");

        released.Status.ShouldBe(LegalHoldStatus.Released);
        released.Release.ShouldBe(new LegalHoldRelease(Admin, releasedAt, "Concluyó el juicio"));
        released.Scope.ShouldBe(hold.Scope, "releasing never changes what was frozen");
        LegalHolds.Covers(released, Worker, DataCategory.TimeRecord, Day(2026, 2, 10), releasedAt.Minus(Duration.FromTicks(1))).ShouldBeTrue();
        LegalHolds.Covers(released, Worker, DataCategory.TimeRecord, Day(2026, 2, 10), releasedAt).ShouldBeFalse("from its release on");
    }

    [Fact]
    public void D56_only_an_active_hold_is_reviewed_or_released_and_a_release_needs_its_reason()
    {
        var hold = Place(LegalHoldScopeType.Employee, Worker.Employee.Value, [DataCategory.TimeRecord]);
        var later = PlacedAt.Plus(Duration.FromHours(1));

        LegalHolds.DecideReview(hold, later).ShouldBe(LegalHoldRefusal.None);
        LegalHolds.DecideReview(hold, PlacedAt.Minus(Duration.FromSeconds(1))).ShouldBe(LegalHoldRefusal.BeforePlacement);
        LegalHolds.DecideRelease(hold, PlacedAt.Minus(Duration.FromSeconds(1)), "Motivo").ShouldBe(LegalHoldRefusal.BeforePlacement);
        LegalHolds.DecideRelease(hold, later, null).ShouldBe(LegalHoldRefusal.ReasonMissing);
        LegalHolds.DecideRelease(hold, later, "  ").ShouldBe(LegalHoldRefusal.ReasonMissing);
        LegalHolds.DecideRelease(hold, later, new string('y', 401)).ShouldBe(LegalHoldRefusal.ReasonTooLong);
        LegalHolds.DecideRelease(hold, later, new string('y', 400)).ShouldBe(LegalHoldRefusal.None);
        Should.Throw<InvalidOperationException>(() => LegalHolds.Release(hold, Admin, later, ""));

        var released = LegalHolds.Release(hold, Admin, later, "Motivo");
        LegalHolds.DecideReview(released, later).ShouldBe(LegalHoldRefusal.AlreadyReleased);
        LegalHolds.DecideRelease(released, later.Plus(Duration.FromDays(1)), "Otra vez").ShouldBe(LegalHoldRefusal.AlreadyReleased);
        Should.Throw<InvalidOperationException>(() => LegalHolds.Release(released, Admin, later, "Otra vez"));
    }

    [Fact]
    public void D28_PRV_025_IsHeld_is_true_when_any_hold_covers_and_names_the_ones_that_do_for_the_report()
    {
        var onSelfies = Place(LegalHoldScopeType.Employee, Worker.Employee.Value, [DataCategory.Selfie]);
        var onSiteA = Place(LegalHoldScopeType.WorkSite, SiteA, [DataCategory.Selfie, DataCategory.Location]);
        var onColleague = Place(LegalHoldScopeType.Employee, Colleague.Employee.Value, [DataCategory.Selfie]);
        var released = LegalHolds.Release(Place(LegalHoldScopeType.Tenant, Tenant, [DataCategory.Selfie]), Admin, PlacedAt, "Levantada");
        LegalHold[] holds = [onSelfies, onSiteA, onColleague, released];

        LegalHolds.Covering(holds, Worker, DataCategory.Selfie, Day(2026, 3, 2), PlacedAt).ShouldBe([onSelfies, onSiteA]);
        LegalHolds.Covering(holds, Worker, DataCategory.Location, Day(2026, 5, 2), PlacedAt).ShouldBeEmpty("site B, and the hold on the person is on selfies");
        LegalHolds.IsHeld(holds, Worker, DataCategory.Selfie, Day(2026, 5, 2), PlacedAt).ShouldBeTrue();
        LegalHolds.IsHeld(holds, Worker, DataCategory.Location, Day(2026, 5, 2), PlacedAt).ShouldBeFalse();
        LegalHolds.IsHeld([], Worker, DataCategory.Selfie, null, PlacedAt).ShouldBeFalse("without holds nothing is held");
    }

    [Fact]
    public void A_kind_of_scope_the_rule_does_not_know_freezes_instead_of_letting_a_suppression_through()
    {
        var unknown = new LegalHold(
            Guid.NewGuid(), new LegalHoldScope((LegalHoldScopeType)9, Guid.NewGuid(), new HashSet<DataCategory> { DataCategory.Selfie }), "Exp. 1/2027", "Motivo", Hr, PlacedAt);

        LegalHolds.Covers(unknown, Worker, DataCategory.Selfie, Day(2026, 3, 2), PlacedAt).ShouldBeTrue();
    }

    private static LegalHoldDraft Draft(
        LegalHoldScopeType type, Guid scopeId, IReadOnlyCollection<DataCategory> categories, LocalDate? periodFrom = null, LocalDate? periodTo = null) =>
        new(new LegalHoldScope(type, scopeId, categories.ToHashSet(), periodFrom, periodTo), "Exp. 123/2027 JFCA", "Demanda por horas extra");

    private static LegalHold Place(
        LegalHoldScopeType type, Guid scopeId, IReadOnlyCollection<DataCategory> categories, LocalDate? periodFrom = null, LocalDate? periodTo = null) =>
        LegalHolds.Place(Guid.NewGuid(), Draft(type, scopeId, categories, periodFrom, periodTo), Hr, PlacedAt);

    private static DateInterval Day(int year, int month, int day) => new(new LocalDate(year, month, day), new LocalDate(year, month, day));

    private static DateInterval Days(int fromYear, int fromMonth, int fromDay, int toYear, int toMonth, int toDay) =>
        new(new LocalDate(fromYear, fromMonth, fromDay), new LocalDate(toYear, toMonth, toDay));
}
