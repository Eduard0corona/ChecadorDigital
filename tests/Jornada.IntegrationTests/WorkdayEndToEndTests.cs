using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance;
using Jornada.Modules.Notifications;
using Jornada.Modules.Organization;
using Jornada.Modules.Platform;
using Jornada.Modules.Reporting;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Requests;
using Jornada.Modules.Scheduling;
using Jornada.Modules.TimeTracking;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The calculated workday with the real modules, from the punch to the missing punch (BLK-F1-017 part 17d-4): the punches go through the API
/// (<c>RecordPunch</c>, 05 §7.1), the worker delivers their <c>WorkdayInputsChangedV1</c> to the consumer of Attendance, which queues the dates in
/// <c>att.RecalcQueue</c>, and <see cref="RecalculateWorkdaysJob"/> recalculates them with the context of the day of Scheduling, the punches in force of
/// TimeTracking, the policies of Organization and the legal parameters of Platform; <see cref="MissingPunchDetectionJob"/> queues the open workday once
/// its deadline passed. Each recalculation reaches Reporting, which writes the daily fact of the date (part 17f-2), and sends to TimeTracking the punches
/// it finds out of sequence (BLK-F1-018 part 18e). The API and the worker share the database and the clock of the test; the jobs run when the test says
/// (no Hangfire server).
/// </summary>
public sealed partial class WorkdayEndToEndTests(SqlServerFixture sql)
{
    internal const string NineToSix =
        """{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}]}""";

    private const string TenToSix = """{"segments":[{"start":"22:00","end":"06:00"}]}""";

