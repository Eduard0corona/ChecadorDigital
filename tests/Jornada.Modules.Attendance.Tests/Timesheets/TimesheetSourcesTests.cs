using System.Text.Json;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Timesheets;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Timesheets.TimesheetFixtures;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>
/// What the issuing reads of the other modules, turned into the inputs of the core of part 28a (BLK-F1-028 part 28d-1, <see cref="TimesheetSources"/>): the
/// content of the week from its calculated workdays and TimeTracking, the dates with a labour relation, the zone and the policies of the week, the profile
/// of RN-241, the head of the chain and the bytes kept.
/// </summary>
public sealed class TimesheetSourcesTests
{
    private const string Wednesday = "2027-03-10";

    private static readonly TimesheetWeek March8 = Week("2027-03-08");

    private static readonly Guid Employer = Guid.Parse("0193f1a0-0000-7000-8000-0000000000e1");

    private static readonly Guid Site = Guid.Parse("0193f1a0-0000-7000-8000-0000000000f1");

    [Fact]
    public void RN_169_form_1_keeps_its_flags_so_a_break_without_its_type_says_Provisional_and_not_its_new_cause()
    {
        // RN-026 "Pausa sin clasificar" (BLK-F1-016 part 16b, SUPUESTO): the workday of version 5 carries UnclassifiedBreakPending, but form 1 of the
        // summary is not given a new value: its cause, minutes and intervals wait for form 2.
        var entry = In($"{Wednesday}T09:00");
        var untyped = BreakStart($"{Wednesday}T13:00") with { BreakType = null };
        var back = BreakEnd($"{Wednesday}T13:30");
        var exit = Out($"{Wednesday}T18:00");
        var row = WorkdayRecords.New(Worker, Calculate(Week(Wednesday, Wednesday, (Wednesday, Shift(($"{Wednesday}T09:00", $"{Wednesday}T18:00")))),
            At("2027-03-20T00:00"), entry, untyped, back, exit).ShouldHaveSingleItem(), new WorkdayPlacement(Employer, Site, null), Sources);
        WorkdayRecords.StatusOf(row).ShouldBe(WorkdayStates.Provisional | WorkdayStates.UnclassifiedBreakPending);
        var records = March8.Dates.ToDictionary(static date => date, static _ => new DayRecord([], [], []));
        records[Date(Wednesday)] = new DayRecord(
            [Of(entry, entry.At, PunchStatusCode.Valid), Of(untyped, untyped.At, PunchStatusCode.Valid), Of(back, back.At, PunchStatusCode.Valid), Of(exit, exit.At, PunchStatusCode.Valid)],
            [],
            []);

        var workday = TimesheetSources.Content(Worker, March8, [row], records).Days[2].Workdays.ShouldHaveSingleItem();

        workday.Flags.ShouldBe(["Provisional"]);
    }

