using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using static Jornada.Modules.Attendance.Tests.Timesheets.TimesheetFixtures;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>The canonical document of a version and its hash (RN-169, NRM-016): JCS and SHA-256, tied to the version and to the head of the chain.</summary>
public sealed class TimesheetCanonicalTests
{
    private static readonly ChainCut Head = new(41, Hash(0x41));

    [Fact]
    public void The_hash_of_a_version_is_the_sha256_of_the_jcs_of_its_document()
    {
        var document = TimesheetCanonical.Document(TwoDays(), 1, Head);

        TimesheetCanonical.Sha256(document, Canonical).ShouldBe(SHA256.HashData(Jcs.Canonicalize(document)));
        TimesheetCanonical.Sha256(document, Canonical).Length.ShouldBe(32);
    }

    [Fact]
    public void The_form_of_an_empty_week_is_fixed_member_by_member()
    {
        var empty = Content(Week("2027-01-11"));
        var expectedDays = string.Join(
            ',',
            Week("2027-01-11").Dates.Select(static date => $$"""{"corrections":[],"date":"{{date:uuuu-MM-dd}}","workdays":[]}"""));

        var jcs = Encoding.UTF8.GetString(Jcs.Canonicalize(TimesheetCanonical.Document(empty, 3, new ChainCut(7, Hash(0xFF)))));

        jcs.ShouldBe(
            "{\"chainHead\":{\"entryHash\":\"__________________________________________8\",\"seq\":7},"
            + $"\"days\":[{expectedDays}],"
            + "\"employeeId\":\"0193f1a0-0000-7000-8000-000000000001\",\"v\":1,\"version\":3,\"weekStart\":\"2027-01-11\"}");
    }

    [Fact]
    public void The_form_of_a_day_with_a_workday_and_its_punches_is_fixed_member_by_member()
    {
        var monday = Date("2027-01-11");
        var workday = new TimesheetWorkday(
            1,
            "Workday",
            true,
            [
                Punch("0193f1a0-0000-7000-8000-0000000000a2", "ClockOut", At("2027-01-11T18:00", MexicoCity), "UnderReview", estimated: true),
                Punch("0193f1a0-0000-7000-8000-0000000000a3", "BreakStart", At("2027-01-11T09:00", MexicoCity)),
                Punch("0193f1a0-0000-7000-8000-0000000000a1", "ClockIn", At("2027-01-11T09:00", MexicoCity)),
            ],
            480,
            540,
            60,
            15,
            ["Incomplete", "Disputed"],
            ["Late", "EarlyLeave", "Late"]);
        var correction = new TimesheetCorrection(Guid.Parse("0193f1a0-0000-7000-8000-0000000000c1"), CorrectionStatusCode.PendingEmployee);

        var document = TimesheetCanonical.Week(Content(Week("2027-01-11"), new TimesheetDay(monday, [workday], [correction])));
        var jcs = Encoding.UTF8.GetString(Jcs.Canonicalize(document["days"]![0]));

        jcs.ShouldBe(
            "{\"corrections\":[{\"correctionId\":\"0193f1a0-0000-7000-8000-0000000000c1\",\"status\":\"PendingEmployee\"}],\"date\":\"2027-01-11\","
            + "\"workdays\":[{\"dayKind\":\"Workday\",\"disputedMinutes\":15,\"effectiveMinutes\":540,\"flags\":[\"Disputed\",\"Incomplete\"],"
            + "\"incidents\":[\"EarlyLeave\",\"Late\",\"Late\"],\"isHoliday\":true,\"ordinal\":1,\"provisionalMinutes\":60,\"punches\":["
            + "{\"isEstimated\":false,\"occurredAt\":\"2027-01-11T15:00:00.000Z\","
            + "\"punchId\":\"0193f1a0-0000-7000-8000-0000000000a1\",\"status\":\"Valid\",\"type\":\"ClockIn\"},"
            + "{\"isEstimated\":false,\"occurredAt\":\"2027-01-11T15:00:00.000Z\","
            + "\"punchId\":\"0193f1a0-0000-7000-8000-0000000000a3\",\"status\":\"Valid\",\"type\":\"BreakStart\"},"
            + "{\"isEstimated\":true,\"occurredAt\":\"2027-01-12T00:00:00.000Z\","
            + "\"punchId\":\"0193f1a0-0000-7000-8000-0000000000a2\",\"status\":\"UnderReview\",\"type\":\"ClockOut\"}],"
            + "\"scheduledMinutes\":480}]}");
    }

