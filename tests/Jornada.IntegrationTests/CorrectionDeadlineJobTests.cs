using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>CorrectionDeadlineJob</c> (05 §9.2, RN-163, D14; BLK-F1-019 part 19f) over SQL Server: a proposal of HR schedules, through its
/// <c>CorrectionProposedV1</c>, the reminders 3 and 1 days before its last day and its deadline; a reminder publishes <c>CorrectionReminderDueV1</c> and
/// changes nothing; at the deadline the system leaves it <c>NoResponse</c>, chained, never <c>Accepted</c> (TST-067); a step that comes early waits for its
/// instant; and a step of a proposal that no longer waits for the worker changes nothing.
/// </summary>
public sealed class CorrectionDeadlineJobTests(SqlServerFixture sql)
{
    // Proposed on 2027-01-15 at 20:00 in Mexico City: the last day is the 20th, so the time ends at 2027-01-21T06:00Z; the reminders are on the 17th and the
    // 19th at 00:00.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Instant Due = Instant.FromUtc(2027, 1, 21, 5, 59, 59) + Duration.FromMilliseconds(999);
    private static readonly Instant Expires = Instant.FromUtc(2027, 1, 21, 6, 0);
    private static readonly Instant ThreeDaysBefore = Instant.FromUtc(2027, 1, 17, 6, 0);
    private static readonly Instant OneDayBefore = Instant.FromUtc(2027, 1, 19, 6, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_163_a_proposal_reminds_the_worker_and_at_its_deadline_the_system_leaves_it_NoResponse_never_Accepted()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        var jobs = new RecordingCorrectionDeadlineJobs();
        await using var worker = RiskSignalAdditionTests.Worker(identity.Database, clock, services => services.AddSingleton<ICorrectionDeadlineJobs>(jobs));
        clock.Now = Evening;
        var (correction, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var original = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch));

        // Its event schedules the reminders of the policy (3 and 1 days) and the deadline, the millisecond after the last instant to answer.
        await DeliverAsync(worker, identity.Database);
        jobs.Scheduled.ShouldBe([
            (TestDatabase.TenantA, correction, (int?)3, ThreeDaysBefore),
            (TestDatabase.TenantA, correction, (int?)1, OneDayBefore),
            (TestDatabase.TenantA, correction, (int?)null, Expires),
        ]);

        // The reminder of 3 days: a notice for Notifications, nothing else (no row, no entry in the chain).
        var events = (await EventsAsync(identity.Database)).Count;
        clock.Now = ThreeDaysBefore;
        await RunAsync(worker, correction, daysBefore: 3);
        var reminded = (await EventsAsync(identity.Database)).Skip(events).ToList();
        reminded.Select(static message => message.Type).ShouldBe([nameof(CorrectionReminderDueV1)]);
        Read<CorrectionReminderDueV1>(reminded[0]).ShouldBe(new CorrectionReminderDueV1(correction, EmployeeId.From(employee), new LocalDate(2027, 1, 15), 3, Due));
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"].ShouldBe("PendingEmployee");

        // The reminder of 1 day run on the 17th (its deadline moved, or an early run): it waits for its instant.
        await RunAsync(worker, correction, daysBefore: 1);
        jobs.Scheduled[^1].ShouldBe((TestDatabase.TenantA, correction, (int?)1, OneDayBefore));
        (await EventsAsync(identity.Database)).Count.ShouldBe(events + 1);

        // The deadline run at the last instant to answer: the worker still has it (RN-163), so it waits for the next millisecond.
        clock.Now = Due;
        await RunAsync(worker, correction, daysBefore: null);
        jobs.Scheduled[^1].ShouldBe((TestDatabase.TenantA, correction, (int?)null, Expires));
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"].ShouldBe("PendingEmployee");