    [Fact]
    public void RN_031_form_1_of_a_workday_whose_only_cause_is_its_sequence_says_Provisional_with_its_incident_no_provisional_minute_and_no_new_member()
    {
        // #572 §6 e: the row comes from the calculation, not from a flag set by hand. The end of a break that never started is out of sequence (RN-022), the
        // only cause of Provisional (RN-031); it adds no minute and takes none away: the same workday without it has the same minutes and members.
        var entry = In($"{Wednesday}T09:00");
        var stray = BreakEnd($"{Wednesday}T13:00");
        var exit = Out($"{Wednesday}T18:00");
        var days = Week(Wednesday, Wednesday, (Wednesday, Shift(($"{Wednesday}T09:00", $"{Wednesday}T18:00"))));
        var placement = new WorkdayPlacement(Employer, Site, null);
        var row = WorkdayRecords.New(Worker, Calculate(days, At("2027-03-20T00:00"), entry, stray, exit).ShouldHaveSingleItem(), placement, Sources);
        var plain = WorkdayRecords.New(Worker, Calculate(days, At("2027-03-20T00:00"), entry, exit).ShouldHaveSingleItem(), placement, Sources);
        (row.IsProvisional, row.IsUnclassifiedBreakPending, row.ProvisionalMinutes, row.UnclassifiedBreakMinutes).ShouldBe((true, false, 0, (int?)0));
        WorkdayRecords.StatusOf(row).ShouldBe(WorkdayStates.Provisional);
        var records = March8.Dates.ToDictionary(static date => date, static _ => new DayRecord([], [], []));
        var punches = new[] { Of(entry, entry.At, PunchStatusCode.Valid), Of(stray, stray.At, PunchStatusCode.Valid), Of(exit, exit.At, PunchStatusCode.Valid) };
        records[Date(Wednesday)] = new DayRecord(punches, [], []);
        var content = TimesheetSources.Content(Worker, March8, [row], records);
        records[Date(Wednesday)] = new DayRecord([punches[0], punches[2]], [], []);
        var expected = TimesheetSources.Content(Worker, March8, [plain], records).Days[2].Workdays.ShouldHaveSingleItem();

        var workday = content.Days[2].Workdays.ShouldHaveSingleItem();

        workday.Flags.ShouldBe(["Provisional"], "the value form 1 already had, and never the cause of a break without its type");
        workday.Incidents.ShouldBe(["OutOfSequence"]);
        (workday.EffectiveMinutes, workday.ProvisionalMinutes, workday.DisputedMinutes).ShouldBe((expected.EffectiveMinutes, 0, 0), "no minute is discounted");
        expected.EffectiveMinutes.ShouldBe(540);
        workday.Punches.Select(static punch => (punch.PunchId, punch.Status)).ShouldBe(
            [(entry.PunchId, "Valid"), (stray.PunchId, "Valid"), (exit.PunchId, "Valid")], "the punch out of sequence is shown as it is");
        var week = TimesheetCanonical.Week(content);
        ((int)week["v"]!).ShouldBe(TimesheetCanonical.FormVersion);
        TimesheetCanonical.FormVersion.ShouldBe(1);
        var members = week["days"]![2]!["workdays"]![0]!.AsObject().Select(static member => member.Key);
        var plainMembers = TimesheetCanonical.Week(TimesheetSources.Content(Worker, March8, [plain], records))["days"]![2]!["workdays"]![0]!.AsObject()
            .Select(static member => member.Key);
        members.ShouldBe(plainMembers, "the cause adds no member to form 1");
        members.ShouldBe(
            ["ordinal", "dayKind", "isHoliday", "punches", "scheduledMinutes", "effectiveMinutes", "provisionalMinutes", "disputedMinutes", "flags", "incidents"]);
    }

    [Fact]
    public void RN_169_the_content_shows_each_date_with_its_punches_in_force_its_flags_its_incidents_and_the_corrections_of_its_workdays()
    {
        var entry = In($"{Wednesday}T09:00");
        var voided = Out($"{Wednesday}T12:00", PunchStatusCode.Invalidated);
        var pause = BreakEnd($"{Wednesday}T13:00");
        var exit = Out($"{Wednesday}T18:00");
        var row = WorkdayRecords.New(Worker, Calculate(Week(Wednesday, Wednesday, (Wednesday, Shift(($"{Wednesday}T09:00", $"{Wednesday}T18:00")))),
            At("2027-03-20T00:00"), entry, voided, pause, exit).ShouldHaveSingleItem(), new WorkdayPlacement(Employer, Site, null), Sources);
        (row.IsIncomplete, row.IsProvisional, row.HasNoAgreement) = (true, true, true);
        var corrected = exit.At + Duration.FromMinutes(30);
        var (accepted, pending, outside) = (Guid.Parse("0193f1a0-0000-7000-8000-0000000000c1"), Guid.Parse("0193f1a0-0000-7000-8000-0000000000c2"),
            Guid.Parse("0193f1a0-0000-7000-8000-0000000000c3"));
        var records = March8.Dates.ToDictionary(static date => date, static _ => new DayRecord([], [], []));
        records[Date(Wednesday)] = new DayRecord(
            [Of(entry, entry.At, PunchStatusCode.Valid), Of(pause, pause.At, PunchStatusCode.Valid), Of(exit, corrected, PunchStatusCode.UnderReview), Of(voided, voided.At, PunchStatusCode.Invalidated)],
            [Correction(accepted, Wednesday, "Accepted"), Correction(pending, "2027-03-09", "PendingEmployee"), Correction(outside, "2027-03-15", "Rejected")],
            []);
        records[Date("2027-03-09")] = new DayRecord([], [Correction(pending, "2027-03-09", "PendingEmployee")], []);

        var content = TimesheetSources.Content(Worker, March8, [row], records);

        content.Days.Select(static day => day.Date).ShouldBe(March8.Dates);
        var day = content.Days[2];
        var workday = day.Workdays.ShouldHaveSingleItem();
        (workday.Ordinal, workday.DayKind, workday.IsHoliday).ShouldBe((1, "Workday", false));
        workday.Punches.ShouldBe(
        [
            new TimesheetPunch(entry.PunchId, "ClockIn", entry.At, "Valid", false),
            new TimesheetPunch(pause.PunchId, "BreakEnd", pause.At, "Valid", false),
            new TimesheetPunch(exit.PunchId, "ClockOut", corrected, "UnderReview", true),
        ], "the invalidated punch is no longer in force, and a time a correction declared is an estimate (D50)");
        (workday.ScheduledMinutes, workday.EffectiveMinutes).ShouldBe((row.ScheduledMinutes, row.EffectiveMinutes));
        workday.Flags.ShouldBe(["Incomplete", "Provisional", "NoAgreement"]);
        workday.Incidents.ShouldBe(["OutOfSequence"], "the end of a break that never started");
        day.Corrections.ShouldBe([new TimesheetCorrection(accepted, CorrectionStatusCode.Accepted)], "each correction on the date of its workday, once");
        content.Days[1].Corrections.ShouldBe([new TimesheetCorrection(pending, CorrectionStatusCode.PendingEmployee)]);
        content.Days.Where((_, index) => index is not (1 or 2)).ShouldAllBe(static other => other.Workdays.Count == 0 && other.Corrections.Count == 0);

        records.Remove(Date("2027-03-14"));
        Should.Throw<ArgumentException>(() => TimesheetSources.Content(Worker, March8, [row], records));
    }

