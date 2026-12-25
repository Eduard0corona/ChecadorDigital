using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using NodaTime;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The body of <c>/approval-routes</c> read into a route (07 API-Admin-Policies; 06 ENT-ApprovalRoute «Validación en servidor»; BLK-F2-004 part 4h-2a): the
/// API normalizes what it receives and keeps the canonical text (SUPUESTO 140), refuses the shape in the field of 07 before the rules, and a new version
/// starts after today in every zone of Mexico (SUPUESTO 149).
/// </summary>
public sealed class ApprovalRouteRulesTests
{
    private static readonly ApprovalRouteEscalation Hr48 = new("Escalation", "PT48H", "Business", ["HrOfScope"], null, null);

    [Fact]
    public void RN_200_the_body_of_a_route_is_stored_as_the_canonical_text_of_06_whatever_the_order_or_the_spelling_of_its_durations()
    {
        var vacation = Valid(RouteSubjectKind.Vacation, [Level(1, "DirectManager"), Level(2, "HrOfScope", when: ("days", 10))], new("Escalation", "PT2880M", "Business", ["ManagerOfManager", "HrOfScope"], null, null));
        RouteJson.WriteLevels(vacation.Levels).ShouldBe("""[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10}}}]""", "the example of 06");
        RouteJson.WriteEscalation(vacation.Escalation)
            .ShouldBe("""{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":null}""", "PT2880M is PT48H");

        var permission = Valid(RouteSubjectKind.LateArrivalPermission, [Level(1, "DirectManager")], new("Escalation", "PT1H60M", "Natural", ["ManagerOfManager", "HrOfScope"], "PT1H", null));
        RouteJson.WriteEscalation(permission.Escalation).ShouldBe(
            """{"mode":"Escalation","window":"PT2H","clock":"Natural","destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":"PT60M"}""", "the lead in minutes, as 06 writes it");

        var correction = Valid(RouteSubjectKind.PunchCorrection, [Level(1, "PolicyReference", policy: RouteRules.CorrectionApproverPolicy)], Hr48);
        RouteJson.WriteLevels(correction.Levels).ShouldBe("""[{"level":1,"assignee":"PolicyReference","policy":"Correction.employee_request_approver"}]""");

        var medical = Valid(RouteSubjectKind.MedicalLeave, [Level(1, "HrOfScope")], new("NoticeOnly", null, null, null, null, "HrOfScope"));
        RouteJson.WriteEscalation(medical.Escalation).ShouldBe("""{"mode":"NoticeOnly","notify":"HrOfScope"}""");

        var user = Guid.Parse("0197f1a0-0000-7000-8000-00000000abcd");
        var overtime = Valid(RouteSubjectKind.Overtime, [Level(1, "DirectManager"), Level(2, "SpecificUser", user: user, when: ("minutes", 120))], Hr48);
        RouteJson.WriteLevels(overtime.Levels).ShouldContain($"\"userId\":\"{user:D}\"");
        ApprovalRouteRules.Users(overtime).ShouldBe([(1, Jornada.SharedKernel.UserId.From(user))]);
    }

