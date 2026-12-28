using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Timesheets;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.WorkdayWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>IssueTimesheetsJob</c> over SQL Server (05 §9.2; RN-169, RN-188, D21, D37; BLK-F1-028 part 28d-1). The world's week runs from Monday 8 to Sunday 14
/// March 2027 in Mexico City (UTC−6). It closes on the 15th at 06:00Z, and with the default wait of 24 h its summary is due on the 16th at 06:00Z. Ana was
/// hired on the 8th, so no earlier week has a summary. A due week gets version 1, issued only once. A late one is issued all the same. A change of
/// content gives a new version that supersedes the previous one. A summary turned off, a week exempt on every date and a week without a labour relation
/// get nothing. A week is issued in the worker's own zone. Each tenant issues its own versions. Two runs at once take turns and write one version.
/// Issuing never writes to the chain, and the log names no worker, week or content.
/// </summary>
public sealed class TimesheetIssuingTests(SqlServerFixture sql)
{
    private static readonly LocalDate Monday = new(2027, 3, 8);

    private static readonly Instant Due = Instant.FromUtc(2027, 3, 16, 6, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-084")]
    public async Task RN_169_D37_a_closed_week_gets_its_version_1_once_its_wait_passed_with_its_content_its_hash_its_term_and_one_event()
    {
        var (world, ledger, _, logs) = World();
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);
        await RecalculateAsync(database, world, TestDatabase.TenantA);

        // An hour before its wait passes: nothing.
        world.Now = Due - Duration.FromHours(1);
        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();

        // When it passes: version 1, pending, delivered when generated (PA-028-9), its term the end of the 5th day after it in Mexico City.
        world.Now = Due;
        await RunAsync(database, TestDatabase.TenantA);
        var v1 = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (v1.EmployeeId, v1.WeekStart, v1.Version, v1.Status, v1.SupersededById, v1.ChainHeadsJson).ShouldBe((Ana, Monday.ToDateOnly(), 1, "Pending", (Guid?)null, "{}"));
        (v1.GeneratedAtUtc, v1.DeliveredAtUtc, v1.CreatedAtUtc).ShouldBe((Due.ToDateTimeUtc(), Due.ToDateTimeUtc(), Due.ToDateTimeUtc()));
        v1.ResponseDueAtUtc.ShouldBe(Instant.FromUtc(2027, 3, 22, 5, 59, 59).PlusNanoseconds(999_000_000).ToDateTimeUtc());

        // The bytes kept are canonical (JCS), their SHA-256 is the hash kept, and they show the seven dates with the punches of Wednesday.
        var bytes = TimesheetSources.Decompress(v1.ContentJson);
        Jcs.IsCanonical(bytes).ShouldBeTrue();
        v1.ContentSha256.ShouldBe(SHA256.HashData(bytes));
        var document = JsonNode.Parse(bytes)!.AsObject();
        ((int)document["version"]!, document["chainHead"], (string)document["employeeId"]!, (string)document["weekStart"]!)
            .ShouldBe((1, (JsonNode?)null, Ana.Value.ToString("D"), "2027-03-08"));
        document["days"]!.AsArray().Select(static day => (string)day!["date"]!).ShouldBe([.. Enumerable.Range(8, 7).Select(static day => $"2027-03-{day:D2}")]);
        document["days"]![2]!["workdays"]![0]!["punches"]!.AsArray().Select(static punch => ((string)punch!["punchId"]!, (bool)punch["isEstimated"]!))
            .ShouldBe([(ClockIn.ToString("D"), false), (ClockOut.ToString("D"), false)]);

        // One event, of the tenant, with the version; issuing chained nothing; the log counts it, in time.
        (await IssuedAsync(database)).ShouldBe([(TestDatabase.TenantA.Value, new TimesheetIssuedV1(v1.Id, Ana, Monday))]);
        ledger.Appended.ShouldBe(0);
        JobLogs(logs).ShouldBe([(LogLevel.Information, Run(issued: 1, late: 0, raced: 0, failed: 0))]);

        // A run an hour later finds the same content: no version, no event, no log.
        world.Now = Due + Duration.FromHours(1);
        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Id.ShouldBe(v1.Id);
        (await IssuedAsync(database)).Count.ShouldBe(1);
        JobLogs(logs).Count.ShouldBe(1);
        NamesNothing(logs, v1.Id);
    }

