using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// <c>IsHeld()</c> over the stored holds (BLK-F1-033 part 33c-1; D28, D56, PRV-025): the rows become the holds of 33a-1 and its pure rule decides, and
/// whatever cannot be read as it should holds the datum (it fails closed) and is reported.
/// </summary>
public sealed class LegalHoldVerdictsTests
{
    private static readonly Guid SiteA = Guid.Parse("0193b7a0-0000-7000-8000-00000000a001");
    private static readonly Guid SiteB = Guid.Parse("0193b7a0-0000-7000-8000-00000000a002");
    private static readonly Guid Tenant = Guid.Parse("0193b7a0-0000-7000-8000-00000000f001");
    private static readonly UserId Hr = UserId.From(Guid.Parse("0193b7a0-0000-7000-8000-00000000c001"));
    private static readonly DateTime PlacedAt = new(2027, 2, 1, 17, 0, 0, DateTimeKind.Unspecified);
    private static readonly Instant Now = Instant.FromUtc(2027, 3, 1, 12, 0);
    private static readonly DateInterval March2026 = new(new LocalDate(2026, 3, 1), new LocalDate(2026, 3, 31));

    /// <summary>Adscribed to work site A until 2026-03-31 and to work site B from 2026-04-01.</summary>
    private static readonly EmployeePlacements Worker = new(
        EmployeeId.From(Guid.Parse("0193b7a0-0000-7000-8000-000000000001")),
        [new EmploymentPeriod(Guid.NewGuid(), Guid.NewGuid(), new LocalDate(2026, 1, 1), null)],
        [
            new AdscriptionPeriod(SiteA, "America/Mexico_City", new LocalDate(2026, 1, 1), new LocalDate(2026, 4, 1)),
            new AdscriptionPeriod(SiteB, "America/Mexico_City", new LocalDate(2026, 4, 1), null),
        ],
        [],
        [],
        []);

    [Fact]
    public void D28_a_hold_in_force_on_the_person_or_where_they_were_on_the_days_of_the_datum_holds_it_and_says_which()
    {
        var onWorker = Row("Employee", Worker.Employee.Value, ["TimeRecord", "Location"]);
        var onSiteA = Row("WorkSite", SiteA, ["Location"]) with { PlacedAtUtc = PlacedAt.AddHours(1) };
        var onSiteB = Row("WorkSite", SiteB, ["Location"]);

        var evaluation = LegalHoldVerdicts.Evaluate([onWorker, onSiteA, onSiteB], Worker, DataCategory.Location, March2026, Now);

        evaluation.Verdict.IsHeld.ShouldBeTrue();
        evaluation.Verdict.Reason.ShouldBe(LegalHoldReason.CoveredByHold);
        evaluation.Verdict.Holds.ShouldBe([onWorker.Id, onSiteA.Id], "in March 2026 the person was at work site A, not at B; in the order they were read");
        evaluation.Anomalies.ShouldBeEmpty();
    }

    [Fact]
    public void D56_a_hold_covers_only_its_categories_and_its_period_so_any_other_datum_is_free()
    {
        var hold = Row("Employee", Worker.Employee.Value, ["TimeRecord"]) with { PeriodFrom = new DateOnly(2026, 6, 1), PeriodTo = new DateOnly(2026, 6, 30) };

        LegalHoldVerdicts.Evaluate([hold], Worker, DataCategory.Selfie, null, Now).Verdict.ShouldBe(LegalHoldVerdict.NotHeld, "a category it does not name");
        LegalHoldVerdicts.Evaluate([hold], Worker, DataCategory.TimeRecord, March2026, Now).Verdict.ShouldBe(LegalHoldVerdict.NotHeld, "days outside its period");
        LegalHoldVerdicts.Evaluate([hold], Worker, DataCategory.TimeRecord, null, Now).Verdict.Holds.ShouldBe([hold.Id], "a datum without days of its own");
        LegalHoldVerdicts.Evaluate([], Worker, DataCategory.TimeRecord, null, Now).Verdict.ShouldBe(LegalHoldVerdict.NotHeld, "no hold at all");
    }

    [Fact]
    public void D28_a_person_who_cannot_be_resolved_is_held_even_without_any_hold_and_is_reported()
    {
        var evaluation = LegalHoldVerdicts.Evaluate([], subject: null, DataCategory.Account, null, Now);

        evaluation.Verdict.ShouldBe(LegalHoldVerdict.Unresolved);
        evaluation.Verdict.IsHeld.ShouldBeTrue("where they were placed cannot be told, so nothing of theirs is suppressed");
        evaluation.Verdict.Holds.ShouldBeEmpty();
        evaluation.Anomalies.ShouldBe([LegalHoldAnomaly.SubjectUnresolved]);
    }