    [Fact]
    public void A_punch_is_written_with_its_instant_in_utc_with_milliseconds_and_its_estimated_mark()
    {
        var document = TimesheetCanonical.Week(TwoDays());

        var punch = document["days"]![0]!["workdays"]![0]!["punches"]![0]!.AsObject();
        punch["occurredAt"]!.GetValue<string>().ShouldBe("2027-01-11T15:00:00.000Z");
        punch["isEstimated"]!.GetValue<bool>().ShouldBeFalse();
        punch["punchId"]!.GetValue<string>().ShouldBe("0193f1a0-0000-7000-8000-0000000000a1");
    }

    [Fact]
    public void The_same_content_given_in_another_order_has_the_same_hash()
    {
        var week = Week("2027-01-11");
        var monday = Date("2027-01-11");
        var punches = new[]
        {
            Punch("0193f1a0-0000-7000-8000-0000000000a1", "ClockIn", At("2027-01-11T09:00", MexicoCity)),
            Punch("0193f1a0-0000-7000-8000-0000000000a3", "BreakStart", At("2027-01-11T13:00", MexicoCity)),
            Punch("0193f1a0-0000-7000-8000-0000000000a2", "ClockOut", At("2027-01-11T18:00", MexicoCity)),
            // Two punches of the same instant (an estimated hour offline, RN-007): only their ids order them.
            Punch("0193f1a0-0000-7000-8000-0000000000a5", "BreakEnd", At("2027-01-11T14:00", MexicoCity), estimated: true),
            Punch("0193f1a0-0000-7000-8000-0000000000a4", "BreakEnd", At("2027-01-11T14:00", MexicoCity)),
        };
        var corrections = new[]
        {
            new TimesheetCorrection(Guid.Parse("0193f1a0-0000-7000-8000-0000000000c2"), CorrectionStatusCode.Accepted),
            new TimesheetCorrection(Guid.Parse("0193f1a0-0000-7000-8000-0000000000c1"), CorrectionStatusCode.PendingEmployee),
        };
        TimesheetWorkday First(IReadOnlyList<TimesheetPunch> list, params string[] flags) => new(1, "Workday", false, list, 480, 540, 0, 0, flags, ["Late", "EarlyLeave"]);
        var second = new TimesheetWorkday(2, "Workday", false, [], 0, 0, 0, 0, [], []);

        var one = Content(week, new TimesheetDay(monday, [First(punches, "Incomplete", "Disputed"), second], corrections));
        var other = new TimesheetContent(
            Worker,
            week,
            [.. week.Dates.Reverse().Select(date => date == monday
                ? new TimesheetDay(monday, [second, First([.. punches.Reverse()], "Disputed", "Incomplete")], [.. corrections.Reverse()])
                : new TimesheetDay(date, [], []))]);

        TimesheetCanonical.Sha256(TimesheetCanonical.Document(one, 1, Head), Canonical)
            .ShouldBe(TimesheetCanonical.Sha256(TimesheetCanonical.Document(other, 1, Head), Canonical));
    }

