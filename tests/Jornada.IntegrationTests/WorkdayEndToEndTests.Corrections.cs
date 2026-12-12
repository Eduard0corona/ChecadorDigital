using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.ServiceDefaults;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The corrections with the real modules, from the missing punch to the workday recalculated (BLK-F1-019 part 19j): the proposal, the answer of the
/// worker, the step of the approver and the resolution of HR go through the API; the worker delivers their events to Requests, TimeTracking, Attendance
/// and Reporting, and the jobs run when the test says. INV-05 is checked at each step that leaves a correction pending: the date is queued again and
/// recalculated, and its workday is not written (same revision, same row version), because a correction <c>PendingEmployee</c> or
/// <c>PendingApproval</c> changes no calculation (11 INV-05, RN-165).
/// </summary>
public sealed partial class WorkdayEndToEndTests
{
    private const string Corrections = "/api/v1/corrections";

    // The API behind the gateway, as in production: the address of the worker that accepts comes in X-Forwarded-For (CorrectionAcceptanceTests).
    private static readonly ClientAddressPolicy Gateway = new(RequestFrontEnd.AppService, [IPNetwork.Parse("10.40.0.0/24")]);

    private const string Justification = "El reloj checador del centro registró la salida a las 18:00 y el trabajador no presentó otra constancia.";