    [Fact]
    public void D56_an_active_hold_without_categories_is_inconsistent_holds_every_category_of_its_scope_and_is_reported()
    {
        var empty = Row("Employee", Worker.Employee.Value, []);

        foreach (var category in Enum.GetValues<DataCategory>())
        {
            var evaluation = LegalHoldVerdicts.Evaluate([empty], Worker, category, March2026, Now);
            evaluation.Verdict.Holds.ShouldBe([empty.Id], $"{category}: it fails closed, it never means \"nothing\"");
            evaluation.Anomalies.ShouldBe([LegalHoldAnomaly.HoldWithoutCategories]);
        }

        // Still within its scope: a hold on another person freezes nothing of this one, whatever its categories.
        var other = Row("Employee", Guid.CreateVersion7(), []);
        var unrelated = LegalHoldVerdicts.Evaluate([other], Worker, DataCategory.TimeRecord, March2026, Now);
        unrelated.Verdict.ShouldBe(LegalHoldVerdict.NotHeld);
        unrelated.Anomalies.ShouldBe([LegalHoldAnomaly.HoldWithoutCategories], "it is reported anyway: the hold must be reviewed");
    }

    [Fact]
    public void D28_a_category_a_kind_of_scope_or_a_state_this_code_does_not_know_holds_instead_of_letting_the_suppression_run()
    {
        var category = Row("Employee", Worker.Employee.Value, ["TimeRecord", "Fingerprints"]);
        var scope = Row("Department", Guid.CreateVersion7(), ["Location"]);
        var numeric = Row("1", SiteB, ["Location"]);
        var status = Row("Employee", Worker.Employee.Value, ["Location"]) with { Status = "Suspended" };

        Held(LegalHoldVerdicts.Evaluate([category], Worker, DataCategory.Selfie, March2026, Now), category.Id, LegalHoldAnomaly.CategoryUnknown, "every category");
        Held(LegalHoldVerdicts.Evaluate([scope], Worker, DataCategory.Location, March2026, Now), scope.Id, LegalHoldAnomaly.ScopeTypeUnknown, "everyone");
        Held(
            LegalHoldVerdicts.Evaluate([numeric], Worker, DataCategory.Location, March2026, Now),
            numeric.Id,
            LegalHoldAnomaly.ScopeTypeUnknown,
            "the number of a kind is not its name: as work site B, where the person was not in March, it would have left the datum free");
        Held(LegalHoldVerdicts.Evaluate([status], Worker, DataCategory.Location, March2026, Now), status.Id, LegalHoldAnomaly.StatusUnknown, "taken as active");
        LegalHoldVerdicts.Evaluate([Row("employee", Worker.Employee.Value, ["location"])], Worker, DataCategory.Location, March2026, Now).Anomalies
            .ShouldBe([LegalHoldAnomaly.ScopeTypeUnknown, LegalHoldAnomaly.CategoryUnknown], "case-sensitive, as the CHECK constraints of the schema");
    }

    [Fact]
    public void D28_a_hold_placed_by_a_clock_ahead_of_this_server_is_in_force_from_the_moment_it_is_read()
    {
        var ahead = Row("Tenant", Tenant, ["Network"]) with { PlacedAtUtc = new DateTime(2027, 3, 1, 12, 5, 0, DateTimeKind.Unspecified) };

        LegalHoldVerdicts.Evaluate([ahead], Worker, DataCategory.Network, March2026, Now).Verdict.Holds
            .ShouldBe([ahead.Id], "it is not released, so it freezes: five minutes of skew never let a suppression through");
    }

    [Fact]
    public void D28_a_category_outside_the_ten_of_06_is_refused_because_no_hold_could_ever_name_it()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => LegalHoldVerdicts.Evaluate([], Worker, (DataCategory)99, null, Now));
    }

    private static LegalHoldRow Row(string scopeType, Guid scopeId, string[] categories) =>
        new(Guid.CreateVersion7(), scopeType, scopeId, PeriodFrom: null, PeriodTo: null, "Active", Hr, PlacedAt, categories);

    private static void Held(LegalHoldEvaluation evaluation, Guid hold, LegalHoldAnomaly anomaly, string why)
    {
        evaluation.Verdict.Reason.ShouldBe(LegalHoldReason.CoveredByHold, why);
        evaluation.Verdict.Holds.ShouldBe([hold], why);
        evaluation.Anomalies.ShouldBe([anomaly], why);
    }
}