    [Fact]
    public void RN_200_the_shape_of_the_body_is_refused_in_its_field_before_the_rules_and_never_throws()
    {
        // Each vocabulary only by its exact name: no other case, no number, no list of flags.
        Fields(RouteSubjectKind.Vacation, [Level(1, "directManager")], Hr48).ShouldBe(["levels[0].assignee"]);
        Fields(RouteSubjectKind.Vacation, [Level(1, "0")], Hr48).ShouldBe(["levels[0].assignee"]);
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager, HrOfScope")], Hr48).ShouldBe(["levels[0].assignee"]);
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], Hr48 with { Clock = "business" }).ShouldBe(["escalation.clock"]);
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], Hr48 with { Mode = "escalation" }).ShouldBe(["escalation.mode"]);
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], Hr48 with { Destinations = ["SpecificUser"] }).ShouldBe(["escalation.destinations"]);

        // A user only in a specific user and a key only in a reference, always there.
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager", user: Guid.NewGuid())], Hr48).ShouldBe(["levels[0].userId"]);
        Fields(RouteSubjectKind.Overtime, [Level(1, "DirectManager"), Level(2, "SpecificUser", when: ("minutes", 1))], Hr48).ShouldBe(["levels[1].userId"]);

        // The empty UUID is refused in its field, in any level: never an exception from the identifier (review 5056531102).
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager", user: Guid.Empty)], Hr48).ShouldBe(["levels[0].userId"]);
        Fields(RouteSubjectKind.Overtime, [Level(1, "DirectManager"), Level(2, "SpecificUser", user: Guid.Empty, when: ("minutes", 1))], Hr48).ShouldBe(["levels[1].userId"]);
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager", policy: "Correction.employee_request_approver")], Hr48).ShouldBe(["levels[0].policy"]);
        Fields(RouteSubjectKind.PunchCorrection, [Level(1, "PolicyReference")], Hr48).ShouldBe(["levels[0].policy"]);

        // An empty policy is refused in its field, in any level: never stored in LevelsJson (review of #534).
        Fields(RouteSubjectKind.Overtime, [Level(1, "DirectManager", policy: "")], Hr48).ShouldBe(["levels[0].policy"]);
        Fields(RouteSubjectKind.PunchCorrection, [Level(1, "PolicyReference", policy: "")], Hr48).ShouldBe(["levels[0].policy"]);
        Fields(RouteSubjectKind.Vacation, [], Hr48).ShouldBe(["levels"]);
        Fields(RouteSubjectKind.Vacation, [Level(0, "DirectManager")], Hr48).ShouldBe(["levels[0].level"]);
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], null).ShouldBe(["escalation"]);

        // A threshold is one fact with gt.
        var two = new ApprovalRouteLevel(2, "HrOfScope", null, null, new Dictionary<string, ApprovalRouteThreshold> { ["days"] = new(10), ["hours"] = new(1) });
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager"), two], Hr48).ShouldBe(["levels[1].when"]);
        var noGt = new ApprovalRouteLevel(2, "HrOfScope", null, null, new Dictionary<string, ApprovalRouteThreshold> { ["days"] = new(null) });
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager"), noGt], Hr48).ShouldBe(["levels[1].when"]);

        // The two modes do not mix, and a duration is an ISO 8601 duration of hours and minutes.
        Fields(RouteSubjectKind.MedicalLeave, [Level(1, "HrOfScope")], new("NoticeOnly", "PT48H", null, null, null, "HrOfScope")).ShouldBe(["escalation.mode"], "06: NoticeOnly with window");
        Fields(RouteSubjectKind.MedicalLeave, [Level(1, "HrOfScope")], new("NoticeOnly", null, null, null, null, null)).ShouldBe(["escalation.notify"]);
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], Hr48 with { Notify = "HrOfScope" }).ShouldBe(["escalation.notify"]);
        foreach (var window in new[] { "P2D", "PT", "48H", "PT-1H", "pt48h", "PT48.5H", "PT1234567890H" })
        {
            Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], Hr48 with { Window = window }).ShouldBe(["escalation.window"], window);
        }

        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], Hr48 with { Window = null }).ShouldBe(["escalation.window"], "a window that is null");
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], Hr48 with { Window = "PT0M" }).ShouldBe(["escalation.window"], "PT0S: a window is positive");
        Fields(RouteSubjectKind.HourlyLeave, [Level(1, "DirectManager")], Hr48 with { LeadBeforeStart = "60" }).ShouldBe(["escalation.leadBeforeStart"]);
    }

    [Fact]
    public void RN_200_the_rules_of_RN_203_and_of_the_class_of_level_answer_in_the_same_fields_as_the_core()
    {
        Fields(RouteSubjectKind.Leave, [Level(1, "DirectManager")], new("Escalation", "PT24H", "Business", ["HrOfScope"], null, null)).ShouldBe(["levels"], "PA-F2-004-50: Leave without its HR");
        Fields(RouteSubjectKind.Leave, [Level(1, "DirectManager"), Level(2, "HrOfScope"), Level(3, "SpecificUser", user: Guid.NewGuid())], Hr48).ShouldBe(["levels[2]"]);
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager"), Level(2, "HrOfScope")], Hr48).ShouldBe(["levels[1].when"], "PA-F2-004-44: no «siempre»");
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], new("NoticeOnly", null, null, null, null, "HrOfScope")).ShouldBe(["escalation.mode"]);
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], Hr48 with { Destinations = [] }).ShouldBe(["escalation.destinations"], "revisión 5025782336");
        Fields(RouteSubjectKind.Vacation, [Level(1, "DirectManager")], Hr48 with { Window = "PT90S" }).ShouldBe(["escalation.window"], "whole minutes");
        Fields(RouteSubjectKind.Overtime, [Level(1, "DirectManager"), Level(2, "HrOfScope", when: ("minutes", 3_000_000_000m))], Hr48).ShouldBe(["levels[1].when"], "MINOR 5054822198");
        Fields(RouteSubjectKind.Overtime, [Level(1, "DirectManager"), Level(2, "HrOfScope", when: ("hours", 2))], Hr48).ShouldBe(["levels[1].when"], "the catalogue of overtime is minutes");
    }

    [Fact]
    public void A_new_version_starts_after_today_in_every_zone_of_Mexico()
    {
        // 23:30 of 14 January in Mexico City is already 00:30 of the 15th in Cancún: the 15th has started somewhere, so the first day is the 16th.
        ApprovalRouteRules.FirstDay(Instant.FromUtc(2027, 1, 15, 5, 30)).ShouldBe(new LocalDate(2027, 1, 16));
        ApprovalRouteRules.FirstDay(Instant.FromUtc(2027, 1, 15, 4, 30)).ShouldBe(new LocalDate(2027, 1, 15), "still the 14th in all of Mexico");
        ApprovalRouteRules.FirstDay(Instant.FromUtc(2027, 1, 15, 18, 0)).ShouldBe(new LocalDate(2027, 1, 16));
    }

    [Fact]
    public void PA_F2_004_44_a_version_with_an_optional_level_says_it_applies_after_the_cutover_and_one_without_it_does_not()
    {
        var seeded = Row(RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.Vacation));
        var view = ApprovalRouteRules.View(seeded);
        (view.AppliesAfterCutover, view.Note).ShouldBe((false, null));
        view.Levels.ShouldHaveSingleItem().ShouldBe(new ApprovalRouteLevel(1, "DirectManager", null, null, null));
        view.Escalation.ShouldBe(new ApprovalRouteEscalation("Escalation", "PT48H", "Business", ["ManagerOfManager", "HrOfScope"], null, null), new EscalationComparer());

        var optional = Row(Valid(RouteSubjectKind.Vacation, [Level(1, "DirectManager"), Level(2, "HrOfScope", when: ("days", 10))], Hr48));
        var after = ApprovalRouteRules.View(optional);
        (after.AppliesAfterCutover, after.Note).ShouldBe((true, ApprovalRouteRules.CutoverNote));
        after.Levels[1].When.ShouldNotBeNull()["days"].Gt.ShouldBe(10);

        Should.Throw<InvalidOperationException>(() => ApprovalRouteRules.View(new ApprovalRouteRecord { SubjectKind = "Vacation", LevelsJson = "[]", EscalationJson = "{}", RowVersion = [1] }));
    }

    [Fact]
    public void RN_200_a_first_day_or_a_date_filter_in_the_year_0_is_refused_in_its_field_and_never_throws()
    {
        // NodaTime reads 0000-01-01, but DateOnly starts in the year 1: the validators refuse it with 400 before the handler converts it (review of #534).
        var person = Jornada.SharedKernel.UserId.From(Guid.Parse("0197f1a0-0000-7000-8000-000000000001"));
        var levels = new[] { Level(1, "DirectManager") };
        foreach (var day in new[] { "0000-01-01", "0000-12-31" })
        {
            new CreateApprovalRouteValidator().Validate(new CreateApprovalRouteCommand(person, new ApprovalRouteDraft("Vacation", "Tenant", null, day, levels, Hr48)))
                .SelectMany(static error => error.FieldErrors!.Keys).ShouldBe([ApprovalRouteRules.ValidFromField], day);
            new CreateApprovalRouteVersionValidator().Validate(new CreateApprovalRouteVersionCommand(person, Guid.NewGuid(), "\"1\"", new ApprovalRouteVersionDraft(day, levels, Hr48)))
                .SelectMany(static error => error.FieldErrors!.Keys).ShouldBe([ApprovalRouteRules.ValidFromField], day);
        }

        new CreateApprovalRouteVersionValidator().Validate(new CreateApprovalRouteVersionCommand(person, Guid.NewGuid(), "\"1\"", new ApprovalRouteVersionDraft("0001-01-01", levels, Hr48)))
            .ShouldBeEmpty("the year 1 is a date; the first day is the rule of the handler");

        // The filter of the list too: never a 500 for the year 0.
        new ListApprovalRoutesValidator().Validate(new ListApprovalRoutesQuery(null, null, null, "0000-01-01", null, null))
            .SelectMany(static error => error.FieldErrors!.Keys).ShouldBe(["date"]);
        new ListApprovalRoutesValidator().Validate(new ListApprovalRoutesQuery(null, null, null, "0001-01-01", null, null)).ShouldBeEmpty();
    }

    private static RouteConfiguration Valid(RouteSubjectKind kind, ApprovalRouteLevel[] levels, ApprovalRouteEscalation escalation)
    {
        var (route, errors) = ApprovalRouteRules.Read(kind, levels, escalation);
        errors.ShouldBeEmpty(string.Join("; ", errors.SelectMany(static error => error.FieldErrors!.Keys)));
        return route.ShouldNotBeNull();
    }

    private static List<string> Fields(RouteSubjectKind kind, ApprovalRouteLevel[] levels, ApprovalRouteEscalation? escalation)
    {
        var (route, errors) = ApprovalRouteRules.Read(kind, levels, escalation);
        route.ShouldBeNull();
        return [.. errors.SelectMany(static error => error.FieldErrors!.Keys).Distinct()];
    }

    private static ApprovalRouteLevel Level(int level, string assignee, Guid? user = null, string? policy = null, (string Fact, decimal Gt)? when = null) =>
        new(level, assignee, user, policy, when is var (fact, gt) ? new Dictionary<string, ApprovalRouteThreshold> { [fact] = new(gt) } : null);

    private static ApprovalRouteRecord Row(RouteConfiguration route) => new()
    {
        Id = Guid.CreateVersion7(),
        SubjectKind = route.Kind.ToString(),
        ScopeType = nameof(RouteScopeType.Tenant),
        LevelsJson = RouteJson.WriteLevels(route.Levels),
        EscalationJson = RouteJson.WriteEscalation(route.Escalation),
        Version = 1,
        ValidFrom = new DateOnly(2027, 1, 1),
        RowVersion = [0, 0, 0, 0, 0, 0, 0, 1],
    };

    private sealed class EscalationComparer : IEqualityComparer<ApprovalRouteEscalation>
    {
        public bool Equals(ApprovalRouteEscalation? x, ApprovalRouteEscalation? y) =>
            x is not null && y is not null && x with { Destinations = null } == y with { Destinations = null } && x.Destinations!.SequenceEqual(y.Destinations!);

        public int GetHashCode(ApprovalRouteEscalation obj) => 0;
    }
}