    [Fact]
    public void Each_fact_of_the_week_changes_the_hash_of_the_content()
    {
        var week = Week("2027-01-11");
        var monday = Date("2027-01-11");
        TimesheetDay Day(TimesheetWorkday workday, params TimesheetCorrection[] corrections) => new(monday, [workday], corrections);
        var workday = Workday("2027-01-11", MexicoCity, "0193f1a0-0000-7000-8000-0000000000a1", "0193f1a0-0000-7000-8000-0000000000a2");
        var correction = Guid.Parse("0193f1a0-0000-7000-8000-0000000000c1");

        var contents = new[]
        {
            Content(week, Day(workday)),
            Content(week, Day(workday with { Punches = [workday.Punches[0], workday.Punches[1] with { IsEstimated = true }] })),
            Content(week, Day(workday with { Punches = [workday.Punches[0], workday.Punches[1] with { Status = "UnderReview" }] })),
            Content(week, Day(workday with { Punches = [workday.Punches[0]] })),
            Content(week, Day(workday with { Punches = [workday.Punches[0], workday.Punches[1] with { Type = "BreakStart" }] })),
            Content(week, Day(workday with { Ordinal = 2 })),
            Content(week, Day(workday with { DayKind = "RestDay" })),
            Content(week, Day(workday with { ScheduledMinutes = 479 })),
            Content(week, Day(workday with { EffectiveMinutes = 539 })),
            Content(week, Day(workday with { ProvisionalMinutes = 30 })),
            Content(week, Day(workday with { DisputedMinutes = 30 })),
            Content(week, Day(workday with { Flags = ["Incomplete"] })),
            Content(week, Day(workday with { Incidents = ["Late"] })),
            Content(week, Day(workday with { IsHoliday = true })),
            Content(week, Day(workday, new TimesheetCorrection(correction, CorrectionStatusCode.PendingEmployee))),
            Content(week, Day(workday, new TimesheetCorrection(correction, CorrectionStatusCode.Accepted))),
            Content(week, new TimesheetDay(Date("2027-01-12"), [workday with { Punches = [] }], [])),
            new TimesheetContent(EmployeeId.From(Guid.Parse("0193f1a0-0000-7000-8000-000000000002")), week, Content(week, Day(workday)).Days),
        };

        contents.Select(content => Convert.ToHexString(TimesheetCanonical.Sha256(TimesheetCanonical.Week(content), Canonical)))
            .Distinct()
            .Count()
            .ShouldBe(contents.Length);
    }

    [Fact]
    public void The_document_ties_the_content_to_its_version_and_to_the_head_of_the_chain()
    {
        var content = TwoDays();
        var hashes = new[]
        {
            TimesheetCanonical.Document(content, 1, Head),
            TimesheetCanonical.Document(content, 2, Head),
            TimesheetCanonical.Document(content, 1, new ChainCut(42, Hash(0x41))),
            TimesheetCanonical.Document(content, 1, new ChainCut(41, Hash(0x42))),
            TimesheetCanonical.Document(content, 1, null),
        }.Select(document => Convert.ToHexString(TimesheetCanonical.Sha256(document, Canonical)));

        hashes.Distinct().Count().ShouldBe(5);
        var withoutChain = TimesheetCanonical.Document(content, 1, null);
        withoutChain.ContainsKey(TimesheetCanonical.ChainHeadMember).ShouldBeTrue();
        withoutChain[TimesheetCanonical.ChainHeadMember].ShouldBeNull();
        TimesheetCanonical.Document(content, 4, Head)[TimesheetCanonical.VersionMember]!.GetValue<int>().ShouldBe(4);
        TimesheetCanonical.Document(content, 1, Head)[TimesheetCanonical.ChainHeadMember]!["seq"]!.GetValue<long>().ShouldBe(41);
    }