    private const string Evidence = "Bitácora del vigilante del día, hoja 3, firmada por el supervisor.";

    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    [Fact]
    [Trait("TST", "TST-026")]
    [Trait("TST", "TST-067")]
    public async Task RF_COR_003_CA2_CP_26_a_rejection_that_says_19_30_reaches_HR_as_a_counterproposal_and_the_workday_stays_incomplete_until_HR_resolves_18_00_in_dispute()
    {
        // CP-26 on a weekday of the last days (HR resolves with a recent authentication, against the real time): the entry at 09:00 and no exit.
        var (started, served, clock, employee, client, day) = await IncompleteAsync(database => WeekdayAsync(database, daysAgo: 2));
        await using var identity = started;
        await using var api = served;
        await using var worker = await WorkerAsync(identity.Database, clock, new RecordingJobs());
        await DetectedAsync(worker, identity.Database, clock, employee, day);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee.Value));

        // 22:30: HR proposes the exit at 18:00 (RF-COR-002). INV-05: pending, it changes nothing.
        clock.Now = At(day, 22, 30);
        var proposal = await ProposeExitAsync(hr, employee, day, At(day, 18, 0));
        await DeliverAsync(worker, identity.Database);
        await UnchangedAsync(worker, employee, day, clock.Now, "a proposal that waits for the worker changes no calculation");

        // 22:35 (RF-COR-003 CA2): the worker rejects it with "salí a las 19:30" and that time as the counterproposal. The proposal is Rejected and the
        // counterproposal waits for HR, its approver: the worker has no direct manager (RN-200).
        clock.Now = At(day, 22, 35);
        var rejection = await SendAsync(client, $"{Corrections}/{proposal.Id}/reject", HttpStatusCode.OK, new JsonObject
        {
            ["comment"] = "Salí a las 19:30.",
            ["counterProposal"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = Rfc3339.Format(At(day, 19, 30)) },
        });
        ((string?)rejection["status"]).ShouldBe("Rejected");
        var counter = Guid.Parse((string)rejection["counterProposalId"]!);
        await DeliverAsync(worker, identity.Database);
        (await StatusesAsync(identity.Database, proposal.Id, counter)).ShouldBe(["Rejected", "PendingApproval"]);
        (await ApprovalInboxTests.ItemsAsync(hr)).ShouldBe([counter], "HR receives the counterproposal");
        var step = await ApprovalInboxTests.StepAsync(identity.Database, counter);
        step["AssigneeKind"].ShouldBe("HrOfScope");

        // The value in force does not change: one punch, the exit still missing, the workday as it was (INV-05).
        await UnchangedAsync(worker, employee, day, clock.Now, "a rejected proposal and a counterproposal that waits for its approver change no calculation");
        (await PunchesAsync(identity.Database, employee)).ShouldBe(["ClockIn"]);
        (await MissingAsync(worker, employee)).ShouldHaveSingleItem().Status.ShouldBe(AttendanceVocabulary.Open);

        // 23:00: HR rejects the counterproposal from the inbox (the punch is freed again, RN-187).
        clock.Now = At(day, 23, 0);
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(
            hr, (Guid)step["Id"]!, "reject", new JsonObject { ["comment"] = "La caseta registra la salida a las 18:00." }, Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        await DeliverAsync(worker, identity.Database);
        (await StatusesAsync(identity.Database, proposal.Id, counter)).ShouldBe(["Rejected", "Rejected"]);
        await UnchangedAsync(worker, employee, day, clock.Now, "a counterproposal rejected changes no calculation");

        // RF-COR-005 CA1, RN-164: HR resolves its proposal for the employer, with its justification and evidence. The value in force is 18:00, in dispute.
        clock.Now = Now();
        var resolved = await SendAsync(hr, $"{Corrections}/{proposal.Id}/resolve", HttpStatusCode.OK, new JsonObject { ["justification"] = Justification, ["evidenceText"] = Evidence });
        ((string?)resolved["status"]).ShouldBe("EmployerResolved");
        var exit = Guid.Parse((string)resolved["createdPunchId"]!);
        await DisputedWorkdayAsync(worker, identity.Database, employee, day, exit);
    }

    [Fact]
    [Trait("TST", "TST-026")]
    [Trait("TST", "TST-067")]
    public async Task CP_26_a_proposal_the_worker_does_not_answer_is_NoResponse_after_the_fifth_day_never_accepted_and_HR_resolves_it_in_dispute()
    {
        // The variant of CP-26: a weekday at least a week ago, so its fifth day is over.
        var (started, served, clock, employee, client, day) = await IncompleteAsync(database => WeekdayAsync(database, daysAgo: 7));
        await using var identity = started;
        await using var api = served;
        await using var worker = await WorkerAsync(identity.Database, clock, new RecordingJobs());
        await DetectedAsync(worker, identity.Database, clock, employee, day);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee.Value));
        clock.Now = At(day, 22, 30);
        var proposal = await ProposeExitAsync(hr, employee, day, At(day, 18, 0));
        await DeliverAsync(worker, identity.Database);

        // RN-163: the worker has until the end of the fifth day. At 23:59 of it the deadline does nothing; at 00:00 of the sixth, NoResponse (D14).
        clock.Now = At(day.PlusDays(5), 23, 59);
        await ExpireAsync(worker, proposal.Id);
        (await StatusesAsync(identity.Database, proposal.Id)).ShouldBe(["PendingEmployee"]);
        clock.Now = At(day.PlusDays(6), 0, 0);
        await ExpireAsync(worker, proposal.Id);
        (await StatusesAsync(identity.Database, proposal.Id)).ShouldBe(["NoResponse"], "there is no tacit acceptance (D14)");
        await DeliverAsync(worker, identity.Database);
        await UnchangedAsync(worker, employee, day, clock.Now, "a proposal without answer changes no calculation");
        (await PunchesAsync(identity.Database, employee)).ShouldBe(["ClockIn"]);
        (await MissingAsync(worker, employee)).ShouldHaveSingleItem().Status.ShouldBe(AttendanceVocabulary.Open);

        // Nor can the worker accept it late: it is no longer pending.
        var (late, problem) = await CorrectionAcceptanceTests.AcceptAsync(client, proposal.Id, proposal.Content, Guid.NewGuid());
        late.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        (await StatusesAsync(identity.Database, proposal.Id)).ShouldBe(["NoResponse"]);

        // RN-164: HR resolves it for the employer, and the workday counts the exit in dispute.
        clock.Now = Now();
        var resolved = await SendAsync(hr, $"{Corrections}/{proposal.Id}/resolve", HttpStatusCode.OK, new JsonObject { ["justification"] = Justification, ["evidenceText"] = Evidence });
        Pick(resolved, "fromStatus", "status").ShouldBe(["NoResponse", "EmployerResolved"]);
        await DisputedWorkdayAsync(worker, identity.Database, employee, day, Guid.Parse((string)resolved["createdPunchId"]!));
    }

    [Fact]
    [Trait("TST", "TST-067")]
    public async Task RF_COR_003_CA1_the_exit_HR_proposes_and_the_worker_accepts_is_the_value_in_force_and_closes_the_workday_corrected_with_its_evidence()
    {
        var (started, served, clock, employee, client, day) = await IncompleteAsync(static _ => Task.FromResult(new LocalDate(2027, 3, 10)));
        await using var identity = started;
        await using var api = served;
        await using var worker = await WorkerAsync(identity.Database, clock, new RecordingJobs());
        await DetectedAsync(worker, identity.Database, clock, employee, day);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee.Value));
        clock.Now = At(day, 22, 30);
        var proposal = await ProposeExitAsync(hr, employee, day, At(day, 18, 0));
        await DeliverAsync(worker, identity.Database);
        await UnchangedAsync(worker, employee, day, clock.Now, "a proposal that waits for the worker changes no calculation");

        // RF-COR-003 CA1: accepted with its evidence (the worker, the time, the hash of the content accepted, the address and the device; RN-161,
        // TST-067).
        clock.Now = At(day, 22, 40);
        var (accepted, answer) = await CorrectionAcceptanceTests.AcceptAsync(client, proposal.Id, proposal.Content, Guid.NewGuid());
        accepted.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var exit = Guid.Parse((string)answer["createdPunchId"]!);
        var acceptance = (await ApprovalApplicationTests.StepsAsync(identity.Database, proposal.Id))[^1];
        Pick(acceptance, "EventType", "ToStatus", "ActorRole", "ActorKind", "RecordedAtUtc").ShouldBe(["Accepted", "Accepted", "AffectedEmployee", "User", clock.Now.ToDateTimeUtc()]);
        acceptance["ActorUserId"].ShouldNotBeNull();
        ((byte[])acceptance["ContentSha256"]!).ShouldBe(Base64Url.DecodeFromChars(proposal.Content));

        // ADR-004: the address enters the event as its commitment, under the salt the audit entry keeps with it; the web carries no device id (19d).
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "CorrectionAccepted").ShouldHaveSingleItem();
        var (address, salt) = await CorrectionAcceptanceTests.NetworkAsync(identity.Database, audited.Id);
        address.ShouldBe(IPAddress.Parse("189.203.4.12").GetAddressBytes());
        ((byte[])acceptance["IpCommitment"]!).ShouldBe(HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes("189.203.4.12")), "HMAC-SHA256(salt, canonical IP), ADR-004");
        acceptance["DeviceId"].ShouldBeNull();

        // The workday closes with the exit agreed: corrected, not in dispute, and the missing exit resolved by the correction (RN-025).
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var workday = await WorkdayOfAsync(worker, employee, day);
        workday.ShouldSatisfyAllConditions(
            () => (workday.FirstClockInUtc, workday.LastClockOutUtc).ShouldBe((At(day, 9, 0).ToDateTimeUtc(), (DateTime?)At(day, 18, 0).ToDateTimeUtc())),
            () => (workday.GrossMinutes, workday.NonComputableBreakMinutes, workday.EffectiveMinutes, workday.DisputedMinutes).ShouldBe((540, 60, 480, 0)),
            () => (workday.IsIncomplete, workday.IsCorrected, workday.IsDisputed).ShouldBe((false, true, false)));
        var missing = (await MissingAsync(worker, employee)).ShouldHaveSingleItem();
        (missing.MissingType, missing.Status).ShouldBe(("ClockOut", AttendanceVocabulary.ResolvedByCorrection));
        Pick(await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", exit), "EffectiveOccurredAtUtc", "IsCorrected", "IsDisputed")
            .ShouldBe([At(day, 18, 0).ToDateTimeUtc(), true, false]);
    }

    [Fact]
    [Trait("TST", "TST-027")]
    public async Task RF_COR_004_CA2_CP_27_the_exit_the_worker_asks_for_at_18_05_and_the_manager_approves_at_18_00_goes_back_to_the_worker_who_accepts_18_00()
    {
        var (started, served, clock, employee, client, day) = await IncompleteAsync(static _ => Task.FromResult(new LocalDate(2027, 3, 10)));
        await using var identity = started;
        await using var api = served;
        var (bossUser, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee.Value);
        using var managerClient = manager;
        await using var worker = await WorkerAsync(identity.Database, clock, new RecordingJobs());
        await DetectedAsync(worker, identity.Database, clock, employee, day);

        // The next morning the worker asks for the exit they forgot, at 18:05: it waits for their direct manager (RN-200). INV-05.
        clock.Now = At(day.PlusDays(1), 8, 0);
        var request = await RequestExitAsync(client, employee, day, At(day, 18, 5));
        await DeliverAsync(worker, identity.Database);
        (await StatusesAsync(identity.Database, request)).ShouldBe(["PendingApproval"]);
        var step = await ApprovalInboxTests.StepAsync(identity.Database, request);
        step["AssigneeKind"].ShouldBe("DirectManager");
        await UnchangedAsync(worker, employee, day, clock.Now, "a request that waits for its approver changes no calculation");

        // RF-COR-004 CA2: the manager approves 18:00 instead. The request is withdrawn and the counterproposal of the manager waits for the worker.
        clock.Now = At(day.PlusDays(1), 9, 0);
        var changes = ApprovalDecisionTests.Proposed(new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = Rfc3339.Format(At(day, 18, 0)) });
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(manager, (Guid)step["Id"]!, "approve", new JsonObject { ["changes"] = changes }, Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        await DeliverAsync(worker, identity.Database);
        var counterRow = await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE ParentCorrectionId = @id;", request);
        var counter = (Guid)counterRow["Id"]!;
        Pick(counterRow, "Kind", "ProposedPunchType", "ProposedOccurredAtUtc", "Origin", "ProposedByUserId", "Status")
            .ShouldBe(["AddPunch", "ClockOut", At(day, 18, 0).ToDateTimeUtc(), "Manager", bossUser, "PendingEmployee"]);
        (await StatusesAsync(identity.Database, request)).ShouldBe(["Withdrawn"]);
        await UnchangedAsync(worker, employee, day, clock.Now, "a counterproposal that waits for the worker changes no calculation");
        (await PunchesAsync(identity.Database, employee)).ShouldBe(["ClockIn"]);

        // The worker accepts the content they read: the value in force is 18:00, agreed, and the workday closes with it.
        clock.Now = At(day.PlusDays(1), 9, 30);
        var (read, detail) = await PunchReadTests.GetAsync(client, $"{Corrections}/{counter}");
        read.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        var (accepted, answer) = await CorrectionAcceptanceTests.AcceptAsync(client, counter, (string?)detail["contentSha256"], Guid.NewGuid());
        accepted.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        (await StatusesAsync(identity.Database, request, counter)).ShouldBe(["Withdrawn", "Accepted"]);
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var workday = await WorkdayOfAsync(worker, employee, day);
        workday.ShouldSatisfyAllConditions(
            () => workday.LastClockOutUtc.ShouldBe(At(day, 18, 0).ToDateTimeUtc(), "the time of the manager, accepted by the worker"),
            () => (workday.EffectiveMinutes, workday.DisputedMinutes).ShouldBe((480, 0)),
            () => (workday.IsIncomplete, workday.IsCorrected, workday.IsDisputed).ShouldBe((false, true, false)));
        (await MissingAsync(worker, employee)).ShouldHaveSingleItem().Status.ShouldBe(AttendanceVocabulary.ResolvedByCorrection);
        (await PunchesAsync(identity.Database, employee)).ShouldBe(["ClockIn", "ClockOut"]);
    }

    [Fact]
    [Trait("TST", "TST-027")]
    public async Task RF_COR_004_CA1_the_exit_the_worker_asks_for_at_18_05_approved_as_it_is_is_the_value_in_force_accepted_with_the_worker_as_its_origin()
    {
        var (started, served, clock, employee, client, day) = await IncompleteAsync(static _ => Task.FromResult(new LocalDate(2027, 3, 10)));
        await using var identity = started;
        await using var api = served;
        var (bossUser, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee.Value);
        using var managerClient = manager;
        await using var worker = await WorkerAsync(identity.Database, clock, new RecordingJobs());
        await DetectedAsync(worker, identity.Database, clock, employee, day);
        clock.Now = At(day.PlusDays(1), 8, 0);
        var request = await RequestExitAsync(client, employee, day, At(day, 18, 5));
        await DeliverAsync(worker, identity.Database);
        var step = await ApprovalInboxTests.StepAsync(identity.Database, request);

        // RF-COR-004 CA1: approved as it is, it is agreed (the request of the worker and the approval): Accepted, its origin the worker.
        clock.Now = At(day.PlusDays(1), 9, 0);
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(
            manager, (Guid)step["Id"]!, "approve", new JsonObject { ["comment"] = "De acuerdo." }, Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        await DeliverAsync(worker, identity.Database);
        Pick(await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", request), "Origin", "Status")
            .ShouldBe(["Employee", "Accepted"]);
        Pick((await ApprovalApplicationTests.StepsAsync(identity.Database, request))[^1], "EventType", "ToStatus", "ActorUserId").ShouldBe(["ApprovedAsIs", "Accepted", bossUser]);

        // The workday closes at 18:05, the value in force: 9 h 05 min from the entry.
        await RecalculateAsync(worker);
        var workday = await WorkdayOfAsync(worker, employee, day);
        workday.ShouldSatisfyAllConditions(
            () => workday.LastClockOutUtc.ShouldBe(At(day, 18, 5).ToDateTimeUtc()),
            () => (workday.GrossMinutes, workday.DisputedMinutes).ShouldBe((545, 0)),
            () => (workday.IsIncomplete, workday.IsCorrected, workday.IsDisputed).ShouldBe((false, true, false)));
        (await MissingAsync(worker, employee)).ShouldHaveSingleItem().Status.ShouldBe(AttendanceVocabulary.ResolvedByCorrection);
    }

    [Fact]
    [Trait("TST", "TST-068")]
    public async Task RN_160_RN_162_an_exit_before_the_entry_and_a_reassignment_two_days_away_are_refused_a_second_proposal_withdraws_the_first_and_the_original_punch_never_changes()
    {
        var (started, served, clock, employee, client, day) = await IncompleteAsync(static _ => Task.FromResult(new LocalDate(2027, 3, 10)));
        await using var identity = started;
        await using var api = served;
        await using var worker = await WorkerAsync(identity.Database, clock, new RecordingJobs());
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var entry = (Guid)(await PunchPipelineTests.RowAsync(identity.Database, "SELECT Id FROM [time].Punch WHERE EmployeeId = @id;", employee.Value))["Id"]!;
        var original = await OriginalAsync(identity.Database, employee, entry);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee.Value));
        clock.Now = At(day, 20, 0);

        // RN-160: an exit at 08:30, before the entry at 09:00, is refused for its sequence, and nothing is kept.
        var (early, problemOfEarly) = await CorrectionAnswerTests.SendAsync(hr, Corrections, ExitBody(employee, day, At(day, 8, 30), "ForgotToPunch"), Guid.NewGuid());
        early.ShouldBe(HttpStatusCode.UnprocessableEntity, problemOfEarly.ToJsonString());
        ((string?)problemOfEarly["code"]).ShouldBe("CorrectionInvalidSequence");

        // RN-160: the date of a workday is reassigned to the day before or after, never two days away.
        var (far, problemOfFar) = await CorrectionAnswerTests.SendAsync(hr, Corrections, Target(employee, day, "ReassignWorkdayDate", entry, new JsonObject { ["workdayDate"] = Date(day.PlusDays(2)) }), Guid.NewGuid());
        far.ShouldBe(HttpStatusCode.BadRequest, problemOfFar.ToJsonString());
        ((string?)problemOfFar["errors"]!["proposed.workdayDate"]![0]).ShouldBe("Solo puede reasignarse al día anterior o al siguiente de la jornada.");
        (await StatusesOfAsync(identity.Database, employee)).ShouldBeEmpty("a refused proposal leaves nothing");

        // RN-160: a second proposal on the same punch withdraws the first, which waits for the worker; the worker accepts the second.
        var first = await CorrectionAcceptanceTests.ProposedAsync(hr, Target(employee, day, "ChangeTime", entry, new JsonObject { ["occurredAt"] = Rfc3339.Format(At(day, 8, 45)) }));
        clock.Now = At(day, 20, 5);
        var second = await CorrectionAcceptanceTests.ProposedAsync(hr, Target(employee, day, "ChangeTime", entry, new JsonObject { ["occurredAt"] = Rfc3339.Format(At(day, 8, 50)) }));
        (await StatusesAsync(identity.Database, first.Id, second.Id)).ShouldBe(["Withdrawn", "PendingEmployee"]);
        clock.Now = At(day, 20, 10);
        (await CorrectionAcceptanceTests.AcceptAsync(client, second.Id, second.Content, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);

        // Then the exit HR proposes and the worker accepts: a new punch of the channel Correction.
        clock.Now = At(day, 20, 15);
        var exitProposal = await ProposeExitAsync(hr, employee, day, At(day, 18, 0));
        clock.Now = At(day, 20, 20);
        var (accepted, answer) = await CorrectionAcceptanceTests.AcceptAsync(client, exitProposal.Id, exitProposal.Content, Guid.NewGuid());
        accepted.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());

        // RN-162, P-1: after every correction the punch recorded and its entry in the chain are the ones of 09:00, byte for byte; jornada-verify passes.
        var (punchAfter, hashAfter, canonicalAfter) = await OriginalAsync(identity.Database, employee, entry);
        punchAfter.ShouldBe(original.Punch);
        (hashAfter, canonicalAfter).ShouldBe((original.EntryHash, original.Canonical));
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee.Value);
        ChainVerifier.Verify(Tenant.Value, employee.Value, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        Pick(await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", entry), "OriginalOccurredAtUtc", "EffectiveOccurredAtUtc", "IsCorrected")
            .ShouldBe([At(day, 9, 0).ToDateTimeUtc(), At(day, 8, 50).ToDateTimeUtc(), true]);

        // The workday is the one of the values in force: from 08:50 to 18:00.
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var workday = await WorkdayOfAsync(worker, employee, day);
        (workday.FirstClockInUtc, workday.LastClockOutUtc, workday.IsCorrected).ShouldBe((At(day, 8, 50).ToDateTimeUtc(), (DateTime?)At(day, 18, 0).ToDateTimeUtc(), true));
    }

    // Now, to the second: auth_time is a number of seconds, and the columns keep milliseconds.
    private static Instant Now() => Instant.FromUnixTimeSeconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeSeconds());

    private static string Date(LocalDate day) => day.ToString("uuuu-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// A weekday at least <paramref name="daysAgo"/> days before today in Mexico City that is not a statutory holiday of the catalog, so the template of
    /// 09–18 applies to it as on any other workday.
    /// </summary>
    private static async Task<LocalDate> WeekdayAsync(TestDatabase database, int daysAgo)
    {
        var day = SystemClock.Instance.GetCurrentInstant().InZone(MexicoCity).Date.PlusDays(-daysAgo);
        while (day.DayOfWeek is IsoDayOfWeek.Saturday or IsoDayOfWeek.Sunday || await HolidayAsync(database, day))
        {
            day = day.PlusDays(-1);
        }

        return day;
    }

    private static async Task<bool> HolidayAsync(TestDatabase database, LocalDate day)
    {
        await using var connection = await database.OpenAsync(Tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM plat.StatutoryHoliday WHERE HolidayDate = @day;";
        command.Parameters.AddWithValue("@day", day.ToDateTimeUnspecified());
        return (int)(await command.ExecuteScalarAsync(Token))! > 0;
    }

    /// <summary>
    /// The day the test chooses (from the database of the test) and a worker placed on 09–18 with the meal of 14–15 that does not count, hired two years
    /// before it and with the template from 30 days before it, who clocks in at 09:00 of it through the API.
    /// </summary>
    private async Task<(IdentityServer Identity, ApiServer Api, FieldEncryptionTests.MutableClock Clock, EmployeeId Employee, HttpClient Client, LocalDate Day)> IncompleteAsync(
        Func<TestDatabase, Task<LocalDate>> dayOf)
    {
        var clock = new FieldEncryptionTests.MutableClock(Now());
        var identity = await IdentityServer.StartAsync(sql);
        var api = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.Replace(ServiceDescriptor.Singleton(Gateway));
        });
        var day = await dayOf(identity.Database);
        clock.Now = At(day, 9, 0);
        // A direct manager named from 2026 (ApprovalDecisionTests.ManagerAsync) starts within that employment (D38).
        var (employee, client) = await PlacedWorkerAsync(identity, api, NineToSix, hired: Date(day.PlusYears(-2)), validFrom: Date(day.PlusDays(-30)));
        await PunchAsync(client, clock, "ClockIn");
        return (identity, api, clock, employee, client, day);
    }

    /// <summary>The entry recalculated and, at 22:00, the exit missing (RF-MAR-010 CA1): the workday incomplete, with no hours, and its missing exit open.</summary>
    private static async Task DetectedAsync(ServiceProvider worker, TestDatabase database, FieldEncryptionTests.MutableClock clock, EmployeeId employee, LocalDate day)
    {
        await DeliverAsync(worker, database);
        await RecalculateAsync(worker);
        clock.Now = At(day, 22, 0);
        await DetectAsync(worker);
        await RecalculateAsync(worker);
        var incomplete = await WorkdayOfAsync(worker, employee, day);
        (incomplete.IsIncomplete, incomplete.EffectiveMinutes, incomplete.IsCorrected).ShouldBe((true, 0, false));
        var missing = (await MissingAsync(worker, employee)).ShouldHaveSingleItem();
        (missing.MissingType, missing.Status).ShouldBe(("ClockOut", AttendanceVocabulary.Open));
        await DeliverAsync(worker, database);
    }

    /// <summary>
    /// The workday of CP-26 once HR resolved the exit at 18:00 for the employer (RN-164, RF-COR-005 CA1): the exit is a punch of the correction in
    /// dispute, the workday counts 8 h effective in dispute, its missing exit is resolved by the correction (RN-025) and the daily fact shows the dispute.
    /// </summary>
    private static async Task DisputedWorkdayAsync(ServiceProvider worker, TestDatabase database, EmployeeId employee, LocalDate day, Guid exit)
    {
        Pick(await PunchPipelineTests.RowAsync(database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", exit), "EffectiveOccurredAtUtc", "EffectivePunchType", "IsCorrected", "IsDisputed")
            .ShouldBe([At(day, 18, 0).ToDateTimeUtc(), "ClockOut", true, true]);
        (await PunchesAsync(database, employee)).ShouldBe(["ClockIn", "ClockOut"]);
        await DeliverAsync(worker, database);
        await RecalculateAsync(worker);
        var workday = await WorkdayOfAsync(worker, employee, day);
        workday.ShouldSatisfyAllConditions(
            () => (workday.FirstClockInUtc, workday.LastClockOutUtc).ShouldBe((At(day, 9, 0).ToDateTimeUtc(), (DateTime?)At(day, 18, 0).ToDateTimeUtc())),
            () => (workday.GrossMinutes, workday.NonComputableBreakMinutes, workday.EffectiveMinutes).ShouldBe((540, 60, 480)),
            () => workday.DisputedMinutes.ShouldBe(480, "the segment closed by the exit in dispute"),
            () => (workday.IsIncomplete, workday.IsCorrected, workday.IsDisputed).ShouldBe((false, true, true)));
        var missing = (await MissingAsync(worker, employee)).ShouldHaveSingleItem();
        (missing.MissingType, missing.Status).ShouldBe(("ClockOut", AttendanceVocabulary.ResolvedByCorrection));
        await DeliverAsync(worker, database);
        var fact = (await FactsAsync(worker, employee)).Single(row => row.WorkdayDate == day.ToDateOnly());
        fact.ShouldSatisfyAllConditions(
            () => (fact.EffectiveMinutes, fact.DisputedMinutes).ShouldBe((480, 480)),
            () => (fact.IsIncomplete, fact.IsCorrected, fact.IsDisputed, fact.MissingPunchOpenCount).ShouldBe((false, true, true, 0)),
            () => (fact.PunchCount, fact.PunchByCorrectionCount, fact.PunchInvalidatedCount)
                .ShouldBe(((int?)2, (int?)1, (int?)0), "the entry and the exit the correction added (BLK-F1-032 part 32b-3)"));
    }

    /// <summary>
    /// INV-05: the date queued again and recalculated leaves its workday as it was (not even written: same revision and row version), and the queue empty.
    /// </summary>
    private static async Task UnchangedAsync(ServiceProvider worker, EmployeeId employee, LocalDate day, Instant now, string because)
    {
        var before = await WorkdayOfAsync(worker, employee, day);
        await RequeueAsync(worker, employee, day, now);
        await RecalculateAsync(worker);
        var after = await WorkdayOfAsync(worker, employee, day);
        (after.Revision, Convert.ToHexString(after.RowVersion)).ShouldBe((before.Revision, Convert.ToHexString(before.RowVersion)), because);
        (await QueueAsync(worker)).ShouldBeEmpty();
    }

    private static async Task<WorkdayRecord> WorkdayOfAsync(ServiceProvider worker, EmployeeId employee, LocalDate day) =>
        (await RecordsAsync(worker, employee)).Where(row => row.WorkdayDate == day.ToDateOnly()).ShouldHaveSingleItem();

    private static Task<(Guid Id, string Content)> ProposeExitAsync(HttpClient hr, EmployeeId employee, LocalDate day, Instant at) =>
        CorrectionAcceptanceTests.ProposedAsync(hr, ExitBody(employee, day, at, "ForgotToPunch"));

    private static async Task<Guid> RequestExitAsync(HttpClient client, EmployeeId employee, LocalDate day, Instant at) =>
        (await CorrectionAcceptanceTests.ProposedAsync(client, ExitBody(employee, day, at, "ForgotToPunch"))).Id;

    private static JsonObject ExitBody(EmployeeId employee, LocalDate day, Instant at, string reason) => new()
    {
        ["employeeId"] = employee.Value.ToString(),
        ["workdayDate"] = Date(day),
        ["kind"] = "AddPunch",
        ["proposed"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = Rfc3339.Format(at) },
        ["reasonCode"] = reason,
        ["reasonText"] = "Olvidó registrar su salida.",
    };

    private static JsonObject Target(EmployeeId employee, LocalDate day, string kind, Guid punch, JsonObject proposed) => new()
    {
        ["employeeId"] = employee.Value.ToString(),
        ["workdayDate"] = Date(day),
        ["kind"] = kind,
        ["targetPunchId"] = punch.ToString(),
        ["proposed"] = proposed,
        ["reasonCode"] = "Other",
        ["reasonText"] = "El registro no coincide con la bitácora del centro.",
    };

    // The deadline of a proposal, as Hangfire runs it: in the scope of the tenant (TenantJobFilter).
    private static async Task ExpireAsync(ServiceProvider worker, Guid correction)
    {
        using var tenantScope = TenantScope.Begin(Tenant);
        await using var scope = worker.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CorrectionDeadlineJob>().RunAsync(Tenant, correction, daysBefore: null, Token);
    }

    private static async Task<List<string>> StatusesAsync(TestDatabase database, params Guid[] corrections)
    {
        var statuses = new List<string>();
        foreach (var correction in corrections)
        {
            statuses.Add((string)(await PunchPipelineTests.RowAsync(database, "SELECT Status FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"]!);
        }

        return statuses;
    }

    private static async Task<List<string>> StatusesOfAsync(TestDatabase database, EmployeeId employee)
    {
        await using var connection = await database.OpenAsync(Tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Status FROM [time].PunchCorrection WHERE EmployeeId = @employee;";
        command.Parameters.AddWithValue("@employee", employee.Value);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var statuses = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            statuses.Add(reader.GetString(0));
        }

        return statuses;
    }

    /// <summary>The punch recorded, every column (the binary ones by their bytes), and its entry in the chain: its hash and its canonical bytes.</summary>
    private static async Task<(Dictionary<string, object?> Punch, string EntryHash, string Canonical)> OriginalAsync(TestDatabase database, EmployeeId employee, Guid punch)
    {
        var row = PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch));
        var chain = await LedgerTests.ReadChainAsync(database, employee.Value);
        var index = chain.Columns.ToList().FindIndex(column => column.Source == punch);
        index.ShouldBeGreaterThanOrEqualTo(0, "the punch is in the chain");
        return (row, Convert.ToHexString(chain.Entries[index].EntryHash.Span), Convert.ToHexString(chain.Entries[index].CanonicalBytes.Span));
    }

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    // The fields of a JSON object as plain values: a text, null, or the JSON of anything else.
    private static object?[] Pick(JsonObject node, params string[] fields) =>
    [
        .. fields.Select(field => node[field] switch
        {
            null => (object?)null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            var other => other.ToJsonString(),
        }),
    ];
}
