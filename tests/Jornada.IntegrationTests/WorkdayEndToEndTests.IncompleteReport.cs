using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// RF-MAR-010 CA2 with the real modules, from the punch to the report of hours (BLK-F1-017 part 17g): the punches of two days go through the API, the
/// worker recalculates them into <c>att.WorkdayRecord</c> and the daily fact, <c>MissingPunchDetectionJob</c> closes
/// the workday that lacks its exit, and human resources read the period in REP-010 "Horas trabajadas vs. programadas" (<c>worked-vs-scheduled</c>) and in
/// the matrix REP-004 (BLK-F1-032 parts 32d-1 and 32d-1b). The incomplete workday appears with its flag and counts only the segment that closed; the open
/// segment gets no estimated hours (RN-025, P-2, 04 MET-018 and MET-020: "incompletas aportan solo tramos cerrados", "minutos del tramo abierto = 0").
/// </summary>
public sealed partial class WorkdayEndToEndTests
{
    [Fact]
    public async Task RF_MAR_010_CA2_the_report_of_hours_of_a_period_shows_the_incomplete_workday_flagged_with_no_hours_for_its_open_segment_and_the_complete_one_with_its_hours()
    {
        // Tuesday 9 and Wednesday 10 March 2027 in Mexico City, office 09–18 with the meal of 14–15 that does not count. Tuesday is complete: 09:00 to
        // 18:00, 8 h after the meal. Wednesday: 09:00 to 13:00, and back at 14:00 without the exit, so its workday stays open until 22:00 (the end plus the
        // grace of 4 h of Organization by default).
        var tuesday = new LocalDate(2027, 3, 9);
        var wednesday = tuesday.PlusDays(1);
        var clock = new FieldEncryptionTests.MutableClock(At(tuesday, 9, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await PlacedWorkerAsync(identity, api, NineToSix);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);

        await PunchAsync(client, clock, "ClockIn");
        clock.Now = At(tuesday, 18, 0);
        await PunchAsync(client, clock, "ClockOut");
        clock.Now = At(wednesday, 9, 0);
        await PunchAsync(client, clock, "ClockIn");
        clock.Now = At(wednesday, 13, 0);
        await PunchAsync(client, clock, "ClockOut");
        clock.Now = At(wednesday, 14, 0);
        var back = await PunchAsync(client, clock, "ClockIn");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        await DeliverAsync(worker, identity.Database);

        // 22:00 of Wednesday without the exit: the detection queues the date and its recalculation closes the workday as incomplete, with
        // MissingPunch(ClockOut) for the entry of 14:00 (RF-MAR-010 CA1, 17d-4).
        clock.Now = At(wednesday, 22, 0);
        await DetectAsync(worker);
        await RecalculateAsync(worker);
        await DeliverAsync(worker, identity.Database);
        var workdays = await RecordsAsync(worker, employee);
        workdays.Select(static row => (row.WorkdayDate, row.IsOpen, row.IsIncomplete, row.GrossMinutes, row.EffectiveMinutes)).ShouldBe(
        [
            (tuesday.ToDateOnly(), false, false, 540, 480),
            (wednesday.ToDateOnly(), false, true, 240, 240),
        ]);
        var segments = JsonNode.Parse(workdays[1].SegmentsJson)!["segments"]!.AsArray();
        segments.Count.ShouldBe(2, "the segment of 09–13 and the open one of 14:00");
        ((string?)segments[1]!["start"]!["punchId"], segments[1]!["end"]).ShouldBe((back.ToString(), (JsonNode?)null), "the open segment is kept without an end and sums zero");
        (await MissingAsync(worker, employee)).Select(static row => (row.WorkdayDate, row.MissingType, row.Status))
            .ShouldBe([(wednesday.ToDateOnly(), "ClockOut", AttendanceVocabulary.Open)]);

        // The daily fact of each date, as the reports read it.
        var facts = (await FactsAsync(worker, employee)).Where(row => row.WorkdayDate >= tuesday.ToDateOnly() && row.WorkdayDate <= wednesday.ToDateOnly()).ToList();
        facts.Select(static row => (row.WorkdayDate, row.IsIncomplete, row.MissingPunchOpenCount, row.ScheduledMinutes, row.EffectiveMinutes)).ShouldBe(
        [
            (tuesday.ToDateOnly(), false, 0, 480, 480),
            (wednesday.ToDateOnly(), true, 1, 480, 240),
        ]);

        // Thursday at noon, human resources of the work site generate the report of hours of the period, by worker and day (REP-010).
        clock.Now = At(wednesday.PlusDays(1), 12, 0);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee.Value));
        var range = $"?from={Date(tuesday)}&to={Date(wednesday)}";
        var hours = await ReportOfAsync(hr, "worked-vs-scheduled", range + "&groupBy=employee&granularity=day");
        hours["reportCode"]!.GetValue<string>().ShouldBe("REP-010");
        var rows = hours["rows"]!.AsArray();
        rows.Select(static row => (row!["groupId"]!.GetValue<Guid>(), row["periodStart"]!.GetValue<string>())).ShouldBe(
            [(employee.Value, Date(tuesday)), (employee.Value, Date(wednesday))]);
        HoursOf(rows[0]!["figures"]!["workedTime"]!)
            .ShouldBe(new WorkedHours(ScheduledMinutes: 480, WorkedMinutes: 480, DifferenceHours: 0m, Incomplete: 0), "the complete workday with its 8 h");
        HoursOf(rows[1]!["figures"]!["workedTime"]!).ShouldBe(
            new WorkedHours(ScheduledMinutes: 480, WorkedMinutes: 240, DifferenceHours: -4m, Incomplete: 1),
            "the incomplete one, flagged, with the 4 h of its closed segment and none for the open one: never the 4 h left of its schedule nor the 8 h to 22:00");
        HoursOf(hours["totals"]!["workedTime"]!).ShouldBe(
            new WorkedHours(ScheduledMinutes: 960, WorkedMinutes: 720, DifferenceHours: -4m, Incomplete: 1), "the period adds only what was punched");