    [Fact]
    public void PA_028_2_the_zone_and_the_policies_of_the_week_are_those_of_the_last_date_on_which_the_worker_is_placed()
    {
        var moved = Placements(
            [new EmploymentPeriod(Guid.NewGuid(), Employer, Date("2027-03-10"), null)],
            [new AdscriptionPeriod(Site, "America/Mexico_City", Date("2020-01-01"), Date("2027-03-13")), new AdscriptionPeriod(Site, "America/Tijuana", Date("2027-03-13"), null)]);
        TimesheetSources.LastPlacedDate(March8, moved).ShouldBe(Date("2027-03-14"));
        TimesheetSources.ZoneOn(moved, Date("2027-03-14")).ShouldBe(Tijuana);

        var left = moved with { Employments = [new EmploymentPeriod(Guid.NewGuid(), Employer, Date("2020-01-01"), Date("2027-03-11"))] };
        TimesheetSources.LastPlacedDate(March8, left).ShouldBe(Date("2027-03-11"));
        TimesheetSources.ZoneOn(left, Date("2027-03-11")).ShouldBe(TimesheetFixtures.MexicoCity);

        TimesheetSources.LastPlacedDate(March8, moved with { Employments = [] }).ShouldBeNull();
        TimesheetSources.LastPlacedDate(Week("2027-03-01"), moved).ShouldBeNull("hired on the 10th: the week before has no labour relation");
    }

    [Fact]
    public void RN_241_the_profile_of_a_date_is_the_employer_the_work_site_and_the_groups_of_that_date()
    {
        var group = Guid.Parse("0193f1a0-0000-7000-8000-0000000000a1");
        var placements = Placements(
            [new EmploymentPeriod(Guid.NewGuid(), Employer, Date("2020-01-01"), null)],
            [new AdscriptionPeriod(Site, "America/Mexico_City", Date("2020-01-01"), null)]) with
        {
            PolicyGroups = [new PolicyGroupPeriod(group, 1, Date("2027-03-10"), null)],
        };

        var profile = TimesheetSources.Profile(Worker, placements, Date("2027-03-10"));

        (profile.EmployeeId, profile.EmployerId, profile.WorkSiteId, profile.EmployerScianCode, profile.Position).ShouldBe((Worker.Value, Employer, (Guid?)Site, null, null));
        profile.PolicyGroupIds.ShouldBe([group]);
        TimesheetSources.Profile(Worker, placements, Date("2027-03-09")).PolicyGroupIds.ShouldBeEmpty();
    }

