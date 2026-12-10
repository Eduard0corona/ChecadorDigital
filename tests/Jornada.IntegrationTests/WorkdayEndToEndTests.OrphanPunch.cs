using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// TST-099 with the real modules, from the punch to the reports (BLK-F1-032 part 32d-2): a scheduled day with only a <c>ClockOut</c> goes through the API,
/// the recalculation and the daily fact, and <c>GET /reports/attendance</c> and <c>GET /reports/record-quality</c> read it as human resources do. The day
/// is in <c>ATT</c> and <c>ORPH</c> but not in <c>TRAB</c>; the entry a correction adds takes it to <c>TRAB</c> and out of <c>ORPH</c>, and the
/// invalidation of the exit takes it out of <c>ATT</c>. After each step the identity of control of MET-004 holds and so do the invariants of the sets
/// (auditoría V2-05): <c>ORPH ⊆ ATT</c>, <c>ORPH ∩ TRAB = ∅</c>, the breakdown of MET-059 adds up to its count without the resolved ones, and MET-004,
/// MET-058 and MET-059 share the same <c>CERR</c>.
/// </summary>
public sealed partial class WorkdayEndToEndTests
{
    [Fact]
    [Trait("TST", "TST-099")]
    public async Task TST_099_a_day_with_only_an_exit_attends_without_working_until_the_entry_a_correction_adds_takes_it_out_of_the_orphans()
    {
        var (started, served, clock, employee, client, day, _) = await OrphanAsync();
        await using var identity = started;
        await using var api = served;
        await using var worker = await WorkerAsync(identity.Database, clock, new RecordingJobs());
        await OrphanedAsync(worker, identity.Database, employee, day);

        // Three days later, with the evaluation of the date closed: present, not worked, one orphan.
        clock.Now = At(day.PlusDays(3), 12, 0);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee.Value));
        (await ComparableAsync(hr, day)).ShouldBe(new OrphanFigures(Expected: 1, Attended: 1, Worked: 0, Orphans: 1, WithoutRecord: 0, Corrected: 0));

        // HR proposes the entry at 09:00 and the worker accepts it: the workday of 09–18 counts 8 h, corrected; the day leaves ORPH for TRAB.
        clock.Now = At(day.PlusDays(3), 12, 5);
        var entry = ExitBody(employee, day, At(day, 9, 0), "ForgotToPunch");
        entry["proposed"]!["punchType"] = "ClockIn";
        entry["reasonText"] = "Olvidó registrar su entrada.";
        var proposal = await CorrectionAcceptanceTests.ProposedAsync(hr, entry);
        clock.Now = At(day.PlusDays(3), 12, 10);
        var (accepted, answer) = await CorrectionAcceptanceTests.AcceptAsync(client, proposal.Id, proposal.Content, Guid.NewGuid());
        accepted.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        await RecalculatedAsync(worker, identity.Database);
        var fact = await FactOfAsync(worker, employee, day);
        (fact.EffectiveMinutes, fact.IsIncomplete, fact.IsCorrected, fact.PunchByCorrectionCount).ShouldBe((480, false, true, (int?)1));
        (await ComparableAsync(hr, day)).ShouldBe(new OrphanFigures(Expected: 1, Attended: 1, Worked: 1, Orphans: 0, WithoutRecord: 0, Corrected: 1));
    }

    [Fact]
    [Trait("TST", "TST-099")]
    public async Task TST_099_a_day_with_only_an_exit_leaves_the_attendance_once_a_correction_invalidates_the_exit_and_reads_Sin_registro()
    {
        var (started, served, clock, employee, client, day, exit) = await OrphanAsync();
        await using var identity = started;
        await using var api = served;
        await using var worker = await WorkerAsync(identity.Database, clock, new RecordingJobs());
        await OrphanedAsync(worker, identity.Database, employee, day);
        clock.Now = At(day.PlusDays(3), 12, 0);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee.Value));
        (await ComparableAsync(hr, day)).ShouldBe(new OrphanFigures(Expected: 1, Attended: 1, Worked: 0, Orphans: 1, WithoutRecord: 0, Corrected: 0));

        // The exit invalidated by an accepted correction (RN-180): the day keeps no punch in force, so it is "Sin registro" and no longer an orphan.
        var invalidation = new JsonObject
        {
            ["employeeId"] = employee.Value.ToString(),
            ["workdayDate"] = Date(day),
            ["kind"] = "InvalidatePunch",
            ["targetPunchId"] = exit.ToString(),
            ["reasonCode"] = "Other",
            ["reasonText"] = "La salida se registró por error desde otro teléfono.",
        };
        clock.Now = At(day.PlusDays(3), 12, 5);
        var proposal = await CorrectionAcceptanceTests.ProposedAsync(hr, invalidation);
        clock.Now = At(day.PlusDays(3), 12, 10);
        var (accepted, answer) = await CorrectionAcceptanceTests.AcceptAsync(client, proposal.Id, proposal.Content, Guid.NewGuid());
        accepted.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        await RecalculatedAsync(worker, identity.Database);
        var fact = await FactOfAsync(worker, employee, day);
        (fact.EffectiveMinutes, fact.PunchValidCount, fact.PunchUnderReviewCount).ShouldBe((0, (int?)0, (int?)0));
        (await ComparableAsync(hr, day)).ShouldBe(new OrphanFigures(Expected: 1, Attended: 0, Worked: 0, Orphans: 0, WithoutRecord: 1, Corrected: 0));
        (await PunchesAsync(identity.Database, employee)).ShouldBe(["ClockOut"], "the exit is invalidated, never deleted (D14)");
    }

    /// <summary>
    /// The figures of TST-099 for the date: <c>|EXP ∩ CERR|</c>, <c>|ATT ∩ EXP ∩ CERR|</c>, <c>|TRAB ∩ EXP ∩ CERR|</c>, the orphans, the days "Sin
    /// registro" and the workdays corrected among the days with punches.
    /// </summary>
    private sealed record OrphanFigures(long Expected, long Attended, long Worked, long Orphans, long WithoutRecord, long Corrected);

    /// <summary>
    /// The wednesday of the other tests and a worker placed on 09–18 with the meal of 14–15 that does not count, hired two years before it and with the
    /// template from 30 days before it, who punches only their exit at 18:00 of it through the API (RN-022: valid, with no entry before it).
    /// </summary>
    private async Task<(IdentityServer Identity, ApiServer Api, FieldEncryptionTests.MutableClock Clock, EmployeeId Employee, HttpClient Client, LocalDate Day,
        Guid Exit)> OrphanAsync()
    {
        var day = new LocalDate(2027, 3, 10);
        var clock = new FieldEncryptionTests.MutableClock(At(day, 9, 0));
        var identity = await IdentityServer.StartAsync(sql);
        var api = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.Replace(ServiceDescriptor.Singleton(Gateway));
        });
        var (employee, client) = await PlacedWorkerAsync(identity, api, NineToSix, hired: Date(day.PlusYears(-2)), validFrom: Date(day.PlusDays(-30)));
        clock.Now = At(day, 18, 0);
        var exit = await PunchAsync(client, clock, "ClockOut");
        return (identity, api, clock, employee, client, day, exit);
    }

    /// <summary>The exit recalculated into the daily fact: a day with one punch in force, no time worked and the entry missing.</summary>
    private static async Task OrphanedAsync(ServiceProvider worker, TestDatabase database, EmployeeId employee, LocalDate day)
    {
        await RecalculatedAsync(worker, database);
        var fact = (await FactsAsync(worker, employee)).ShouldHaveSingleItem();
        fact.ShouldSatisfyAllConditions(
            () => fact.WorkdayDate.ShouldBe(day.ToDateOnly()),
            () => (fact.DayKind, fact.ScheduledMinutes).ShouldBe(("Workday", 480)),
            () => (fact.GrossMinutes, fact.EffectiveMinutes).ShouldBe((0, 0), "no hours are estimated for the missing entry (P-2)"),
            () => (fact.PunchCount, fact.PunchValidCount).ShouldBe(((int?)1, (int?)1)));
        (await PunchesAsync(database, employee)).ShouldBe(["ClockOut"], "the system never creates the entry (P-2)");
    }

    /// <summary>
    /// The fact of the date after a correction: the change of status rewrote the facts of d−1..d+1 (RN-030, BLK-F1-032 part 32b-3), and the neighbours
    /// are dense days without a workday, as the nightly sweep leaves them.
    /// </summary>
    private static async Task<DailyEmployeeFact> FactOfAsync(ServiceProvider worker, EmployeeId employee, LocalDate day)
    {
        var facts = await FactsAsync(worker, employee);
        facts.Select(static row => row.WorkdayDate).ShouldBe([day.PlusDays(-1).ToDateOnly(), day.ToDateOnly(), day.PlusDays(1).ToDateOnly()]);
        facts.Where(row => row.WorkdayDate != day.ToDateOnly()).ShouldAllBe(static row => row.WorkdayCount == 0);
        return facts[1];
    }

    /// <summary>The changes delivered to Attendance, the date recalculated and its recalculation delivered to the daily fact.</summary>
    private static async Task RecalculatedAsync(ServiceProvider worker, TestDatabase database)
    {
        await DeliverAsync(worker, database);
        await RecalculateAsync(worker);
        await DeliverAsync(worker, database);
    }

    /// <summary>
    /// The attendance and the record quality of the date as human resources read them, with the identity of control of MET-004 and the invariants of the
    /// sets of TST-099 checked, and its figures.
    /// </summary>
    private static async Task<OrphanFigures> ComparableAsync(HttpClient hr, LocalDate day)
    {
        var range = $"?from={Date(day)}&to={Date(day)}";
        var attendance = (await ReportOfAsync(hr, "attendance", range))["totals"]!["attendance"]!;
        var quality = (await ReportOfAsync(hr, "record-quality", range))["totals"]!["recordQuality"]!;
        var (attended, expected) = Parts(attendance["attendanceRate"]);
        var (worked, sameExpected) = Parts(attendance["workedDayRate"]);
        var orphans = Amount(attendance["orphanDays"]);
        var withoutRecord = Amount(attendance["daysWithoutRecord"]);
        var corrected = Parts(quality["correctedWorkdayRate"]).Numerator;
        attendance.ShouldSatisfyAllConditions(
            () => (attended + withoutRecord).ShouldBe(expected, "the identity of control of MET-004"),
            () => sameExpected.ShouldBe(expected, "MET-004 and MET-058 over the same CERR"),
            () => (orphans + worked).ShouldBe(attended, "ORPH ⊆ ATT, TRAB ⊆ ATT and ORPH ∩ TRAB = ∅: a day attended either worked or is an orphan"),
            () => Parts(attendance["orphanRate"]).ShouldBe((orphans, attended), "%Huérfanos over ATT with the same CERR"),
            () => (Amount(quality["orphansOpen"]) + Amount(quality["orphansClosedUnresolved"])).ShouldBe(orphans, "the breakdown of MET-059 adds up exactly"),
            () => Amount(quality["orphanDays"]).ShouldBe(orphans),
            () => quality["orphansResolved"].ShouldBeNull("HuérfanosResueltos is never added to the count, and has no source yet"),
            () => Parts(quality["workedDayRate"]).ShouldBe((worked, expected)));
        return new OrphanFigures(expected, attended, worked, orphans, withoutRecord, corrected);
    }

    private static async Task<JsonObject> ReportOfAsync(HttpClient client, string reportCode, string query)
    {
        using var response = await client.GetAsync($"/api/v1/reports/{reportCode}{query}", Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        return JsonNode.Parse(text)!.AsObject();
    }

    private static (long Numerator, long Denominator) Parts(JsonNode? metric) => (metric!["numerator"]!.GetValue<long>(), metric["denominator"]!.GetValue<long>());

    private static long Amount(JsonNode? metric) => metric!["numerator"]!.GetValue<long>();
}