    [Fact]
    [Trait("TST", "TST-084")]
    public async Task RN_222_D37_each_key_drives_its_own_step_the_wait_the_issue_the_window_its_timeliness_and_the_days_its_term()
    {
        // A wait of 6 h, 7 days to answer and the window of D37 of 24 h: no two keys are equal, so swapping one for another turns a step red (review of #500).
        var (world, ledger, _, logs) = World();
        world.Timesheets = world.Timesheets with { SummaryDelayHours = 6, SummaryResponseDays = 7, GenerationWindowHours = 24 };
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);
        await RecalculateAsync(database, world, TestDatabase.TenantA);
        var close = Due - Duration.FromHours(24);

        world.Now = close + Duration.FromHours(5);
        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();

        // 20 h after the close: due by the wait (6 h) and still within the window (24 h), so in time; its term ends with the 7th day after the delivery.
        world.Now = close + Duration.FromHours(20);
        await RunAsync(database, TestDatabase.TenantA);
        var v1 = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (v1.Version, v1.GeneratedAtUtc).ShouldBe((1, world.Now.ToDateTimeUtc()));
        v1.ResponseDueAtUtc.ShouldBe(Instant.FromUtc(2027, 3, 23, 5, 59, 59).PlusNanoseconds(999_000_000).ToDateTimeUtc());
        JobLogs(logs).ShouldBe([(LogLevel.Information, Run(issued: 1, late: 0, raced: 0, failed: 0))]);
    }

    [Theory]
    [Trait("TST", "TST-084")]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public async Task PA_028_23_a_week_due_within_the_six_weeks_the_sweep_looks_back_is_issued_and_one_further_back_is_not(int weeksLater, bool issued)
    {
        // Due on Tuesday 16, in the week of Monday 15. Five weeks later the week of Monday 8 is the oldest of the seven the sweep looks at; six weeks later it is out (review of #500).
        var (world, ledger, _, logs) = World();
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);
        await RecalculateAsync(database, world, TestDatabase.TenantA);

        world.Now = Due + Duration.FromDays(7 * weeksLater);
        await RunAsync(database, TestDatabase.TenantA);

        var week = (await VersionsAsync(database, TestDatabase.TenantA)).Where(static version => version.WeekStart == Monday.ToDateOnly()).ToList();
        week.Select(static version => version.Version).ShouldBe(issued ? [1] : []);
    }

    [Fact]
    [Trait("TST", "TST-084")]
    public async Task PA_028_1_a_summary_due_before_a_run_that_did_not_happen_is_issued_late_and_counted_as_late()
    {
        var (world, ledger, _, logs) = World();
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);

        world.Now = Due + Duration.FromHours(52);
        await RunAsync(database, TestDatabase.TenantA);

        var v1 = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (v1.Version, v1.GeneratedAtUtc, v1.DeliveredAtUtc).ShouldBe((1, world.Now.ToDateTimeUtc(), world.Now.ToDateTimeUtc()));
        JobLogs(logs).ShouldBe([(LogLevel.Information, Run(issued: 1, late: 1, raced: 0, failed: 0))]);
    }

    [Fact]
    public async Task RN_169_a_change_of_the_content_gives_a_new_version_that_supersedes_the_previous_one_with_the_head_of_the_chain_of_its_generation()
    {
        var (world, ledger, _, logs) = World();
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);
        await RecalculateAsync(database, world, TestDatabase.TenantA);
        world.Now = Due;
        await RunAsync(database, TestDatabase.TenantA);

        // A correction of Wednesday, and the chain of Ana now ends at seq 7.
        var correction = Guid.Parse("0199c000-0000-7000-8000-0000000003c1");
        world.Corrections = [Correction(correction, Wednesday, "Accepted")];
        var hash = Enumerable.Range(1, 32).Select(static value => (byte)value).ToArray();
        ledger.Heads[Ana] = new ChainCut(7, hash);
        world.Now = Due + Duration.FromHours(1);
        await RunAsync(database, TestDatabase.TenantA);

        var versions = await VersionsAsync(database, TestDatabase.TenantA);
        versions.Select(static version => (version.Version, version.Status)).ShouldBe([(1, "Superseded"), (2, "Pending")]);
        var (v1, v2) = (versions[0], versions[1]);
        (v1.SupersededById, v1.UpdatedAtUtc).ShouldBe(((Guid?)v2.Id, (DateTime?)world.Now.ToDateTimeUtc()));
        (v2.SupersededById, v2.GeneratedAtUtc).ShouldBe(((Guid?)null, world.Now.ToDateTimeUtc()));
        v2.ChainHeadsJson.ShouldBe($$"""{"seq":7,"entryHash":"{{Base64Url(hash)}}"}""");
        var document = JsonNode.Parse(TimesheetSources.Decompress(v2.ContentJson))!.AsObject();
        ((int)document["version"]!, (long)document["chainHead"]!["seq"]!).ShouldBe((2, 7L));
        document["days"]![2]!["corrections"]!.AsArray().Select(static item => (string)item!["correctionId"]!).ShouldBe([correction.ToString("D")]);
        (await IssuedAsync(database)).Select(static issued => issued.Event).ShouldBe([new TimesheetIssuedV1(v1.Id, Ana, Monday), new TimesheetIssuedV1(v2.Id, Ana, Monday)]);
        ledger.Appended.ShouldBe(0);

        // Version 2 comes an hour after the window of D37, yet it is not late: TST-084 measures only version 1 (review of #500).
        JobLogs(logs).ShouldBe([
            (LogLevel.Information, Run(issued: 1, late: 0, raced: 0, failed: 0)),
            (LogLevel.Information, Run(issued: 1, late: 0, raced: 0, failed: 0)),
        ]);
    }

    [Fact]
    public async Task RN_031_a_punch_out_of_sequence_after_version_1_gives_a_version_2_of_form_1_that_says_Provisional_with_its_incident_and_version_1_stays_as_issued()
    {
        // #572 §6 e (review of #572, answer 3): version 1 of the week is issued with Wednesday plain, the agreement accepted the day before. Then the end of
        // a break at 12:00 that never started arrives (RN-022: kept and not paired), the only cause of Provisional (RN-031). The recalculation changes the
        // content, so the next run issues version 2, still form 1: Provisional and the incident OutOfSequence as calculated, no new member and no minute
        // discounted. Version 1 keeps its bytes and its hash.
        var (world, ledger, _, logs) = World();
        world.Agreement = new AgreementAcceptanceHistory([new(Guid.Parse("0199c000-0000-7000-8000-0000000001a1"), 1, At(9, 0) - Duration.FromDays(1))]);
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);
        await RecalculateAsync(database, world, TestDatabase.TenantA);
        world.Now = Due;
        await RunAsync(database, TestDatabase.TenantA);
        var issued = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();

        var stray = Guid.Parse("0199c000-0000-7000-8000-000000000105");
        world.Punches =
            [Punch(WorkdayWorld.ClockIn, PunchTypeCode.ClockIn, 9), Punch(stray, PunchTypeCode.BreakEnd, 12), Punch(WorkdayWorld.ClockOut, PunchTypeCode.ClockOut, 18)];
        await RecalculateAsync(database, world, TestDatabase.TenantA);
        world.Now = Due + Duration.FromHours(1);
        await RunAsync(database, TestDatabase.TenantA);

        var versions = await VersionsAsync(database, TestDatabase.TenantA);
        versions.Select(static version => (version.Version, version.Status)).ShouldBe([(1, "Superseded"), (2, "Pending")]);
        var (v1, v2) = (versions[0], versions[1]);
        (v1.Id, v1.GeneratedAtUtc, v1.DeliveredAtUtc).ShouldBe((issued.Id, issued.GeneratedAtUtc, issued.DeliveredAtUtc));
        v1.ContentJson.ShouldBe(issued.ContentJson, "the summary already issued is not touched");
        v1.ContentSha256.ShouldBe(issued.ContentSha256);
        var before = WorkdayOfWednesday(v1);
        var after = WorkdayOfWednesday(v2);
        ((int)JsonNode.Parse(TimesheetSources.Decompress(v2.ContentJson))!["v"]!).ShouldBe(TimesheetCanonical.FormVersion);
        TimesheetCanonical.FormVersion.ShouldBe(1);
        after.Select(static member => member.Key).ShouldBe(before.Select(static member => member.Key), "the cause adds no member to form 1");
        Codes(before["flags"]).ShouldBeEmpty();
        Codes(before["incidents"]).ShouldBeEmpty();
        Codes(after["flags"]).ShouldBe(["Provisional"], "the value form 1 already had");
        Codes(after["incidents"]).ShouldBe(["OutOfSequence"]);
        ((int)after["effectiveMinutes"]!, (int)after["provisionalMinutes"]!).ShouldBe(((int)before["effectiveMinutes"]!, 0), "no minute is discounted");
        ((int)before["effectiveMinutes"]!).ShouldBe(480);
        after["punches"]!.AsArray().Select(static punch => ((string)punch!["punchId"]!, (string)punch["status"]!))
            .ShouldBe([(WorkdayWorld.ClockIn.ToString("D"), "Valid"), (stray.ToString("D"), "Valid"), (WorkdayWorld.ClockOut.ToString("D"), "Valid")]);

        static JsonObject WorkdayOfWednesday(VersionRow version) =>
            JsonNode.Parse(TimesheetSources.Decompress(version.ContentJson))!["days"]![2]!["workdays"]!.AsArray().ShouldHaveSingleItem()!.AsObject();

        static List<string> Codes(JsonNode? codes) => [.. codes!.AsArray().Select(static code => (string)code!)];
    }

    [Fact]
    public async Task D21_a_summary_turned_off_is_not_issued_but_a_week_already_issued_still_gets_a_version_for_each_change()
    {
        var (world, ledger, _, logs) = World();
        world.Timesheets = world.Timesheets with { WeeklySummaryEnabled = false };
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);

        world.Now = Due + Duration.FromHours(1);
        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await IssuedAsync(database)).ShouldBeEmpty();

        // Turned on: version 1. Turned off again: a correction still gives version 2 (SUPUESTO of part 28a).
        world.Timesheets = world.Timesheets with { WeeklySummaryEnabled = true };
        await RunAsync(database, TestDatabase.TenantA);
        world.Timesheets = world.Timesheets with { WeeklySummaryEnabled = false };
        world.Corrections = [Correction(Guid.Parse("0199c000-0000-7000-8000-0000000003c2"), Wednesday, "PendingEmployee")];
        world.Now += Duration.FromHours(1);
        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).Select(static version => version.Version).ShouldBe([1, 2]);
    }

    [Fact]
    public async Task RN_241_a_week_exempt_on_every_date_with_a_labour_relation_or_without_any_gets_nothing_and_one_exempt_in_part_gets_its_seven_dates()
    {
        var (world, ledger, _, logs) = World();
        var registration = new Registration { Exempt = [.. Enumerable.Range(0, 7).Select(static day => Monday.PlusDays(day))] };
        await using var database = await CreateAsync(world, ledger, registration, logs);
        world.Now = Due + Duration.FromHours(1);

        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty("exempt on all seven dates");

        // Hired on Thursday and exempt on every date until Saturday: exempt on every date of the labour relation, and the earlier ones do not count.
        world.Employment = (Monday.PlusDays(3), null);
        registration.Exempt = [.. Enumerable.Range(3, 3).Select(static day => Monday.PlusDays(day)).Append(Monday.PlusDays(6))];
        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty("exempt on the four dates of its labour relation");

        // Hired the next Monday: no labour relation in the week.
        world.Employment = (Monday.PlusDays(7), null);
        registration.Exempt = [];
        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty("no labour relation in the week");

        // Hired on Monday and exempt from Monday to Thursday: the summary, with its seven dates.
        world.Employment = (Monday, null);
        registration.Exempt = [.. Enumerable.Range(0, 4).Select(static day => Monday.PlusDays(day))];
        await RunAsync(database, TestDatabase.TenantA);
        var v1 = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        JsonNode.Parse(TimesheetSources.Decompress(v1.ContentJson))!["days"]!.AsArray().Count.ShouldBe(7);
    }

    [Fact]
    public async Task RN_006_D37_the_week_closes_at_midnight_in_the_zone_of_the_worker_and_its_term_ends_at_midnight_there()
    {
        var (world, ledger, _, logs) = World();
        world.Zone = "America/Tijuana";
        world.Employment = (new LocalDate(2027, 3, 1), null);
        world.Timesheets = world.Timesheets with { WeeklySummaryEnabled = true };
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);

        // The week of 1 to 7 March closes on the 8th at 00:00 in Tijuana (UTC−8), 08:00Z: at 07:00Z on the 9th, 23 h after it, nothing (in Mexico City it
        // would be due since 06:00Z).
        world.Now = Instant.FromUtc(2027, 3, 9, 7, 0);
        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();

        // At 08:00Z: version 1. Its term ends with the 14th in Tijuana, which moves to UTC−7 that day: 07:00Z on the 15th.
        world.Now = Instant.FromUtc(2027, 3, 9, 8, 0);
        await RunAsync(database, TestDatabase.TenantA);
        var v1 = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (v1.WeekStart, v1.ResponseDueAtUtc).ShouldBe((new DateOnly(2027, 3, 1), Instant.FromUtc(2027, 3, 15, 6, 59, 59).PlusNanoseconds(999_000_000).ToDateTimeUtc()));
        JobLogs(logs).ShouldBe([(LogLevel.Information, Run(issued: 1, late: 0, raced: 0, failed: 0))]);
    }

    [Fact]
    public async Task SEC_002_each_tenant_issues_and_compares_only_its_own_versions()
    {
        var (world, ledger, _, logs) = World();
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);
        await RecalculateAsync(database, world, TestDatabase.TenantA);
        world.Now = Due;
        await RunAsync(database, TestDatabase.TenantA);
        var a = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();

        // B does not see the version of A: it issues its own version 1, from its own workdays (none), and A keeps its one.
        await RunAsync(database, TestDatabase.TenantB);
        var b = (await VersionsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        (b.Version, b.Id == a.Id, b.ContentSha256.SequenceEqual(a.ContentSha256)).ShouldBe((1, false, false));
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Id.ShouldBe(a.Id);
        (await IssuedAsync(database)).ShouldBe([
            (TestDatabase.TenantA.Value, new TimesheetIssuedV1(a.Id, Ana, Monday)),
            (TestDatabase.TenantB.Value, new TimesheetIssuedV1(b.Id, Ana, Monday)),
        ]);
    }

    [Fact]
    public async Task Two_runs_at_once_take_turns_on_the_week_and_write_one_version_and_one_event_with_no_error_in_any_log()
    {
        var (world, ledger, _, logs) = World();
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);
        world.Now = Due;

        // Each reading of a date waits, so both runs read the week at the same time unless one waits for the other on its lock.
        world.WhileReadingDay = () => Task.Delay(50, Token);
        await Task.WhenAll(RunAsync(database, TestDatabase.TenantA), RunAsync(database, TestDatabase.TenantA));

        // The second one found the version of the first: unchanged, so it logged nothing, and nothing hit the unique key (whose error names the worker).
        var v1 = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (await IssuedAsync(database)).ShouldBe([(TestDatabase.TenantA.Value, new TimesheetIssuedV1(v1.Id, Ana, Monday))]);
        JobLogs(logs).ShouldBe([(LogLevel.Information, Run(issued: 1, late: 0, raced: 0, failed: 0))]);
        logs.Snapshot().ShouldAllBe(static log => log.Level < LogLevel.Warning);
        NamesNothing(logs, v1.Id);
    }

    [Fact]
    public async Task A_command_that_fails_writes_nothing_is_logged_by_its_type_alone_and_the_next_run_issues_the_week()
    {
        // The first reading of a date throws: the command fails inside its transaction (review of #500).
        var (world, ledger, _, logs) = World();
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);
        await RecalculateAsync(database, world, TestDatabase.TenantA);
        var throws = 1;
        world.WhileReadingDay = () => Interlocked.Exchange(ref throws, 0) == 1 ? throw new InvalidOperationException("Ana, 2027-03-10") : Task.CompletedTask;

        world.Now = Due;
        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await IssuedAsync(database)).ShouldBeEmpty();
        JobLogs(logs).ShouldBe([
            (LogLevel.Warning, "The issuing of a weekly summary failed (InvalidOperationException); the next run tries again."),
            (LogLevel.Information, Run(issued: 0, late: 0, raced: 0, failed: 1)),
        ]);
        logs.Snapshot().ShouldAllBe(static log => !log.Message.Contains("Ana") && !log.Message.Contains("2027-03-10"));

        // The next run issues the week (late by then): the failure left nothing half written.
        world.Now = Due + Duration.FromHours(1);
        await RunAsync(database, TestDatabase.TenantA);
        var v1 = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (await IssuedAsync(database)).ShouldBe([(TestDatabase.TenantA.Value, new TimesheetIssuedV1(v1.Id, Ana, Monday))]);
        JobLogs(logs)[^1].ShouldBe((LogLevel.Information, Run(issued: 1, late: 1, raced: 0, failed: 0)));
    }

    [Fact]
    public async Task A_failure_after_the_new_version_is_saved_and_before_the_commit_leaves_version_1_pending_with_no_version_2_and_one_event()
    {
        // The commit fails after SaveChanges and after the outbox is written (a participant of the commit): nothing of version 2 may stay (review of #500).
        var (world, ledger, _, logs) = World();
        var fault = new CommitFault();
        await using var database = await CreateAsync(world, ledger, new Registration(), logs, fault: fault);
        await RecalculateAsync(database, world, TestDatabase.TenantA);
        world.Now = Due;
        await RunAsync(database, TestDatabase.TenantA);
        var v1 = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();

        world.Corrections = [Correction(Guid.Parse("0199c000-0000-7000-8000-0000000003c3"), Wednesday, "Accepted")];
        world.Now = Due + Duration.FromHours(1);
        fault.Armed = true;
        await RunAsync(database, TestDatabase.TenantA);

        var after = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (after.Id, after.Version, after.Status, after.SupersededById, after.UpdatedAtUtc).ShouldBe((v1.Id, 1, "Pending", (Guid?)null, (DateTime?)null));
        (await IssuedAsync(database)).ShouldBe([(TestDatabase.TenantA.Value, new TimesheetIssuedV1(v1.Id, Ana, Monday))]);
        // Every command of the run fails at its commit, one per week the sweep looks at.
        JobLogs(logs)[^1].ShouldBe((LogLevel.Information, Run(issued: 0, late: 0, raced: 0, failed: 7)));

        // Without the failure, the next run issues version 2.
        fault.Armed = false;
        world.Now += Duration.FromHours(1);
        await RunAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).Select(static version => (version.Version, version.Status)).ShouldBe([(1, "Superseded"), (2, "Pending")]);
    }

    [Fact]
    public async Task RN_006_each_week_of_the_sweep_starts_by_the_week_start_day_in_force_on_its_own_date_and_a_date_that_is_not_one_is_skipped()
    {
        // Weeks start on Monday until Sunday 28 March and on Sunday from Monday 29. On Tuesday 6 April the current week starts on Sunday 4. The weeks of
        // March, by the value in force then, are still issued: a sweep with today's value would ask for Sunday 7 March, never a first day then (review of
        // #500). Tuesday 30 March gives Sunday 28 by the new value, a Monday-week date by the old one: skipped and counted, never thrown (PA-028-25).
        var (world, ledger, _, logs) = World();
        world.WeekStartDayOn = static day => day < new LocalDate(2027, 3, 29) ? "Monday" : "Sunday";
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);
        await RecalculateAsync(database, world, TestDatabase.TenantA);

        world.Now = Instant.FromUtc(2027, 4, 6, 12, 0);
        await RunAsync(database, TestDatabase.TenantA);

        (await VersionsAsync(database, TestDatabase.TenantA)).Select(static version => version.WeekStart)
            .ShouldBe([new DateOnly(2027, 3, 8), new DateOnly(2027, 3, 15), new DateOnly(2027, 3, 22)]);
        JobLogs(logs).ShouldBe([(LogLevel.Information, Run(issued: 3, late: 3, raced: 0, failed: 0, skipped: 1))]);
    }

    [Fact]
    public async Task RN_006_a_date_that_is_not_the_first_day_of_its_week_by_the_value_in_force_on_it_is_an_explicit_result_not_an_exception()
    {
        var (world, ledger, _, logs) = World();
        await using var database = await CreateAsync(world, ledger, new Registration(), logs);
        world.Now = Due;

        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new IssueTimesheetCommand(Ana, Monday.PlusDays(-1)), Token);

        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        result.Value.ShouldBe(new TimesheetIssueOutcome(TimesheetIssueResult.NotAWeekStart));
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_recurring_job_runs_every_hour_and_enqueues_one_run_per_tenant_in_operation_in_the_queue_default()
    {
        var (world, ledger, _, logs) = World();
        await using var database = await CreateAsync(world, ledger, new Registration(), logs, withJobs: true);
        await using (var scope = database.Services.CreateAsyncScope())
        {
            var client = new RecordingClient();
            var tenants = new FixedTenantDirectory(TestDatabase.TenantA, TestDatabase.TenantB);
            await ActivatorUtilities.CreateInstance<IssueTimesheetsFanOut>(scope.ServiceProvider, tenants, client).RunAsync(Token);
            client.Created.Select(static created => (created.Job.Type, created.Job.Method.Name, created.Job.Queue, created.State.Name, created.Job.Args[0])).ShouldBe([
                (typeof(IssueTimesheetsJob), nameof(IssueTimesheetsJob.RunAsync), JornadaQueues.Default, EnqueuedState.StateName, (object)TestDatabase.TenantA),
                (typeof(IssueTimesheetsJob), nameof(IssueTimesheetsJob.RunAsync), JornadaQueues.Default, EnqueuedState.StateName, TestDatabase.TenantB),
            ]);
        }

        var schedule = database.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<IssueTimesheetsSchedule>().ShouldHaveSingleItem();
        await schedule.StartAsync(Token);
        using var connection = database.Services.GetRequiredService<JobStorage>().GetConnection();
        var recurring = connection.GetRecurringJobs([IssueTimesheetsSchedule.RecurringJobId]).ShouldHaveSingleItem();
        (recurring.Cron, recurring.Queue, recurring.TimeZoneId, recurring.Job.Type).ShouldBe(("0 * * * *", JornadaQueues.Default, "Etc/UTC", typeof(IssueTimesheetsFanOut)));
    }

    private static (WorkdayWorld World, Ledger Ledger, Registration Registration, AnchorWorld.CapturedLogs Logs) World() =>
        (new WorkdayWorld
        {
            Punches = [Punch(WorkdayWorld.ClockIn, PunchTypeCode.ClockIn, 9), Punch(WorkdayWorld.ClockOut, PunchTypeCode.ClockOut, 18)],
            Employment = (Monday, null),
            Now = At(19, 0),
        }, new Ledger(), new Registration(), new AnchorWorld.CapturedLogs());

    private Task<TestDatabase> CreateAsync(
        WorkdayWorld world, Ledger ledger, Registration registration, AnchorWorld.CapturedLogs logs, bool withJobs = false, CommitFault? fault = null) =>
        TestDatabase.CreateAsync(sql, withAttendance: true, withOutbox: true, withJobs: withJobs, configure: services =>
        {
            if (fault is not null)
            {
                services.AddSingleton<ICommitParticipant>(fault);
            }

            services.AddLogging(builder => builder.AddProvider(logs));
            services.AddMetrics();
            if (withJobs)
            {
                services.AddJornadaJobServer(static options => options.WorkerCount = 1);
            }
            else
            {
                services.AddUnusedHangfire();
            }

            services.AddSingleton<IIntegrityLedger>(ledger);
            services.AddSingleton<IRegistrationRules>(registration);
            services.AddSingleton<ICanonicalJson>(new Canonical());
            services.AddAttendanceModule();
            services.AddUnusedWorkdayReadServices();
            services.AddAttendanceWorker();
            services.AddOutboxDispatcher();
            services.AddSingleton<ITenantDirectory>(new FixedTenantDirectory(TestDatabase.TenantA));
            world.Register(services);
        });

    private static async Task RecalculateAsync(TestDatabase database, WorkdayWorld world, TenantId tenant)
    {
        world.Now = At(19, 0);
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecalculateWorkdayCommand(Ana, Wednesday, "PunchRecorded"), Token);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
    }

    private static async Task RunAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IssueTimesheetsJob>().RunAsync(tenant, Token);
    }

    private static async Task<List<VersionRow>> VersionsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        var rows = await context.Timesheets.AsNoTracking().OrderBy(static row => row.WeekStart).ThenBy(static row => row.Version).ToListAsync(Token);
        return [.. rows.Select(static row => new VersionRow(
            row.Id, row.EmployeeId, row.WeekStart, row.Version, row.ContentJson, row.ContentSha256, row.ChainHeadsJson, row.Status, row.GeneratedAtUtc,
            row.DeliveredAtUtc, row.ResponseDueAtUtc, row.SupersededById, row.CreatedAtUtc, row.UpdatedAtUtc))];
    }

    private static async Task<List<(Guid Tenant, TimesheetIssuedV1 Event)>> IssuedAsync(TestDatabase database) =>
        [.. (await PunchPipelineTests.EventsAsync(database)).Where(static message => message.Type == nameof(TimesheetIssuedV1))
            .Select(static message => (message.TenantId, PunchPipelineTests.Read<TimesheetIssuedV1>(message)))];

    private static List<(LogLevel Level, string Message)> JobLogs(AnchorWorld.CapturedLogs logs) =>
        [.. logs.Snapshot().Where(static log => log.Message.Contains("IssueTimesheetsJob", StringComparison.Ordinal) || log.Message.Contains("weekly summary", StringComparison.Ordinal))];

    private static string Run(int issued, int late, int raced, int failed, int skipped = 0) =>
        $"IssueTimesheetsJob issued {issued} weekly summaries ({late} after the window of D37); {raced} weeks were issued by another run; {skipped} did not start on the first day of the week in force on them; {failed} failed and wait for the next run.";

    // No log names the worker, the week, the version or the content.
    private static void NamesNothing(AnchorWorld.CapturedLogs logs, Guid version) =>
        logs.Snapshot().ShouldAllBe(log =>
            !log.Message.Contains(Ana.Value.ToString(), StringComparison.OrdinalIgnoreCase)
            && !log.Message.Contains(version.ToString(), StringComparison.OrdinalIgnoreCase)
            && !log.Message.Contains("2027-03-08", StringComparison.Ordinal)
            && !log.Message.Contains(WorkdayWorld.ClockIn.ToString(), StringComparison.OrdinalIgnoreCase));

    private static CorrectionOfDay Correction(Guid id, LocalDate date, string status) => new(
        id, date, "ChangeTime", "Employee", status, null, null, null, null, null, null, UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000003b1")),
        At(20, 0), At(20, 0), null, null, []);

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record VersionRow(
        Guid Id, EmployeeId EmployeeId, DateOnly WeekStart, int Version, byte[] ContentJson, byte[] ContentSha256, string ChainHeadsJson, string Status,
        DateTime GeneratedAtUtc, DateTime DeliveredAtUtc, DateTime ResponseDueAtUtc, Guid? SupersededById, DateTime CreatedAtUtc, DateTime? UpdatedAtUtc);

    /// <summary>The chain of the workers: the heads a test sets, and a count of the entries anything tried to append.</summary>
    private sealed class Ledger : IIntegrityLedger
    {
        private int _appended;

        public Dictionary<EmployeeId, ChainCut> Heads { get; } = [];

        public int Appended => _appended;

        public Task<LedgerReceipt> AppendAsync(LedgerFact fact, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _appended);
            throw new InvalidOperationException("Issuing a weekly summary chains nothing.");
        }

        public Task<IReadOnlyDictionary<EmployeeId, ChainCut>> GetChainHeadsAsync(IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<EmployeeId, ChainCut>>(employees.Where(Heads.ContainsKey).ToDictionary(static employee => employee, employee => Heads[employee]));

        public Task<IReadOnlyDictionary<long, string>> GetFingerprintsAsync(EmployeeId employee, IReadOnlyCollection<long> seqs, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, ReadOnlyMemory<byte>>> GetEntryHashesAsync(
            EmployeeId employee, IReadOnlyCollection<long> seqs, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ChainedFact?> GetFactAsync(EmployeeId employee, long seq, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>RN-241 as the test sets it: exempt on the dates of <see cref="Exempt"/>, subject on every other.</summary>
    private sealed class Registration : IRegistrationRules
    {
        public HashSet<LocalDate> Exempt { get; set; } = [];

        public Task<RegistrationObligation> GetObligationAsync(EmployerRegistrationProfile employer, LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<RegistrationSubjection> GetSubjectionAsync(
            EmployeeRegistrationProfile employee, IReadOnlyList<RegistrationExemptionRule> tenantExemptions, LocalDate day, CancellationToken cancellationToken) =>
            Task.FromResult(new RegistrationSubjection(employee.EmployeeId == Ana.Value && Exempt.Contains(day), [], [], []));
    }

    /// <summary>The canonical JSON of the repository (JCS, as <c>jornada-verify</c> computes it).</summary>
    private sealed class Canonical : ICanonicalJson
    {
        public byte[] Sha256(JsonObject value) => SHA256.HashData(Jcs.Canonicalize(value));

        public byte[] Canonicalize(JsonObject value) => Jcs.Canonicalize(value);
    }

    /// <summary>A participant of the commit that fails while it is armed: after the handler saved its rows and the outbox wrote its events.</summary>
    internal sealed class CommitFault : ICommitParticipant
    {
        public bool Armed { get; set; }

        public Task BeforeCommitAsync(CancellationToken cancellationToken) =>
            Armed ? throw new InvalidOperationException("The commit failed after the rows were saved.") : Task.CompletedTask;
    }

    /// <summary>The jobs the fan-out created, and their state.</summary>
    private sealed class RecordingClient : IBackgroundJobClient
    {
        public List<(Job Job, IState State)> Created { get; } = [];

        public string Create(Job job, IState state)
        {
            Created.Add((job, state));
            return Created.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException();
    }
}