    [Fact]
    public void The_head_is_kept_as_an_object_or_as_an_empty_object_and_the_content_as_the_gzip_of_the_bytes_hashed()
    {
        TimesheetSources.ChainHeadsJson(null).ShouldBe("{}");
        var hash = Enumerable.Range(0, 32).Select(static value => (byte)value).ToArray();
        TimesheetSources.ChainHeadsJson(new ChainCut(41, hash)).ShouldBe("""{"seq":41,"entryHash":"AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8"}""");
        Should.Throw<ArgumentException>(() => TimesheetSources.ChainHeadsJson(new ChainCut(0, hash)));
        Should.Throw<ArgumentException>(() => TimesheetSources.ChainHeadsJson(new ChainCut(1, hash.AsMemory(0, 31))));

        var bytes = Canonical.Canonicalize(TimesheetCanonical.Document(new TimesheetContent(Worker, March8, March8.Dates.Select(static date => new TimesheetDay(date, [], []))), 1, null));
        TimesheetSources.Decompress(TimesheetSources.Compress(bytes)).ShouldBe(bytes);
        System.Security.Cryptography.SHA256.HashData(bytes).ShouldBe(Canonical.Sha256(TimesheetCanonical.Document(new TimesheetContent(
            Worker, March8, March8.Dates.Select(static date => new TimesheetDay(date, [], []))), 1, null)));
    }

    [Theory]
    [InlineData("\"Monday\"", IsoDayOfWeek.Monday)]
    [InlineData("\"Sunday\"", IsoDayOfWeek.Sunday)]
    public void RN_006_the_first_day_of_the_week_is_the_legal_parameter_week_start_day(string json, IsoDayOfWeek expected) =>
        TimesheetSources.WeekStartDay(Legal(json)).ShouldBe(expected);

    [Theory]
    [InlineData("\"None\"")]
    [InlineData("\"1\"")]
    [InlineData("\"monday\"")]
    [InlineData("1")]
    public void A_week_start_day_that_is_not_the_name_of_a_day_is_refused(string json) =>
        Should.Throw<InvalidOperationException>(() => TimesheetSources.WeekStartDay(Legal(json)));

    private static readonly WorkdayRuleSetSources Sources = new(
        new WorkdayPolicies(
            Duration.FromMinutes(240), Duration.FromHours(6), Duration.FromHours(4), Duration.FromHours(16), Duration.FromSeconds(60), Duration.FromMinutes(5),
            true, null, Duration.FromMinutes(10), Duration.FromDays(2)),
        [Legal(LegalParameterKeys.DailyMaxHoursDay, "8")]);

    private static PunchOfDay Of(Domain.Workdays.WorkdayPunch punch, Instant inForce, PunchStatusCode status) => new(
        new PunchInForce(punch.PunchId, punch.Type, inForce, punch.ServerReceivedAt, status, inForce != punch.At, false, null),
        punch.Type, null, punch.At, "ServerObserved", "Server", punch.ServerReceivedAt, "J-00000-00000", "Web", "America/Mexico_City", "America/Mexico_City");

    private static CorrectionOfDay Correction(Guid id, string workdayDate, string status) => new(
        id, Date(workdayDate), "ChangeTime", "Employee", status, null, null, null, null, null, null, UserId.From(Guid.Parse("0193f1a0-0000-7000-8000-0000000000b1")),
        Utc("2027-03-11T00:00:00Z"), Utc("2027-03-11T00:00:00Z"), null, null, []);

    private static EmployeePlacements Placements(IReadOnlyList<EmploymentPeriod> employments, IReadOnlyList<AdscriptionPeriod> adscriptions) =>
        new(Worker, employments, adscriptions, [], [], []);

    private static LegalParameterValue Legal(string json) => Legal(LegalParameterKeys.WeekStartDay, json);

    private static LegalParameterValue Legal(string key, string json) =>
        new(Guid.CreateVersion7(), key, JsonDocument.Parse(json).RootElement, new LocalDate(2026, 5, 1), null, LegalLevel.Fixed, ImprovementDirection.None, "LFT", "LFT-2026-05");
}