        // The matrix of the same period (REP-004), both dates with worked time: the worker punches from the browser in remote work, so the complete
        // Tuesday reads "Remoto (Rm)"; the incomplete Wednesday reads "Incompleta (I)", which goes before the work mode.
        var matrix = await ReportOfAsync(hr, "REP-004", range);
        var cells = matrix["rows"]!.AsArray().ShouldHaveSingleItem()!["matrix"]!["cells"]!.AsArray();
        cells.Select(static cell => (cell!["date"]!.GetValue<string>(), cell["status"]!.GetValue<string>(), cell["worked"]!.GetValue<bool>()))
            .ShouldBe([(Date(tuesday), "Remote", true), (Date(wednesday), "Incomplete", true)]);

        // The system never creates the exit (P-2): the punches are the five of the worker.
        (await PunchesAsync(identity.Database, employee)).ShouldBe(["ClockIn", "ClockOut", "ClockIn", "ClockOut", "ClockIn"]);
    }

    /// <summary>The figures of REP-010 that RF-MAR-010 CA2 reads: <c>HP</c> and <c>HT</c> in minutes (MET-017, MET-018), <c>HT − HP</c> and <c>JI</c> (MET-020).</summary>
    private sealed record WorkedHours(long ScheduledMinutes, long WorkedMinutes, decimal DifferenceHours, long Incomplete);

    private static WorkedHours HoursOf(JsonNode workedTime) => new(
        workedTime["scheduledHours"]!["numerator"]!.GetValue<long>(),
        workedTime["workedHours"]!["numerator"]!.GetValue<long>(),
        workedTime["differenceHours"]!.GetValue<decimal>(),
        workedTime["incompleteWorkdays"]!["numerator"]!.GetValue<long>());
}