        // At the deadline: NoResponse by the system (RN-187 "Vence el plazo"), with the content of the proposal and no person, device, address nor note.
        clock.Now = Expires;
        events = (await EventsAsync(identity.Database)).Count;
        await RunAsync(worker, correction, daysBefore: null);
        var recordedAt = Expires.ToDateTimeUtc();
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction);
        (row["Status"], row["StatusChangedAtUtc"], row["AppliedAtUtc"]).ShouldBe(("NoResponse", recordedAt, null));
        var expired = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id AND EventType = 'NoResponse';", correction);
        new[] { expired["FromStatus"], expired["ToStatus"], expired["ActorRole"], expired["ActorKind"], expired["RecordedAtUtc"], expired["LedgerSeq"] }
            .ShouldBe(["PendingEmployee", "NoResponse", "System", "System", recordedAt, 3L]);
        new[] { expired["ActorUserId"], expired["OnBehalfOfUserId"], expired["DeviceId"], expired["IpCommitment"], expired["ReauthAtUtc"], expired["NoteId"] }
            .ShouldAllBe(static value => value == null);
        ((byte[])expired["ContentSha256"]!).ShouldBe(System.Buffers.Text.Base64Url.DecodeFromChars(content));

        // Nothing changes the punch nor its value in force (RN-165), and the punch is free for another correction (RN-164: HR may propose again).
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch)).ShouldBe(original);
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        (view["OpenCorrectionId"], view["IsCorrected"], view["EffectiveOccurredAtUtc"]).ShouldBe((null, false, Nine.ToDateTimeUtc()));

        // The chain: the punch, the proposal and the end of its time, by the system; jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded"]);
        var body = BodyOf(chain.Entries[^1]);
        JsonNode.DeepEquals(body, new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["event"] = "NoResponse",
            ["actorRole"] = "System",
            ["actor"] = null,
            ["contentSha256"] = content,
            ["deviceId"] = null,
            ["ipCommitment"] = null,
            ["reauthAt"] = null,
            ["noteCommitment"] = null,
        }).ShouldBeTrue(body.ToJsonString());
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        // RN-187 "Notif. a RH": CorrectionRespondedV1 with NoResponse, and no recalculation (nothing in force changed).
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionRespondedV1)]);
        Read<CorrectionRespondedV1>(published[0])
            .ShouldBe(new CorrectionRespondedV1(correction, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.NoResponse));
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == ExpireCorrectionHandler.ExpiredAction).ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId, audited.ActorKind, audited.ActorUserId).ShouldBe(("PunchCorrection", correction.ToString("D"), "System", (Guid?)null));

        // D14: silence is never an acceptance. The step again, and the reminder of 1 day, change nothing; the worker can no longer accept, and HR may withdraw it.
        await RunAsync(worker, correction, daysBefore: null);
        clock.Now = Expires + Duration.FromMinutes(1);
        await RunAsync(worker, correction, daysBefore: 1);
        (await EventsAsync(identity.Database)).Count.ShouldBe(events + 1);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Columns.Count.ShouldBe(3);
        (await CorrectionAcceptanceTests.AcceptAsync(client, correction, content, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Conflict);
        (await CorrectionAnswerTests.StatusAsync(hr, correction, "withdraw")).ShouldBe(HttpStatusCode.OK);
        var withdrawn = await LedgerTests.ReadChainAsync(identity.Database, employee);
        withdrawn.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "CorrectionResponded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, withdrawn.Entries, withdrawn.Head).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task RN_163_a_proposal_that_no_longer_waits_for_the_worker_gets_no_step_and_a_step_of_one_answered_meanwhile_changes_nothing()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        var jobs = new RecordingCorrectionDeadlineJobs();
        await using var worker = RiskSignalAdditionTests.Worker(identity.Database, clock, services => services.AddSingleton<ICorrectionDeadlineJobs>(jobs));

        // Withdrawn before its event arrives: no step.
        clock.Now = Evening;
        var (withdrawn, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        (await CorrectionAnswerTests.StatusAsync(hr, withdrawn, "withdraw")).ShouldBe(HttpStatusCode.OK);
        await DeliverAsync(worker, identity.Database);
        jobs.Scheduled.ShouldBeEmpty();

        // Another proposal gets its steps, and the worker accepts it before any of them.
        var (accepted, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:50:00.000Z"));
        await DeliverAsync(worker, identity.Database);
        jobs.Scheduled.Select(static step => (step.CorrectionId, step.DaysBefore)).ShouldBe([(accepted, (int?)3), (accepted, (int?)1), (accepted, (int?)null)]);
        clock.Now = Evening + Duration.FromMinutes(5);
        (await CorrectionAcceptanceTests.AcceptAsync(client, accepted, content, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        var events = (await EventsAsync(identity.Database)).Count;
        var entries = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Columns.Count;

        // Its steps find it accepted: no reminder, no NoResponse, nothing scheduled again, nothing chained.
        clock.Now = ThreeDaysBefore;
        await RunAsync(worker, accepted, daysBefore: 3);
        clock.Now = Expires;
        await RunAsync(worker, accepted, daysBefore: null);
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", accepted))["Status"].ShouldBe("Accepted");
        (await EventsAsync(identity.Database)).Count.ShouldBe(events);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Columns.Count.ShouldBe(entries);
        jobs.Scheduled.Count.ShouldBe(3);

        // A step of a correction that does not exist in the tenant changes nothing either.
        await RunAsync(worker, Guid.CreateVersion7(), daysBefore: null);
        (await EventsAsync(identity.Database)).Count.ShouldBe(events);

        // Nor does a step that runs in the scope of another tenant, even for a proposal of this one whose time ran out: RLS hides it, so the step is done
        // with nothing to do (no NoResponse, nothing chained nor published, nothing scheduled again) and the proposal still waits for its own step.
        clock.Now = Evening + Duration.FromMinutes(10);
        var (expired, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:55:00.000Z"));
        events = (await EventsAsync(identity.Database)).Count;
        entries = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Columns.Count;
        clock.Now = Expires + Duration.FromDays(1);
        await RunAsync(worker, expired, daysBefore: null, TestDatabase.TenantB);
        await RunAsync(worker, expired, daysBefore: 1, TestDatabase.TenantB);
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", expired))["Status"].ShouldBe("PendingEmployee");
        (await EventsAsync(identity.Database)).Count.ShouldBe(events);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Columns.Count.ShouldBe(entries);
        jobs.Scheduled.Count.ShouldBe(3);
    }

    // One step, as Hangfire runs it: in the scope of its tenant argument (TenantJobFilter), tenant A unless another one is given.
    private static async Task RunAsync(ServiceProvider worker, Guid correction, int? daysBefore, TenantId? tenant = null)
    {
        var argument = tenant ?? TestDatabase.TenantA;
        using var tenantScope = TenantScope.Begin(argument);
        await using var scope = worker.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CorrectionDeadlineJob>().RunAsync(argument, correction, daysBefore, Token);
    }

    // Delivers the outbox to its consumers, as the worker does, and checks every proposal was delivered without an error (the events this worker has no
    // consumer for wait for theirs).
    private static async Task DeliverAsync(ServiceProvider worker, TestDatabase database)
    {
        var dispatcher = worker.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }

        (await EventsAsync(database)).Where(static message => message.Type == nameof(CorrectionProposedV1))
            .Select(static message => (message.ProcessedAtUtc is not null, message.LastError)).ShouldAllBe(static delivery => delivery.Item1 && delivery.LastError == null);
    }
}