    private static readonly DateTimeZone MexicoCity = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    private static readonly TenantId Tenant = TestDatabase.TenantA;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_MAR_010_CA1_an_entry_with_a_schedule_until_18_00_lacks_its_exit_at_22_00_and_its_workday_is_incomplete_without_estimated_hours()
    {
        // Wednesday 10 March 2027 in Mexico City (UTC−6 all year): office 09–18 with a meal of 14–15 that does not count; the grace of the missing exit is
        // the one of Organization by default (4 h), so the workday stays open until 22:00.
        var wednesday = new LocalDate(2027, 3, 10);
        var clock = new FieldEncryptionTests.MutableClock(At(wednesday, 9, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await PlacedWorkerAsync(identity, api, NineToSix);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);

        // 09:00: the entry, through the API. Its change reaches the queue and the job of the tenant recalculates the date: one workday, open until 22:00.
        await PunchAsync(client, clock, "ClockIn");
        await DeliverAsync(worker, identity.Database);
        jobs.Enqueued.ShouldBe([Tenant], "the consumer asks for the job of the tenant");
        await RecalculateAsync(worker);
        var open = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem();
        open.ShouldSatisfyAllConditions(
            () => open.WorkdayDate.ShouldBe(wednesday.ToDateOnly()),
            () => (open.ReferenceTimeZone, open.WorkdayType, open.ScheduledMinutes).ShouldBe(("America/Mexico_City", "Day", 480)),
            () => (open.FirstClockInUtc, open.LastClockOutUtc).ShouldBe((At(wednesday, 9, 0).ToDateTimeUtc(), (DateTime?)null)),
            () => (open.IsOpen, open.OpenUntilUtc).ShouldBe((true, (DateTime?)At(wednesday, 22, 0).ToDateTimeUtc()), "the end of the schedule plus 4 h (RN-005)"),
            () => open.IsIncomplete.ShouldBeFalse("an open workday does not lack its exit yet"));
        (await MissingAsync(worker, employee)).ShouldBeEmpty();

        // The recalculation publishes WorkdayRecalculatedV1 and the worker delivers it to Reporting, which writes the daily fact of the date (17f-2).
        await DeliverAsync(worker, identity.Database);
        var openFact = (await FactsAsync(worker, employee)).ShouldHaveSingleItem();
        openFact.ShouldSatisfyAllConditions(
            () => (openFact.WorkdayDate, openFact.FactVersion, openFact.WorkdayCount).ShouldBe((wednesday.ToDateOnly(), 1, 1)),
            () => (openFact.DayKind, openFact.ScheduledMinutes, openFact.ReferenceTimeZone).ShouldBe(("Workday", 480, "America/Mexico_City")),
            () => (openFact.IsOpen, openFact.IsIncomplete, openFact.MissingPunchOpenCount).ShouldBe((true, false, 0)),
            () => openFact.WorkSiteId.ShouldNotBe(Guid.Empty),
            () => (openFact.PunchCount, openFact.PunchInvalidatedCount, openFact.PunchByCorrectionCount)
                .ShouldBe(((int?)1, (int?)0, (int?)0), "its entry, counted by TimeTracking (BLK-F1-032 part 32b-3)"));

        // 21:59: the detection of the tenant finds nothing past its deadline.
        clock.Now = At(wednesday, 21, 59);
        await DetectAsync(worker);
        jobs.Enqueued.Count.ShouldBe(1);
        (await QueueAsync(worker)).ShouldBeEmpty();

        // 22:00 without the exit (RF-MAR-010 CA1): the detection queues the date and asks for the job, whose recalculation closes the workday as incomplete
        // with no estimated hours and opens MissingPunch(ClockOut).
        clock.Now = At(wednesday, 22, 0);
        await DetectAsync(worker);
        jobs.Enqueued.ShouldBe([Tenant, Tenant]);
        (await QueueAsync(worker)).ShouldBe([(employee, wednesday.ToDateOnly(), MissingPunchDetectionJob.Reason)]);
        await RecalculateAsync(worker);
        var incomplete = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem();
        incomplete.ShouldSatisfyAllConditions(
            () => (incomplete.IsOpen, incomplete.OpenUntilUtc, incomplete.IsIncomplete).ShouldBe((false, (DateTime?)null, true)),
            () => (incomplete.FirstClockInUtc, incomplete.LastClockOutUtc).ShouldBe((At(wednesday, 9, 0).ToDateTimeUtc(), (DateTime?)null)),
            () => (incomplete.GrossMinutes, incomplete.EffectiveMinutes, incomplete.ProvisionalMinutes, incomplete.OrdinaryMinutes)
                .ShouldBe((0, 0, 0, 0), "no hours are estimated for the missing exit (RF-MAR-010 CA1, P-2)"));
        var missing = (await MissingAsync(worker, employee)).ShouldHaveSingleItem();
        (missing.WorkdayDate, missing.MissingType, missing.Status, missing.DetectedAtUtc)
            .ShouldBe((wednesday.ToDateOnly(), "ClockOut", AttendanceVocabulary.Open, At(wednesday, 22, 0).ToDateTimeUtc()));
        (await QueueAsync(worker)).ShouldBeEmpty();
        await DeliverAsync(worker, identity.Database);
        var incompleteFact = (await FactsAsync(worker, employee)).ShouldHaveSingleItem();
        incompleteFact.ShouldSatisfyAllConditions(
            () => incompleteFact.FactVersion.ShouldBe(2),
            () => (incompleteFact.IsOpen, incompleteFact.IsIncomplete, incompleteFact.MissingPunchOpenCount).ShouldBe((false, true, 1)),
            () => (incompleteFact.GrossMinutes, incompleteFact.EffectiveMinutes).ShouldBe((0, 0), "the fact estimates no hours either"),
            () => incompleteFact.PunchCount.ShouldBe(1, "the entry alone: the missing exit is not a punch"));

        // The system detects and asks for a correction; it never creates the exit (P-2). The event goes out once, for Notifications (RF-MAR-010).
        (await PunchesAsync(identity.Database, employee)).ShouldBe(["ClockIn"]);
        (await EventsAsync(identity.Database, nameof(MissingPunchDetectedV1))).ShouldHaveSingleItem().TenantId.ShouldBe(Tenant.Value);
    }

    [Fact]
    public async Task RF_MAR_008_CA1_a_shift_from_22_00_to_06_00_punched_at_21_55_and_06_03_is_one_night_workday_of_the_date_of_its_start_with_8_h_08_min_gross()
    {
        // Monday 8 March 2027 in Mexico City: the shift of 22:00 to 06:00 of Monday ends on Tuesday (8 h, over the 7 h of art. 61, so the administrator
        // accepts the warnings of RN-047). The entry of 21:55 is within the window of association of the shift (± 4 h of its start), so its workday has the
        // date of Monday (RN-004).
        var monday = new LocalDate(2027, 3, 8);
        var tuesday = monday.PlusDays(1);
        var clock = new FieldEncryptionTests.MutableClock(At(monday, 21, 55));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await PlacedWorkerAsync(identity, api, TenToSix, acceptWarnings: true);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);

        // 21:55: the entry. After midnight the workday of Monday is still open, until its end plus 4 h (10:00 of Tuesday).
        await PunchAsync(client, clock, "ClockIn");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        clock.Now = At(tuesday, 0, 30);
        await DetectAsync(worker);
        (await QueueAsync(worker)).ShouldBeEmpty("its deadline, 10:00 of Tuesday, has not passed: the change of calendar day does not close it");
        jobs.Enqueued.Count.ShouldBe(1, "nor does the detection ask for the job");

        // A recalculation at 00:30, before the deadline, keeps it open and opens no missing punch (RN-005, RN-025).
        await RequeueAsync(worker, employee, monday, clock.Now);
        await RecalculateAsync(worker);
        (await QueueAsync(worker)).ShouldBeEmpty("the recalculation took the date");
        var open = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem();
        (open.WorkdayDate, open.IsOpen, open.OpenUntilUtc).ShouldBe((monday.ToDateOnly(), true, (DateTime?)At(tuesday, 10, 0).ToDateTimeUtc()));
        (await MissingAsync(worker, employee)).ShouldBeEmpty();

        // 06:03 of Tuesday: the exit closes the same workday.
        clock.Now = At(tuesday, 6, 3);
        await PunchAsync(client, clock, "ClockOut");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var night = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem("one workday, not one per calendar day");
        night.ShouldSatisfyAllConditions(
            () => night.WorkdayDate.ShouldBe(monday.ToDateOnly(), "the date of the start of its shift"),
            () => (night.FirstClockInUtc, night.LastClockOutUtc).ShouldBe((At(monday, 21, 55).ToDateTimeUtc(), (DateTime?)At(tuesday, 6, 3).ToDateTimeUtc())),
            () => night.GrossMinutes.ShouldBe(8 * 60 + 8, "8 h 08 min gross"),
            () => (night.WorkdayType, night.ActualWorkdayType).ShouldBe(("Night", "Night")),
            () => (night.IsOpen, night.OpenUntilUtc, night.IsIncomplete).ShouldBe((false, (DateTime?)null, false)));
        (await MissingAsync(worker, employee)).ShouldBeEmpty();
        (await QueueAsync(worker)).ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_022_an_exit_17_h_after_its_entry_is_valid_when_recorded_and_the_recalculation_sends_it_to_review_with_OutOfSequence_and_a_validation_stays()
    {
        // Wednesday 10 March 2027, office 09–18: the entry at 09:00 and the exit at 02:00 of Thursday, 17 h later. The punch path closed the workday at
        // 22:00 (RN-005: the end plus 4 h), so the exit arrives without a segment open and is valid. The engine pairs the punches again in the order of
        // their time: an exit after ClockIn + open_workday_max_hours (16 h) is the late exit of the open workday, which enters it out of sequence (RN-005,
        // RN-022) and goes "en revisión" (D18).
        var wednesday = new LocalDate(2027, 3, 10);
        var thursday = wednesday.PlusDays(1);
        var clock = new FieldEncryptionTests.MutableClock(At(wednesday, 9, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await PlacedWorkerAsync(identity, api, NineToSix);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);

        await PunchAsync(client, clock, "ClockIn");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        (await SignalsSentAsync(identity.Database)).ShouldBeEmpty("nothing is out of sequence yet");

        clock.Now = At(thursday, 2, 0);
        var exit = await PunchAsync(client, clock, "ClockOut");
        var before = PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", exit));
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);

        // The recalculation keeps the anomaly in the workday of Wednesday and sends AddRiskSignalV1 with the rows (RN-022: "p → UnderReview").
        var workday = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem();
        (workday.WorkdayDate, workday.LastClockOutUtc, workday.IsIncomplete).ShouldBe((wednesday.ToDateOnly(), (DateTime?)null, true), "the late exit is not paired");
        (workday.IsProvisional, workday.IsUnclassifiedBreakPending, workday.ProvisionalMinutes)
            .ShouldBe((true, false, 0), "RN-031 (#572 §6 d): the exit is still valid, and its sequence alone makes the workday provisional, with no minute");
        JsonNode.Parse(workday.SegmentsJson)!["anomalies"]!.AsArray()
            .ShouldContain(anomaly => (string?)anomaly!["code"] == "OutOfSequence" && (string?)anomaly["punchId"] == exit.ToString());
        (await SignalsSentAsync(identity.Database)).ShouldBe([new AddRiskSignalV1(exit, SignalCode.OutOfSequence, SignalSeverityCode.Medium)]);

        // TimeTracking adds the signal beside the punch and sends it to review (part 18b), with Attendance as the detector; the punch is not touched.
        clock.Now = At(thursday, 2, 5);
        await DeliverAsync(worker, identity.Database);
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, exit)).ShouldBe([("OutOfSequence", "Medium", (short)30, "Async", (long?)3, clock.Now.ToDateTimeUtc())]);
        var view = await PunchPipelineTests.RowAsync(identity.Database, "SELECT CurrentStatus, StatusReasonCode, RiskScore, MaxSeverity FROM [time].PunchView WHERE PunchId = @id;", exit);
        ((string?)view["CurrentStatus"], (string?)view["StatusReasonCode"], (short?)view["RiskScore"], (string?)view["MaxSeverity"])
            .ShouldBe(("UnderReview", "OutOfSequence", (short?)30, "Medium"));
        var change = await PunchPipelineTests.RowAsync(identity.Database, "SELECT FromStatus, ToStatus, Reason, ActorKind FROM [time].PunchStatusChange WHERE PunchId = @id;", exit);
        ((string?)change["FromStatus"], (string?)change["ToStatus"], (string?)change["Reason"], (string?)change["ActorKind"])
            .ShouldBe(("Valid", "UnderReview", "AsyncSignalEscalation", "System"));
        PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", exit))
            .ShouldBe(before, "the signal is a fact beside the punch (D18)");
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee.Value);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "PunchRecorded", "PunchSignalAdded", "PunchStatusChanged"]);
        JsonNode.DeepEquals(PunchPipelineTests.BodyOf(chain.Entries[2]), new JsonObject
        {
            ["punchId"] = exit.ToString(),
            ["signal"] = "OutOfSequence",
            ["severity"] = "Medium",
            ["detector"] = "Attendance",
        }).ShouldBeTrue(PunchPipelineTests.BodyOf(chain.Entries[2]).ToJsonString());

        // The change of status queued the dates again: the recalculation sends the punch again, and TimeTracking, which already has its signal, adds
        // nothing (one signal, the same four entries).
        await RecalculateAsync(worker);
        (await SignalsSentAsync(identity.Database)).Count.ShouldBe(2, "each recalculation sends the punch out of sequence");
        await DeliverAsync(worker, identity.Database);
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, exit)).Count.ShouldBe(1);
        (await LedgerTests.ReadChainAsync(identity.Database, employee.Value)).Columns.Count.ShouldBe(4);

        // A reviewer validates it (part 18c-1): the next recalculation sends it again and it stays valid (RN-180: only a new signal sends a validated
        // punch back to review, and the command adds nothing to a punch that already has the signal).
        using var admin = await DayContextTests.AdminAsync(identity, api);
        clock.Now = At(thursday, 9, 0);
        var (status, decision) = await ReviewPunchTests.ReviewAsync(admin, exit, "validate", new JsonObject(), Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        (await SignalsSentAsync(identity.Database)).Count.ShouldBe(3);
        await DeliverAsync(worker, identity.Database);
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, exit)).Count.ShouldBe(1);
        ((string?)(await PunchPipelineTests.RowAsync(identity.Database, "SELECT CurrentStatus FROM [time].PunchView WHERE PunchId = @id;", exit))["CurrentStatus"])
            .ShouldBe("Valid");
        var validated = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem();
        (validated.IsProvisional, validated.IsUnclassifiedBreakPending, validated.ProvisionalMinutes)
            .ShouldBe((true, false, 0), "RN-031: validating the exit does not restore the order, so the cause of sequence stays");
        JsonNode.Parse(validated.SegmentsJson)!["anomalies"]!.AsArray()
            .ShouldContain(anomaly => (string?)anomaly!["code"] == "OutOfSequence" && (string?)anomaly["punchId"] == exit.ToString());
        var fact = (await FactsAsync(worker, employee)).Single(row => row.WorkdayDate == wednesday.ToDateOnly());
        (fact.IsProvisional, fact.ProvisionalMinutes).ShouldBe((true, 0), "n_prov counts the day, with no provisional minute");
        chain = await LedgerTests.ReadChainAsync(identity.Database, employee.Value);
        chain.Columns.Count.ShouldBe(5, "the validation is the only new entry");
        ChainVerifier.Verify(Tenant.Value, employee.Value, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task RN_022_a_row_written_before_part_18e_sends_its_punch_out_of_sequence_with_the_next_recalculation_of_its_date_though_nothing_changes()
    {
        // The late exit of Wednesday as BLK-F1-017 left it: the row keeps OutOfSequence in its anomalies, but its command never went out (the outbox
        // message is deleted here, as before part 18e no recalculation sent one). The punch is still valid.
        var wednesday = new LocalDate(2027, 3, 10);
        var thursday = wednesday.PlusDays(1);
        var clock = new FieldEncryptionTests.MutableClock(At(wednesday, 9, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await PlacedWorkerAsync(identity, api, NineToSix);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);
        await PunchAsync(client, clock, "ClockIn");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        clock.Now = At(thursday, 2, 0);
        var exit = await PunchAsync(client, clock, "ClockOut");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        await using (var connection = await identity.Database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"EXEC sys.sp_set_session_context @key = N'TenantId', @value = '{Tenant.Value}';");
            (await AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM outbox.OutboxMessage WHERE Type = '{nameof(AddRiskSignalV1)}';")).ShouldBe(1);
        }

        await DeliverAsync(worker, identity.Database);
        var row = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem();
        JsonNode.Parse(row.SegmentsJson)!["anomalies"]!.AsArray()
            .ShouldContain(anomaly => (string?)anomaly!["code"] == "OutOfSequence" && (string?)anomaly["punchId"] == exit.ToString());
        const string Status = "SELECT CurrentStatus, StatusReasonCode FROM [time].PunchView WHERE PunchId = @id;";
        var valid = await PunchPipelineTests.RowAsync(identity.Database, Status, exit);
        ((string?)valid["CurrentStatus"]).ShouldBe("Valid");

        // The next recalculation of the date finds the same workday (no row is written, no new revision), and sends the punch all the same: TimeTracking
        // adds the signal and sends it "en revisión" (RN-022, D18).
        clock.Now = At(thursday, 9, 0);
        await RequeueAsync(worker, employee, wednesday, clock.Now);
        await RecalculateAsync(worker);
        (await RecordsAsync(worker, employee)).ShouldHaveSingleItem().Revision.ShouldBe(row.Revision, "nothing changed in the workday");
        (await SignalsSentAsync(identity.Database)).ShouldBe([new AddRiskSignalV1(exit, SignalCode.OutOfSequence, SignalSeverityCode.Medium)]);
        await DeliverAsync(worker, identity.Database);
        var review = await PunchPipelineTests.RowAsync(identity.Database, Status, exit);
        ((string?)review["CurrentStatus"], (string?)review["StatusReasonCode"]).ShouldBe(("UnderReview", "OutOfSequence"));
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, exit)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task TST_066_a_punch_under_review_with_a_High_signal_counts_provisionally_in_its_workday_and_its_daily_fact_and_never_lacks_or_loses_hours()
    {
        // Wednesday 10 March 2027, office 09–18: the entry at 09:00 and the exit at 18:00, both valid. At 18:05 Attendance adds PunchDuringAbsence High
        // to the entry (a punch during a sick leave, 06 §3.6.1), which sends it "en revisión" (RN-144, RN-180). The signal never sanctions (TST-066,
        // RN-030, PRV-022): the workday keeps its hours, marked provisional, with no missing punch, and the daily fact counts the day as worked.
        var wednesday = new LocalDate(2027, 3, 10);
        var clock = new FieldEncryptionTests.MutableClock(At(wednesday, 9, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await PlacedWorkerAsync(identity, api, NineToSix);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);

        var entry = await PunchAsync(client, clock, "ClockIn");
        clock.Now = At(wednesday, 18, 0);
        var exit = await PunchAsync(client, clock, "ClockOut");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        await DeliverAsync(worker, identity.Database);
        var valid = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem();
        valid.ShouldSatisfyAllConditions(
            () => (valid.IsOpen, valid.IsIncomplete, valid.IsProvisional).ShouldBe((false, false, false)),
            () => (valid.GrossMinutes, valid.EffectiveMinutes, valid.ProvisionalMinutes).ShouldBe((540, 480, 0), "09–18 less the meal of 14–15"));
        (await FactsAsync(worker, employee)).ShouldHaveSingleItem().IsProvisional.ShouldBeFalse();

        // The rows of both punches before the signal: neither the signal, nor the recalculations, nor the validation touch them (D18). The worker
        // connects as the owner of the database, which DENY UPDATE does not stop, so the test compares every column.
        const string Punch = "SELECT * FROM [time].Punch WHERE Id = @id;";
        var before = new[]
        {
            PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(identity.Database, Punch, entry)),
            PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(identity.Database, Punch, exit)),
        };

        clock.Now = At(wednesday, 18, 5);
        await RiskSignalAdditionTests.SendAsync(worker, Tenant, new AddRiskSignalV1(entry, SignalCode.PunchDuringAbsence, SignalSeverityCode.High));
        await DeliverAsync(worker, identity.Database);
        var view = await PunchPipelineTests.RowAsync(identity.Database, "SELECT CurrentStatus, StatusReasonCode, RiskScore, MaxSeverity FROM [time].PunchView WHERE PunchId = @id;", entry);
        ((string?)view["CurrentStatus"], (string?)view["StatusReasonCode"], (short?)view["RiskScore"], (string?)view["MaxSeverity"])
            .ShouldBe(("UnderReview", "ManualReview", (short?)60, "High"), "PunchDuringAbsence names no category of its own (RN-143)");

        // The change of status queued the date: the recalculation counts the punch in review (RN-030, P(W) of RN-020). The hours stay the same, all of
        // them provisional; nothing lacks, nothing is out of sequence, and the punches are the same two.
        await RecalculateAsync(worker);
        await DeliverAsync(worker, identity.Database);
        var provisional = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem();
        provisional.ShouldSatisfyAllConditions(
            () => (provisional.IsOpen, provisional.IsIncomplete, provisional.IsProvisional).ShouldBe((false, false, true), "RN-031: Provisional"),
            () => (provisional.GrossMinutes, provisional.EffectiveMinutes, provisional.ProvisionalMinutes)
                .ShouldBe((540, 480, 480), "the punch in review counts provisionally, with no discount (RN-030)"),
            () => (provisional.FirstClockInUtc, provisional.LastClockOutUtc).ShouldBe((At(wednesday, 9, 0).ToDateTimeUtc(), (DateTime?)At(wednesday, 18, 0).ToDateTimeUtc())));
        JsonNode.Parse(provisional.SegmentsJson)!["anomalies"]!.AsArray().ShouldBeEmpty();
        (await MissingAsync(worker, employee)).ShouldBeEmpty();
        (await SignalsSentAsync(identity.Database))
            .ShouldBe([new AddRiskSignalV1(entry, SignalCode.PunchDuringAbsence, SignalSeverityCode.High)], "the recalculation sends no OutOfSequence");
        (await PunchesAsync(identity.Database, employee)).ShouldBe(["ClockIn", "ClockOut"]);
        PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(identity.Database, Punch, entry)).ShouldBe(before[0], "the signal is a fact beside the punch (D18)");
        PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(identity.Database, Punch, exit)).ShouldBe(before[1]);
        // The change of status also rewrote the facts of its dates, d−1..d+1 (RN-030, BLK-F1-032 part 32b-3): the neighbours are dense days without a
        // workday, as the nightly sweep leaves them.
        var facts = await FactsAsync(worker, employee);
        facts.Select(static row => (row.WorkdayDate, row.WorkdayCount))
            .ShouldBe([(wednesday.PlusDays(-1).ToDateOnly(), 0), (wednesday.ToDateOnly(), 1), (wednesday.PlusDays(1).ToDateOnly(), 0)]);
        var fact = facts[1];
        fact.ShouldSatisfyAllConditions(
            () => (fact.WorkdayCount, fact.IsProvisional, fact.IsIncomplete, fact.MissingPunchOpenCount).ShouldBe((1, true, false, 0)),
            () => (fact.EffectiveMinutes, fact.ProvisionalMinutes).ShouldBe((480, 480), "the day is worked: a day with a punch in review is never an absence"));

        // A reviewer validates it (RN-030 (3)): the recalculation keeps the same hours, no longer provisional.
        using var admin = await DayContextTests.AdminAsync(identity, api);
        clock.Now = At(wednesday, 19, 0);
        var (status, decision) = await ReviewPunchTests.ReviewAsync(admin, entry, "validate", new JsonObject(), Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        await DeliverAsync(worker, identity.Database);
        var validated = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem();
        (validated.IsProvisional, validated.EffectiveMinutes, validated.ProvisionalMinutes).ShouldBe((false, 480, 0));
        var validatedFact = (await FactsAsync(worker, employee)).Single(row => row.WorkdayDate == wednesday.ToDateOnly());
        (validatedFact.IsProvisional, validatedFact.EffectiveMinutes, validatedFact.ProvisionalMinutes).ShouldBe((false, 480, 0));
        PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(identity.Database, Punch, entry)).ShouldBe(before[0], "the validation is a change beside the punch (RN-180)");
        PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(identity.Database, Punch, exit)).ShouldBe(before[1]);
    }

    [Fact]
    public async Task RN_004_a_night_without_a_shift_entered_after_midnight_moves_to_the_workday_before_once_the_worker_accepts_its_reassignment_and_its_day_keeps_none()
    {
        // Tuesday 9 March 2027, a worker without a schedule: the entry at 00:30 and the exit at 06:00. Without a shift the workday takes the local date of
        // its entry (RN-004), the Tuesday. The employer proposes to reassign the entry to the Monday (RN-160) and the worker accepts it (BLK-F1-019 part
        // 19e-3).
        var monday = new LocalDate(2027, 3, 8);
        var tuesday = monday.PlusDays(1);
        var clock = new FieldEncryptionTests.MutableClock(At(tuesday, 0, 30));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (hired, client) = await PunchPipelineTests.WorkerAsync(identity, api, hired: "2027-01-04");
        var employee = EmployeeId.From(hired);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);
        var entry = await PunchAsync(client, clock, "ClockIn");
        clock.Now = At(tuesday, 6, 0);
        await PunchAsync(client, clock, "ClockOut");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        (await RecordsAsync(worker, employee)).ShouldHaveSingleItem().WorkdayDate.ShouldBe(tuesday.ToDateOnly(), "the calculation alone puts it on its own day");

        // 07:00: HR proposes the reassignment; 07:05: the worker accepts it with the content they saw.
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, hired));
        clock.Now = At(tuesday, 7, 0);
        var proposed = await SendAsync(hr, "/api/v1/corrections", HttpStatusCode.Created, new JsonObject
        {
            ["employeeId"] = hired.ToString(),
            ["workdayDate"] = "2027-03-09",
            ["kind"] = "ReassignWorkdayDate",
            ["targetPunchId"] = entry.ToString(),
            ["proposed"] = new JsonObject { ["workdayDate"] = "2027-03-08" },
            ["reasonCode"] = "Other",
            ["reasonText"] = "La guardia nocturna pertenece a la jornada del lunes.",
        });
        clock.Now = At(tuesday, 7, 5);
        var accepted = await SendAsync(
            client, $"/api/v1/corrections/{(string?)proposed["correctionId"]}/accept", HttpStatusCode.OK, new JsonObject { ["contentSha256"] = (string?)proposed["contentSha256"] });
        ((string?)accepted["status"]).ShouldBe("Accepted");

        // The change reaches the queue for the days around both dates and the recalculation moves the workday: one workday of the Monday, none left on the
        // Tuesday.
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var night = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem("the workday moved, it was not copied");
        night.ShouldSatisfyAllConditions(
            () => night.WorkdayDate.ShouldBe(monday.ToDateOnly(), "the date the worker accepted"),
            () => (night.FirstClockInUtc, night.LastClockOutUtc).ShouldBe((At(tuesday, 0, 30).ToDateTimeUtc(), (DateTime?)At(tuesday, 6, 0).ToDateTimeUtc())),
            () => night.GrossMinutes.ShouldBe(5 * 60 + 30, "the same punches: 5 h 30 min gross"),
            () => (night.IsOpen, night.IsIncomplete).ShouldBe((false, false)));
        (await QueueAsync(worker)).ShouldBeEmpty();
        (await PunchesAsync(identity.Database, employee)).ShouldBe(["ClockIn", "ClockOut"], "a reassignment never adds or moves a punch");
    }

    [Fact]
    public async Task RN_024_a_reassignment_two_days_from_its_punch_leaves_the_workday_on_its_own_day_whichever_day_is_recalculated()
    {
        // Monday 8 March 2027, a worker without a schedule: the entry at 09:00 and the exit at 18:00. HR proposes a reassignment of the entry with the
        // Tuesday as the workday and the Wednesday as the new date (a day apart, so the proposal passes), two days from the punch; the worker accepts it.
        var monday = new LocalDate(2027, 3, 8);
        var clock = new FieldEncryptionTests.MutableClock(At(monday, 9, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (hired, client) = await PunchPipelineTests.WorkerAsync(identity, api, hired: "2027-01-04");
        var employee = EmployeeId.From(hired);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);
        var entry = await PunchAsync(client, clock, "ClockIn");
        clock.Now = At(monday, 18, 0);
        await PunchAsync(client, clock, "ClockOut");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);

        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, hired));
        clock.Now = At(monday, 19, 0);
        var proposed = await SendAsync(hr, "/api/v1/corrections", HttpStatusCode.Created, new JsonObject
        {
            ["employeeId"] = hired.ToString(),
            ["workdayDate"] = "2027-03-09",
            ["kind"] = "ReassignWorkdayDate",
            ["targetPunchId"] = entry.ToString(),
            ["proposed"] = new JsonObject { ["workdayDate"] = "2027-03-10" },
            ["reasonCode"] = "Other",
            ["reasonText"] = "La jornada pertenece al miércoles.",
        });
        clock.Now = At(monday, 19, 5);
        await SendAsync(
            client, $"/api/v1/corrections/{(string?)proposed["correctionId"]}/accept", HttpStatusCode.OK, new JsonObject { ["contentSha256"] = (string?)proposed["contentSha256"] });
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);

        // Each day around the punches is recalculated with what the real reader reads for it: the workday stays on the Monday (RN-004), once.
        for (var date = monday.PlusDays(-2); date <= monday.PlusDays(4); date = date.PlusDays(1))
        {
            using var tenantScope = TenantScope.Begin(Tenant);
            await using var scope = worker.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecalculateWorkdayCommand(employee, date, "CorrectionApplied"), Token);
            result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        }

        var workday = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem("the hours of the Monday are neither lost nor counted twice");
        workday.ShouldSatisfyAllConditions(
            () => workday.WorkdayDate.ShouldBe(monday.ToDateOnly(), "the Wednesday is two days from the punch: RN-004 decides"),
            () => (workday.FirstClockInUtc, workday.LastClockOutUtc).ShouldBe((At(monday, 9, 0).ToDateTimeUtc(), (DateTime?)At(monday, 18, 0).ToDateTimeUtc())),
            () => workday.GrossMinutes.ShouldBe(9 * 60));
    }

    [Fact]
    public async Task RN_024_an_exit_that_arrives_after_a_reassignment_and_takes_the_workday_back_to_its_own_day_leaves_none_on_the_date_it_had()
    {
        // The order of arrival of the review of BLK-F1-019 part 19e-3. Monday 8 March 2027, a worker without a schedule: the entry at 20:00. HR reassigns
        // it to the Sunday and the worker accepts it, so the open workday is the Sunday's. The exit arrives at 03:00 of Tuesday, two days from the Sunday:
        // the workday goes back to the Monday (RN-004), and the Sunday, which the exit does not name, must be recalculated too.
        var sunday = new LocalDate(2027, 3, 7);
        var monday = sunday.PlusDays(1);
        var tuesday = monday.PlusDays(1);
        var clock = new FieldEncryptionTests.MutableClock(At(monday, 20, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (hired, client) = await PunchPipelineTests.WorkerAsync(identity, api, hired: "2027-01-04");
        var employee = EmployeeId.From(hired);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);
        var entry = await PunchAsync(client, clock, "ClockIn");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);

        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, hired));
        clock.Now = At(monday, 21, 0);
        var proposed = await SendAsync(hr, "/api/v1/corrections", HttpStatusCode.Created, new JsonObject
        {
            ["employeeId"] = hired.ToString(),
            ["workdayDate"] = "2027-03-08",
            ["kind"] = "ReassignWorkdayDate",
            ["targetPunchId"] = entry.ToString(),
            ["proposed"] = new JsonObject { ["workdayDate"] = "2027-03-07" },
            ["reasonCode"] = "Other",
            ["reasonText"] = "La guardia pertenece a la jornada del domingo.",
        });
        clock.Now = At(monday, 21, 5);
        await SendAsync(
            client, $"/api/v1/corrections/{(string?)proposed["correctionId"]}/accept", HttpStatusCode.OK, new JsonObject { ["contentSha256"] = (string?)proposed["contentSha256"] });
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var reassigned = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem();
        (reassigned.WorkdayDate, reassigned.IsOpen).ShouldBe((sunday.ToDateOnly(), true), "the open workday took the date the worker accepted");

        // 03:00 of Tuesday: the exit arrives online. Only what its change queues is recalculated.
        clock.Now = At(tuesday, 3, 0);
        await PunchAsync(client, clock, "ClockOut");
        await DeliverAsync(worker, identity.Database);
        (await QueueAsync(worker)).Select(static row => row.Date).ShouldContain(sunday.ToDateOnly(), "the Sunday is two days from the exit");
        await RecalculateAsync(worker);

        var workday = (await RecordsAsync(worker, employee)).ShouldHaveSingleItem("the workday moved back, it was not copied");
        workday.ShouldSatisfyAllConditions(
            () => workday.WorkdayDate.ShouldBe(monday.ToDateOnly(), "the exit is two days from the Sunday: RN-004 decides"),
            () => (workday.FirstClockInUtc, workday.LastClockOutUtc).ShouldBe((At(monday, 20, 0).ToDateTimeUtc(), (DateTime?)At(tuesday, 3, 0).ToDateTimeUtc())),
            () => workday.GrossMinutes.ShouldBe(7 * 60),
            () => (workday.IsOpen, workday.IsIncomplete).ShouldBe((false, false)));
        (await QueueAsync(worker)).ShouldBeEmpty();

        // 13:00 of Tuesday, past the deadline the Sunday's open workday had (16 h after its entry): no workday is left open, so no exit is missing.
        clock.Now = At(tuesday, 13, 0);
        await DetectAsync(worker);
        (await QueueAsync(worker)).ShouldBeEmpty();
        (await MissingAsync(worker, employee)).ShouldBeEmpty();
    }

    private static Instant At(LocalDate date, int hour, int minute) => date.At(new LocalTime(hour, minute)).InZoneStrictly(MexicoCity).ToInstant();

    /// <summary>
    /// A worker of tenant A in Mexico City who punches from the browser, hired on <paramref name="hired"/>, with the template given on every weekday
    /// assigned to them from <paramref name="validFrom"/> (1 March 2027 unless given) through the API, as an administrator does it.
    /// </summary>
    private static async Task<(EmployeeId Employee, HttpClient Client)> PlacedWorkerAsync(
        IdentityServer identity, ApiServer api, string day, bool acceptWarnings = false, string hired = "2027-01-04", string validFrom = "2027-03-01")
    {
        using var admin = await DayContextTests.AdminAsync(identity, api);
        var (employee, client) = await PunchPipelineTests.WorkerAsync(identity, api, hired: hired);
        var template = await DayContextTests.TemplateAsync(admin, "T" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), day, acceptWarnings);
        await DayContextTests.PostIdAsync(
            admin,
            "/api/v1/schedule-assignments",
            new JsonObject { ["targetType"] = "Employee", ["targetId"] = employee, ["workScheduleId"] = template, ["validFrom"] = validFrom });
        return (EmployeeId.From(employee), client);
    }

    /// <summary>
    /// The worker over the database of the API (its owner, so the dispatcher can claim the outbox) with the real modules that the recalculation reads, the
    /// clock of the test as both clocks (<see cref="IClock"/> and the <see cref="TimeProvider"/> the outbox claims its messages with) and the jobs of the
    /// recalculation recorded, not enqueued; Reporting, which writes the daily fact of each recalculated date (part 17f-2); and the consumer of
    /// <c>AddRiskSignalV1</c> of TimeTracking, which adds the signals the recalculation sends (BLK-F1-018 part 18e); and the approvals port of Requests,
    /// which opens the step of a request of the worker and tells TimeTracking what its approver decided (BLK-F1-019 part 19h). The schemas <c>att</c>
    /// and <c>rep</c> are migrated first: the API does not have them. <paramref name="escalation"/> turns on the escalation of the missing punches and adds
    /// Notifications, which delivers their notices.
    /// </summary>
    internal static async Task<ServiceProvider> WorkerAsync(TestDatabase database, FieldEncryptionTests.MutableClock clock, RecordingJobs jobs, bool escalation = false)
    {
        await new Jornada.DbMigrator.DatabaseMigrator(
                [new Jornada.DbMigrator.AttendanceSchemaMigration(), new Jornada.DbMigrator.ReportingSchemaMigration()], TestDatabase.Classification)
            .MigrateAsync(database.ConnectionString, Token);
        return TestDatabase.BuildServices(database.ConnectionString, services =>
        {
            services.AddJornadaTime();
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new ClockTime(clock)));
            services.AddLogging();
            services.AddMetrics();
            services.AddPlatformModule();
            services.AddOrganizationModule();
            services.AddComplianceModule();
            services.AddSchedulingModule();
            services.AddTimeTrackingModule();
            services.AddAttendanceModule();
            services.AddReportingModule();
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
            services.AddOutboxDispatcher();
            services.AddTimeTrackingWorker();
            services.AddUnusedHangfire();
            services.AddSingleton<ICorrectionDeadlineJobs>(new RecordingCorrectionDeadlineJobs());
            services.AddSingleton<IWorkdayRecalculationJobs>(jobs);
            services.AddAttendanceWorker();
            services.AddReportingWorker();
            services.AddRequestsModule();
            services.AddRequestsWorker();
            if (escalation)
            {
                // The switch of the platform of the escalation of the missing punches (BLK-F1-017 part 17d-3b), as an operator sets it on the worker; and
                // Notifications, which delivers the notice of each escalated missing punch (BLK-F1-021 part 21g-1).
                services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?> { ["Attendance:MissingPunchEscalation:Enabled"] = "true" })
                    .Build());
                services.AddNotificationsModule();
                services.AddNotificationsWorker();
            }
        });
    }

    internal static async Task<Guid> PunchAsync(HttpClient client, FieldEncryptionTests.MutableClock clock, string type)
    {
        var (status, body) = await PunchPipelineTests.PostAsync(client, PunchPipelineTests.Envelope(Guid.CreateVersion7(), type, PunchPipelineTests.WallClock(clock.Now)));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        ((string?)body["punch"]!["status"]).ShouldBe("Valid");
        return Guid.Parse((string)body["punch"]!["punchId"]!);
    }

    /// <summary>
    /// Delivers the messages of the outbox to their consumers, as the worker does, and checks every change of the inputs of a workday, every recalculation
    /// and every signal sent to TimeTracking was delivered. The events nobody consumes yet (<c>ScheduleAssignmentChangedV1</c>, <c>PunchSignalAddedV1</c>,
    /// <c>PunchStatusChangedV1</c>) stay in the outbox as types the worker does not know: the open question Q12 of BLK-F1-006.
    /// </summary>
    internal static async Task DeliverAsync(ServiceProvider worker, TestDatabase database)
    {
        var dispatcher = worker.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }

        var changes = await EventsAsync(database, nameof(WorkdayInputsChangedV1));
        changes.ShouldNotBeEmpty();
        changes.Where(static message => message.ProcessedAtUtc is null).Select(static message => message.LastError).ShouldBeEmpty("every change was delivered");
        (await EventsAsync(database, nameof(WorkdayRecalculatedV1))).Where(static message => message.ProcessedAtUtc is null)
            .Select(static message => message.LastError).ShouldBeEmpty("every recalculation reached the daily fact");
        (await EventsAsync(database, nameof(AddRiskSignalV1))).Where(static message => message.ProcessedAtUtc is null)
            .Select(static message => message.LastError).ShouldBeEmpty("every signal reached TimeTracking");
    }

    /// <summary>Sends a command of the API with a new <c>Idempotency-Key</c> and returns its answer, once it has the status expected.</summary>
    private static async Task<JsonObject> SendAsync(HttpClient client, string path, HttpStatusCode expected, JsonObject body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        response.StatusCode.ShouldBe(expected, text);
        return JsonNode.Parse(text)!.AsObject();
    }

    /// <summary>The commands <c>AddRiskSignalV1</c> the recalculations sent, in order.</summary>
    private static async Task<List<AddRiskSignalV1>> SignalsSentAsync(TestDatabase database) =>
        [.. (await EventsAsync(database, nameof(AddRiskSignalV1))).Select(static message => PunchPipelineTests.Read<AddRiskSignalV1>(message))];

    internal static async Task RecalculateAsync(ServiceProvider worker)
    {
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = worker.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RecalculateWorkdaysJob>().RunAsync(Tenant, Token);
    }

    private static async Task DetectAsync(ServiceProvider worker)
    {
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = worker.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MissingPunchDetectionJob>().RunAsync(Tenant, Token);
    }

    /// <summary>Queues a recalculation of the date, as a change of its inputs would.</summary>
    private static async Task RequeueAsync(ServiceProvider worker, EmployeeId employee, LocalDate date, Instant now)
    {
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = worker.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        context.RecalcQueue.Add(new RecalcQueueEntry { EmployeeId = employee, WorkdayDate = date.ToDateOnly(), Reason = "TestRecalculation", EnqueuedAtUtc = now.ToDateTimeUtc() });
        await context.SaveChangesAsync(Token);
    }

    private static async Task<List<WorkdayRecord>> RecordsAsync(ServiceProvider worker, EmployeeId employee)
    {
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().WorkdayRecords.AsNoTracking()
            .Where(row => row.EmployeeId == employee).OrderBy(static row => row.WorkdayDate).ThenBy(static row => row.Ordinal).ToListAsync(Token);
    }

    private static async Task<List<DailyEmployeeFact>> FactsAsync(ServiceProvider worker, EmployeeId employee)
    {
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().DailyEmployeeFacts.AsNoTracking()
            .Where(row => row.EmployeeId == employee).OrderBy(static row => row.WorkdayDate).ToListAsync(Token);
    }

    private static async Task<List<MissingPunchRecord>> MissingAsync(ServiceProvider worker, EmployeeId employee)
    {
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().MissingPunches.AsNoTracking()
            .Where(row => row.EmployeeId == employee).ToListAsync(Token);
    }

    private static async Task<List<(EmployeeId Employee, DateOnly Date, string Reason)>> QueueAsync(ServiceProvider worker)
    {
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = worker.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().RecalcQueue.AsNoTracking()
            .OrderBy(static entry => entry.WorkdayDate).ToListAsync(Token);
        return [.. rows.Select(static entry => (entry.EmployeeId, entry.WorkdayDate, entry.Reason))];
    }

    /// <summary>The types of the punches of the worker, in the order they were recorded.</summary>
    private static async Task<List<string>> PunchesAsync(TestDatabase database, EmployeeId employee)
    {
        await using var connection = await database.OpenAsync(Tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT PunchType FROM [time].Punch WHERE EmployeeId = @employee ORDER BY LedgerSeq;";
        command.Parameters.AddWithValue("@employee", employee.Value);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var types = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            types.Add(reader.GetString(0));
        }

        return types;
    }

    private static async Task<List<OutboxMessageRow>> EventsAsync(TestDatabase database, string type) =>
        [.. (await PunchPipelineTests.EventsAsync(database)).Where(message => message.Type == type)];

    /// <summary>The clock of the test as a <see cref="TimeProvider"/>; its timers are the ones of the system.</summary>
    private sealed class ClockTime(IClock clock) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => clock.GetCurrentInstant().ToDateTimeOffset();
    }

    /// <summary>The jobs of the recalculation the consumer and the detection ask for: the test runs them itself.</summary>
    internal sealed class RecordingJobs : IWorkdayRecalculationJobs
    {
        public List<TenantId> Enqueued { get; } = [];

        public List<(TenantId Tenant, Instant At)> Scheduled { get; } = [];

        public void Enqueue(TenantId tenant) => Enqueued.Add(tenant);

        public void Schedule(TenantId tenant, Instant at) => Scheduled.Add((tenant, at));
    }
}