    [Fact]
    public void The_week_of_a_document_already_generated_hashes_as_the_week_of_its_content_and_leaves_the_document_whole()
    {
        var content = TwoDays();
        var document = TimesheetCanonical.Document(content, 2, Head);
        var stored = JsonNode.Parse(Encoding.UTF8.GetString(Jcs.Canonicalize(document)))!.AsObject();
        var before = TimesheetCanonical.Sha256(stored, Canonical);

        var week = TimesheetCanonical.WeekOf(stored);

        TimesheetCanonical.Sha256(week, Canonical).ShouldBe(TimesheetCanonical.Sha256(TimesheetCanonical.Week(content), Canonical));
        week.ContainsKey(TimesheetCanonical.VersionMember).ShouldBeFalse();
        week.ContainsKey(TimesheetCanonical.ChainHeadMember).ShouldBeFalse();
        TimesheetCanonical.Sha256(stored, Canonical).ShouldBe(before);
        TimesheetCanonical.Sha256(stored, Canonical).ShouldBe(TimesheetCanonical.Sha256(document, Canonical));
    }

    [Fact]
    public void A_version_below_one_or_a_head_that_is_not_of_a_chain_is_refused()
    {
        var content = TwoDays();

        Should.Throw<ArgumentOutOfRangeException>(() => TimesheetCanonical.Document(content, 0, Head));
        Should.Throw<ArgumentException>(() => TimesheetCanonical.Document(content, 1, new ChainCut(0, Hash(0x41))));
        Should.Throw<ArgumentException>(() => TimesheetCanonical.Document(content, 1, new ChainCut(41, new byte[31])));
    }

    [Fact]
    public void A_content_that_is_not_a_whole_week_of_one_worker_is_refused()
    {
        var week = Week("2027-01-11");
        var monday = Date("2027-01-11");
        var workday = Workday("2027-01-11", MexicoCity, "0193f1a0-0000-7000-8000-0000000000a1", "0193f1a0-0000-7000-8000-0000000000a2");
        TimesheetDay[] With(TimesheetDay day) => [.. week.Dates.Select(date => date == monday ? day : new TimesheetDay(date, [], []))];
        var correction = Guid.Parse("0193f1a0-0000-7000-8000-0000000000c1");

        var invalid = new Func<TimesheetContent>[]
        {
            () => new TimesheetContent(default, week, With(new TimesheetDay(monday, [], []))),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [], [])).Skip(1)),
            () => new TimesheetContent(Worker, week, [.. With(new TimesheetDay(monday, [], [])), new TimesheetDay(monday, [], [])]),
            () => new TimesheetContent(Worker, week, [.. With(new TimesheetDay(monday, [], [])).Skip(1), new TimesheetDay(Date("2027-01-18"), [], [])]),
            () => new TimesheetContent(Worker, week, [.. With(new TimesheetDay(monday, [], [])).Skip(1), null!]),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [workday, workday], []))),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [workday with { Ordinal = 0 }], []))),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [workday with { EffectiveMinutes = -1 }], []))),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [workday with { Flags = ["Incomplete", "Incomplete"] }], []))),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [workday with { Incidents = [" "] }], []))),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [workday with { DayKind = "" }], []))),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [workday with { Punches = [workday.Punches[0], workday.Punches[0]] }], []))),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [workday with { Punches = [workday.Punches[0] with { PunchId = Guid.Empty }] }], []))),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [workday with { Punches = [workday.Punches[0] with { Status = "" }] }], []))),
            () => new TimesheetContent(
                Worker,
                week,
                [.. week.Dates.Select(date => new TimesheetDay(date, date <= Date("2027-01-12") ? [workday with { Punches = [workday.Punches[0]] }] : [], []))]),
            () => new TimesheetContent(
                Worker,
                week,
                With(new TimesheetDay(monday, [], [new(correction, CorrectionStatusCode.Accepted), new(correction, CorrectionStatusCode.Rejected)]))),
            () => new TimesheetContent(Worker, week, With(new TimesheetDay(monday, [], [new(correction, (CorrectionStatusCode)99)]))),
        };

        foreach (var content in invalid)
        {
            Should.Throw<ArgumentException>(content);
        }
    }
}
