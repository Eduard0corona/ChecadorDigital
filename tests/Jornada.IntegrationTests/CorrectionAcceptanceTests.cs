using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.ServiceDefaults;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using NodaTime.Text;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>POST /corrections/{id}/accept</c> (BLK-F1-019 part 19e-1; 07 API-Corrections, RN-161, RN-162, RN-180): the worker accepts a proposal of the employer
/// with the <c>contentSha256</c> they saw. The acceptance keeps its evidence (who, the trusted time, the content, the commitment to the address and, when the
/// policy asks for it, the recent authentication) in a new event chained as <c>CorrectionResponded</c>, and applies the correction: the original punch never
/// changes, its value in force (<c>time.PunchView</c>) does, and the days it reads are recalculated.
/// </summary>
public sealed class CorrectionAcceptanceTests(SqlServerFixture sql)
{
    private const string Corrections = "/api/v1/corrections";
    private const string Workday = "2027-01-15";

    // 09:00 in Mexico City, when the worker clocks in, and 20:00 of that day, when the corrections are proposed and answered.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);

    // The gateway in front of the API (SEC-020): the address of the worker is the one it forwards.
    private static readonly ClientAddressPolicy Gateway = new(RequestFrontEnd.AppService, [IPNetwork.Parse("10.40.0.0/24")]);

    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_161_the_worker_accepts_a_change_of_time_with_its_evidence_and_the_value_in_force_follows_it_while_the_punch_stays()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.Replace(ServiceDescriptor.Singleton(Gateway));
        });
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, content) = await ProposedAsync(hr, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var original = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch));
        var view = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch));
        var events = (await EventsAsync(identity.Database)).Count;

        // RN-187: PendingEmployee → Accepted with the content the worker saw; the same key answers the same acceptance (07 §1.4).
        clock.Now = Evening + Duration.FromMinutes(5);
        var key = Guid.NewGuid();
        var (status, answer) = await AcceptAsync(client, correction, content, key);
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var eventId = Guid.Parse((string)answer["eventId"]!);
        Same(answer, new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["eventId"] = eventId.ToString(),
            ["fromStatus"] = "PendingEmployee",
            ["status"] = "Accepted",
            ["recordedAt"] = "2027-01-16T02:05:00.000Z",
            ["appliedAt"] = "2027-01-16T02:05:00.000Z",
            ["createdPunchId"] = null,
        });
        var (replayed, again) = await AcceptAsync(client, correction, content, key);
        replayed.ShouldBe(HttpStatusCode.OK);
        Same(again, answer);

        // The row is applied; its event, by the worker, with the content they accepted and the commitment to their address, no device and no reauthentication
        // (the policy does not ask for it by default).
        var recordedAt = (Evening + Duration.FromMinutes(5)).ToDateTimeUtc();
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction);
        Pick(row, "Status", "StatusChangedAtUtc", "AppliedAtUtc", "CreatedPunchId").ShouldBe(["Accepted", recordedAt, recordedAt, null]);
        var accepted = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", eventId);
        var worker = (Guid)accepted["ActorUserId"]!;
        Pick(accepted, "CorrectionId", "EmployeeId", "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorKind", "RecordedAtUtc", "LedgerSeq")
            .ShouldBe([correction, employee, "Accepted", "PendingEmployee", "Accepted", "AffectedEmployee", "User", recordedAt, 3L]);
        Pick(accepted, "DeviceId", "ReauthAtUtc", "NoteId", "EvidenceAttachmentId", "OnBehalfOfUserId").ShouldBe([null, null, null, null, null]);
        ((byte[])accepted["ContentSha256"]!).ShouldBe(Base64Url.DecodeFromChars(content));

        // RN-161: the address in the entry of the audit log (deleted after a year), under the same salt, so its commitment is the one of the event.
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "CorrectionAccepted").ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId, audited.ActorUserId).ShouldBe(("PunchCorrection", correction.ToString("D"), (Guid?)worker));
        var (address, salt) = await NetworkAsync(identity.Database, audited.Id);
        address.ShouldBe(IPAddress.Parse("189.203.4.12").GetAddressBytes());
        var commitment = HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes("189.203.4.12"));
        ((byte[])accepted["IpCommitment"]!).ShouldBe(commitment, "HMAC-SHA256(salt, canonical IP), ADR-004");
        audited.IpCommitment.ShouldBe(commitment);
        var change = JsonNode.Parse(audited.ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)change["field"], (string?)change["before"], (string?)change["after"]).ShouldBe(("Status", (string?)"PendingEmployee", (string?)"Accepted"));

        // The chain: the punch, the proposal and the acceptance with its evidence; jornada-verify passes and the address is not in it.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        Same(BodyOf(chain.Entries[2]), new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["event"] = "Accepted",
            ["actorRole"] = "AffectedEmployee",
            ["actor"] = worker.ToString(),
            ["contentSha256"] = content,
            ["deviceId"] = null,
            ["ipCommitment"] = Base64Url.EncodeToString(commitment),
            ["reauthAt"] = null,
            ["noteCommitment"] = null,
        });
        Encoding.UTF8.GetString(chain.Entries[2].CanonicalBytes.Span).ShouldNotContain("189.203", Case.Sensitive);

        // RN-162: the punch is the one recorded (P-1); its value in force is the proposed time, corrected, and free for another correction.
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch)).ShouldBe(original);
        var after = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch));
        view["EffectiveOccurredAtUtc"] = new DateTime(2027, 1, 15, 14, 45, 0, DateTimeKind.Utc);
        view["IsCorrected"] = true;
        view["OpenCorrectionId"] = null;
        after.Where(static column => column.Key is not ("UpdatedAtUtc" or "RowVersion")).ShouldBe(view.Where(static column => column.Key is not ("UpdatedAtUtc" or "RowVersion")));

        // The events: the answer for Notifications and Attendance, and the days of the old and new time, with the one before and after (05 §11.2).
        var published = await EventsAsync(identity.Database);
        published.Count.ShouldBe(events + 2);
        published.Where(static message => message.Type == nameof(CorrectionRespondedV1)).Select(Read<CorrectionRespondedV1>)
            .ShouldHaveSingleItem().ShouldBe(new CorrectionRespondedV1(correction, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.Accepted));
        published.Skip(events).Where(static message => message.Type == nameof(WorkdayInputsChangedV1)).Select(Read<WorkdayInputsChangedV1>).ShouldHaveSingleItem()
            .ShouldBe(new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 14), new LocalDate(2027, 1, 16), WorkdayInputsChange.CorrectionApplied));

        // Once accepted there is nothing more for the worker to answer (RN-187).
        var (twice, problem) = await AcceptAsync(client, correction, content, Guid.NewGuid());
        twice.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("InvalidStateTransition");

        // A second correction of the same punch, accepted later, takes its place in the value in force (RN-162: in the order they were applied).
        clock.Now = Evening + Duration.FromMinutes(10);
        var (second, secondContent) = await ProposedAsync(hr, ChangeTime(employee, punch, "2027-01-15T14:50:00.000Z"));
        clock.Now = Evening + Duration.FromMinutes(11);
        (await AcceptAsync(client, second, secondContent, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "EffectiveOccurredAtUtc", "OriginalOccurredAtUtc", "IsCorrected", "IsDisputed")
            .ShouldBe([new DateTime(2027, 1, 15, 14, 50, 0, DateTimeKind.Utc), new DateTime(2027, 1, 15, 15, 0, 0, DateTimeKind.Utc), true, false]);
        var longer = await LedgerTests.ReadChainAsync(identity.Database, employee);
        longer.Entries.Count.ShouldBe(5);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, longer.Entries, longer.Head).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task RN_180_an_accepted_invalidation_leaves_the_punch_invalidated_with_its_change_of_status_chained_after_the_response()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, content) = await ProposedAsync(hr, Invalidate(employee, punch));
        var original = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch));
        var events = (await EventsAsync(identity.Database)).Count;

        clock.Now = Evening + Duration.FromMinutes(5);
        var (status, answer) = await AcceptAsync(client, correction, content, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var recordedAt = (Evening + Duration.FromMinutes(5)).ToDateTimeUtc();

        // RN-180: Valid → Invalidated by the worker who accepted it, with a reference to the correction, after the response in the chain of the worker.
        var change = await RowAsync(identity.Database, "SELECT * FROM [time].PunchStatusChange WHERE PunchId = @id;", punch);
        var worker = (Guid)(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", Guid.Parse((string)answer["eventId"]!)))["ActorUserId"]!;
        Pick(change, "FromStatus", "ToStatus", "Reason", "ReferenceId", "NoteId", "RecordedAtUtc", "ActorUserId", "ActorKind", "LedgerSeq")
            .ShouldBe(["Valid", "Invalidated", "InvalidatedByCorrection", correction, null, recordedAt, worker, "User", 4L]);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "PunchStatusChanged"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        Same(BodyOf(chain.Entries[3]), new JsonObject
        {
            ["punchId"] = punch.ToString(),
            ["from"] = "Valid",
            ["to"] = "Invalidated",
            ["reason"] = "InvalidatedByCorrection",
            ["referenceId"] = correction.ToString(),
            ["noteCommitment"] = null,
        });

        // The punch is the one recorded; it no longer counts (RN-030): invalidated and corrected, at its time, and free (RN-160 refuses another correction).
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch)).ShouldBe(original);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch),
                "CurrentStatus", "StatusReasonCode", "IsCorrected", "IsDisputed", "EffectiveOccurredAtUtc", "OpenCorrectionId")
            .ShouldBe(["Invalidated", null, true, false, Nine.ToDateTimeUtc(), null]);
        var (refused, problem) = await SendAsync(hr, Corrections, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"), Guid.NewGuid());
        refused.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("InvalidStateTransition");

        // What every change of status publishes, for the days around the punch; the answer, too.
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionRespondedV1), nameof(PunchStatusChangedV1), nameof(WorkdayInputsChangedV1)]);
        Read<PunchStatusChangedV1>(published[1]).ShouldBe(
            new PunchStatusChangedV1(punch, EmployeeId.From(employee), PunchStatusCode.Valid, PunchStatusCode.Invalidated, PunchStatusChangeReasonCode.InvalidatedByCorrection));
        Read<WorkdayInputsChangedV1>(published[2]).ShouldBe(
            new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 14), new LocalDate(2027, 1, 16), WorkdayInputsChange.PunchStatusChanged));
    }

    [Fact]
    public async Task An_acceptance_is_refused_with_another_content_a_hash_out_of_shape_out_of_time_and_to_anyone_but_its_worker()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, otherClient) = await WorkerAsync(identity, api);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, content) = await ProposedAsync(hr, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));

        // The hash, by its field: required, and 32 bytes in base64url without padding in its one form (a stray bit in the last character is another text).
        var last = content[^1];
        var stray = Base64UrlAlphabet[Base64UrlAlphabet.IndexOf(last, StringComparison.Ordinal) ^ 1];
        foreach (var text in new[] { null, " ", "abc", content + "=", content[..^1] + stray, Convert.ToBase64String(new byte[33])[..44] })
        {
            var (status, problem) = await AcceptAsync(client, correction, text, Guid.NewGuid());
            status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            problem["errors"]!["contentSha256"].ShouldNotBeNull(problem.ToJsonString());
        }

        // RN-161: another version than the one in force; the key is required; only its worker answers it, and HR has no Correction.RespondOwn.
        var (mismatch, problemOfMismatch) = await AcceptAsync(client, correction, Base64Url.EncodeToString(SHA256.HashData("otra versión"u8)), Guid.NewGuid());
        mismatch.ShouldBe(HttpStatusCode.Conflict, problemOfMismatch.ToJsonString());
        ((string?)problemOfMismatch["code"]).ShouldBe("CorrectionContentMismatch");
        (await AcceptAsync(client, correction, content, null)).Status.ShouldBe((HttpStatusCode)428);
        (await AcceptAsync(otherClient, correction, content, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await AcceptAsync(client, Guid.CreateVersion7(), content, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await AcceptAsync(hr, correction, content, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Forbidden);

        // RN-163: past the end of the fifth day the time to answer is over, even before the job marks it.
        clock.Now = Instant.FromUtc(2027, 1, 21, 6, 0);
        var (late, problemOfLate) = await AcceptAsync(client, correction, content, Guid.NewGuid());
        late.ShouldBe(HttpStatusCode.Conflict, problemOfLate.ToJsonString());
        ((string?)problemOfLate["code"]).ShouldBe("InvalidStateTransition");

        // Nothing was kept: the proposal still waits with its one event, the punch has its original value, and the chain has the punch and the proposal.
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status", "AppliedAtUtc").ShouldBe(["PendingEmployee", null]);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id;", correction)).ShouldBe(1);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "EffectiveOccurredAtUtc", "IsCorrected")
            .ShouldBe([Nine.ToDateTimeUtc(), false]);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(2);

        // The other side of the limit (RN-163): at the last millisecond of the fifth day (ResponseDueAtUtc) the worker still accepts.
        clock.Now = Instant.FromUtc(2027, 1, 21, 5, 59, 59) + Duration.FromMilliseconds(999);
        var (onTime, answerOnTime) = await AcceptAsync(client, correction, content, Guid.NewGuid());
        onTime.ShouldBe(HttpStatusCode.OK, answerOnTime.ToJsonString());
        ((string?)answerOnTime["status"]).ShouldBe("Accepted");
    }

    [Fact]
    public async Task RN_162_an_accepted_added_punch_is_a_new_punch_of_the_channel_Correction_with_an_estimated_time_chained_after_the_response()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var entry = await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, content) = await ProposedAsync(hr, AddExit(employee, "2027-01-16T00:00:00.000Z"));
        var events = (await EventsAsync(identity.Database)).Count;

        // RN-187: accepted, with the punch it created (07: createdPunchId, channel Correction).
        clock.Now = Evening + Duration.FromMinutes(5);
        var (status, answer) = await AcceptAsync(client, correction, content, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var created = Guid.Parse((string)answer["createdPunchId"]!);
        created.ShouldNotBe(punch);
        var recordedAt = (Evening + Duration.FromMinutes(5)).ToDateTimeUtc();
        var exit = new DateTime(2027, 1, 16, 0, 0, 0, DateTimeKind.Utc);
        var worker = (Guid)(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", Guid.Parse((string)answer["eventId"]!)))["ActorUserId"]!;
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status", "AppliedAtUtc", "CreatedPunchId")
            .ShouldBe(["Accepted", recordedAt, created]);

        // RF-COR-001: a punch of its own, never mistaken for an original: the channel Correction with its correction, the proposed time as an estimate without
        // an anchor (RN-007), received when the worker accepted it, where the worker was placed then, not evaluated, valid and without signals.
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", created);
        Pick(row, "EmployeeId", "EmployerId", "WorkSiteId", "ClientPunchId", "PunchType", "BreakType", "Channel", "CorrectionId", "CapturedOffline")
            .ShouldBe([employee, entry["EmployerId"], entry["WorkSiteId"], created, "ClockOut", null, "Correction", correction, false]);
        Pick(row, "TrustedOccurredAtUtc", "TrustedTimeSource", "TimeEvidenceStatus", "ReceivedAtUtc", "RecordedAtUtc", "SyncDelaySeconds", "DeviceWallClock", "ClockSkewSeconds")
            .ShouldBe([exit, "Unverifiable", "UnanchoredEstimate", recordedAt, recordedAt, 7500, null, null]);
        Pick(row, "CaptureTimeZone", "IsCaptureTimeZoneInferred", "ReferenceTimeZone", "WorkMode", "RecordedByUserId", "AppVersion")
            .ShouldBe([entry["ReferenceTimeZone"], true, entry["ReferenceTimeZone"], entry["WorkMode"], worker, null]);
        Pick(row, "VerificationOutcome", "MethodResultsJson", "InitialStatus", "InitialRiskScore", "JustificationRequired", "LedgerSeq")
            .ShouldBe(["Pass", "[]", "Valid", (short)0, false, 4L]);
        Pick(row, "CommentCommitment", "IpCommitment", "AllowedIpRangeId", "LocationCommitment", "MunicipalityCode", "GeofenceResult")
            .ShouldBe([null, null, null, null, null, null]);
        ((byte[])row["EnvelopeSha256"]!).ShouldBe(Base64Url.DecodeFromChars(content), "the content the worker accepted");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].RiskSignal WHERE PunchId = @id;", created)).ShouldBe(0);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", created),
                "EmployeeId", "OriginalOccurredAtUtc", "EffectiveOccurredAtUtc", "EffectivePunchType", "WorkdayDate", "CurrentStatus", "RiskScore", "IsCorrected", "IsDisputed",
                "OpenCorrectionId")
            .ShouldBe([employee, exit, exit, "ClockOut", null, "Valid", (short)0, true, false, null]);

        // 05 §5.5: the response, then the punch it created, under the employer of the proposal; jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "PunchRecorded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        var envelopes = chain.Entries.Select(static stored => LedgerEntryV1.Parse(stored.CanonicalBytes)).ToList();
        envelopes[3].Source.ShouldBe(created);
        envelopes[3].Employer.ShouldBe(envelopes[1].Employer);
        var body = BodyOf(chain.Entries[3]);
        Pick(body, "punchType", "channel", "clientPunchId", "occurredAt", "occurredAtSource", "receivedAt", "offline", "status", "correctionId", "deviceWallClock")
            .ShouldBe(["ClockOut", "Correction", created.ToString(), "2027-01-16T00:00:00.000Z", "Unverifiable", "2027-01-16T02:05:00.000Z", false, "Valid", correction.ToString(), null]);
        (body["methods"]!.ToJsonString(), body["signals"]!.ToJsonString()).ShouldBe(("[]", "[]"));
        ((string?)body["envelopeSha256"]).ShouldBe(Convert.ToHexStringLower(Base64Url.DecodeFromChars(content)));

        // 07 §4.7: whoever reads it sees an estimate, never a certified time: a window without a start that ends when it was accepted.
        var (read, detail) = await PunchReadTests.GetAsync(hr, $"/api/v1/punches/{created}");
        read.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        Pick(detail, "channel", "occurredAt", "occurredAtSource", "timeEvidenceStatus", "isEstimated", "isCorrected", "status", "offline")
            .ShouldBe(["Correction", "2027-01-16T00:00:00.000Z", "Unverifiable", "UnanchoredEstimate", true, true, "Valid", false]);
        Same(detail["timeBound"]!, new JsonObject { ["notBefore"] = null, ["notAfter"] = "2027-01-16T02:05:00.000Z" });

        // The events: the answer, the punch (channel Correction) and the days around its time (RN-004).
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionRespondedV1), nameof(PunchRecordedV1), nameof(WorkdayInputsChangedV1)]);
        Read<PunchRecordedV1>(published[1]).ShouldBe(new PunchRecordedV1(
            created, EmployeeId.From(employee), PunchTypeCode.ClockOut, Instant.FromDateTimeUtc(exit), PunchStatusCode.Valid, PunchChannelCode.Correction, Offline: false));
        Read<WorkdayInputsChangedV1>(published[2]).ShouldBe(
            new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 14), new LocalDate(2027, 1, 16), WorkdayInputsChange.CorrectionApplied));
    }

    [Fact]
    public async Task RN_187_an_added_punch_accepted_again_with_its_key_or_twice_at_once_is_recorded_only_once()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;

        // 07 §1.4: the same acceptance again, with its key, answers what the first one did and records nothing else.
        var (first, firstContent) = await ProposedAsync(hr, AddExit(employee, "2027-01-16T00:00:00.000Z"));
        var key = Guid.NewGuid();
        var (status, answer) = await AcceptAsync(client, first, firstContent, key);
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var (again, repeated) = await AcceptAsync(client, first, firstContent, key);
        again.ShouldBe(HttpStatusCode.OK, repeated.ToJsonString());
        Same(repeated, answer);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE CorrectionId = @id;", first)).ShouldBe(1);

        // RN-187: two acceptances at once, with two keys: the lock of the worker orders them, the second finds the proposal already accepted and creates
        // no punch; a correction never adds two punches. An entry after the added exit, so that the sequence holds (RN-022).
        var entry = AddExit(employee, "2027-01-16T01:00:00.000Z");
        entry["proposed"]!["punchType"] = "ClockIn";
        var (second, secondContent) = await ProposedAsync(hr, entry);
        var twice = await Task.WhenAll(
            AcceptAsync(client, second, secondContent, Guid.NewGuid()),
            AcceptAsync(client, second, secondContent, Guid.NewGuid()));
        twice.Select(static result => result.Status).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        ((string?)twice.Single(static result => result.Status == HttpStatusCode.Conflict).Body["code"]).ShouldBe("InvalidStateTransition", "the loser finds it accepted");
        var created = Guid.Parse((string)twice.Single(static result => result.Status == HttpStatusCode.OK).Body["createdPunchId"]!);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE CorrectionId = @id;", second)).ShouldBe(1);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", second), "Status", "CreatedPunchId").ShouldBe(["Accepted", created]);

        // One response and one punch for each correction in the chain, which jornada-verify accepts.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(
            ["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "PunchRecorded", "CorrectionProposed", "CorrectionResponded", "PunchRecorded"]);
        LedgerEntryV1.Parse(chain.Entries[^1].CanonicalBytes).Source.ShouldBe(created);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task RN_162_an_accepted_change_of_type_changes_the_type_in_force_and_recalculates_only_the_days_around_its_unchanged_time()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        await RiskSignalAdditionTests.PunchAsync(client, Nine);

        // 13:00: a second entry in a row, which the worker meant as their exit.
        var one = Nine + Duration.FromHours(4);
        clock.Now = one;
        var (punched, punchBody) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(one)));
        punched.ShouldBe(HttpStatusCode.Created, punchBody.ToJsonString());
        var punch = Guid.Parse((string)punchBody["punch"]!["punchId"]!);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, content) = await ProposedAsync(hr, new JsonObject
        {
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = Workday,
            ["kind"] = "ChangeType",
            ["targetPunchId"] = punch.ToString(),
            ["proposed"] = new JsonObject { ["punchType"] = "ClockOut" },
            ["reasonCode"] = "Other",
            ["reasonText"] = "El trabajador marcó entrada en lugar de salida.",
        });
        var original = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch));
        var view = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch));
        var events = (await EventsAsync(identity.Database)).Count;

        clock.Now = Evening + Duration.FromMinutes(5);
        var (status, answer) = await AcceptAsync(client, correction, content, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        Pick(answer, "status", "createdPunchId").ShouldBe(["Accepted", null]);

        // RN-162: the punch is the one recorded (P-1); its type in force is the proposed one, corrected, at the same time.
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch)).ShouldBe(original);
        var after = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch));
        view["EffectivePunchType"] = "ClockOut";
        view["IsCorrected"] = true;
        view["OpenCorrectionId"] = null;
        after.Where(static column => column.Key is not ("UpdatedAtUtc" or "RowVersion")).ShouldBe(view.Where(static column => column.Key is not ("UpdatedAtUtc" or "RowVersion")));
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "PunchRecorded", "CorrectionProposed", "CorrectionResponded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        // The time does not change, so its days are the one of that time with the one before and after (RN-004).
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionRespondedV1), nameof(WorkdayInputsChangedV1)]);
        Read<WorkdayInputsChangedV1>(published[1]).ShouldBe(
            new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 14), new LocalDate(2027, 1, 16), WorkdayInputsChange.CorrectionApplied));
    }

    [Fact]
    public async Task RN_160_an_accepted_reassignment_gives_the_punch_its_workday_without_moving_it_in_time_and_both_workdays_are_recalculated()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, content) = await ProposedAsync(hr, Reassign(employee, punch, "2027-01-14"));
        var original = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch));
        var view = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch));
        var events = (await EventsAsync(identity.Database)).Count;

        // RN-187: accepted and applied (part 19e-3), without a punch of its own.
        clock.Now = Evening + Duration.FromMinutes(5);
        var (status, answer) = await AcceptAsync(client, correction, content, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        Pick(answer, "status", "appliedAt", "createdPunchId").ShouldBe(["Accepted", "2027-01-16T02:05:00.000Z", null]);
        var recordedAt = (Evening + Duration.FromMinutes(5)).ToDateTimeUtc();
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status", "AppliedAtUtc", "ProposedWorkdayDate", "CreatedPunchId")
            .ShouldBe(["Accepted", recordedAt, new DateTime(2027, 1, 14), null]);

        // RN-004: the punch is the one recorded (P-1) and its value in force keeps its time and type; only its workday changes, to the date accepted, which
        // the calculation follows (ITimeTrackingQueries.GetPunchesInForceAsync).
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch)).ShouldBe(original);
        var after = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch));
        view["WorkdayDate"] = new DateTime(2027, 1, 14);
        view["IsCorrected"] = true;
        view["OpenCorrectionId"] = null;
        after.Where(static column => column.Key is not ("UpdatedAtUtc" or "RowVersion")).ShouldBe(view.Where(static column => column.Key is not ("UpdatedAtUtc" or "RowVersion")));

        // The chain: the punch, the proposal and the acceptance; jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        // The events: the answer, and the days from the one before the workday it gets (14 January) to the one after the workday it leaves (15 January),
        // so both workdays are recalculated (RN-004).
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionRespondedV1), nameof(WorkdayInputsChangedV1)]);
        Read<WorkdayInputsChangedV1>(published[1]).ShouldBe(
            new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 13), new LocalDate(2027, 1, 16), WorkdayInputsChange.CorrectionApplied));

        // A second reassignment, back to the 15th, replaces it (RN-162: in the order they were applied); its days cover the date it had and the one it gets.
        clock.Now = Evening + Duration.FromMinutes(10);
        var (back, backContent) = await ProposedAsync(hr, Reassign(employee, punch, "2027-01-15", workday: "2027-01-14"));
        var before = (await EventsAsync(identity.Database)).Count;
        clock.Now = Evening + Duration.FromMinutes(11);
        (await AcceptAsync(client, back, backContent, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "WorkdayDate", "EffectiveOccurredAtUtc", "IsCorrected")
            .ShouldBe([new DateTime(2027, 1, 15), Nine.ToDateTimeUtc(), true]);
        Read<WorkdayInputsChangedV1>((await EventsAsync(identity.Database)).Skip(before).Single(static message => message.Type == nameof(WorkdayInputsChangedV1))).ShouldBe(
            new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 13), new LocalDate(2027, 1, 16), WorkdayInputsChange.CorrectionApplied));
    }

    [Fact]
    public async Task An_added_punch_is_not_accepted_where_the_worker_had_no_relation_with_its_employer_and_the_worker_may_still_reject_it()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        // The exit at 00:30 of the 16th in Mexico City, within the open workday of the entry (RN-005, 16 hours).
        var later = Instant.FromUtc(2027, 1, 16, 8, 0);
        clock.Now = later;
        var (correction, content) = await ProposedAsync(hr, AddExit(employee, "2027-01-16T06:30:00.000Z"));

        // A termination dated back to the 15th: the workday (and its policies) is still in force, but at the proposed time, already the 16th, the worker
        // has no labour relation in force (RF-ADM-015 CA1), so the punch has nowhere to go.
        clock.Now = later + Duration.FromMinutes(5);
        var (ended, change) = await SendAsync(hr, $"/api/v1/employees/{employee}/terminate", new JsonObject { ["terminationDate"] = "2027-01-15", ["reasonCode"] = "Resignation" }, Guid.NewGuid());
        ended.ShouldBe(HttpStatusCode.OK, change.ToJsonString());
        clock.Now = later + Duration.FromMinutes(10);
        var (status, problem) = await AcceptAsync(client, correction, content, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("CorrectionNotApplicable");

        // Nothing was kept: no punch, the proposal waits with its one event and the chain has the punch and the proposal; the worker still rejects it (D14).
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE CorrectionId = @id;", correction)).ShouldBe(0);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status", "CreatedPunchId").ShouldBe(["PendingEmployee", null]);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(2);
        var (rejected, answer) = await SendAsync(client, $"{Corrections}/{correction}/reject", new JsonObject { ["comment"] = "Ya no trabajaba ahí ese día." }, Guid.NewGuid());
        rejected.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        ((string?)answer["status"]).ShouldBe("Rejected");
    }

    [Fact]
    public async Task RN_161_with_reauth_on_accept_the_worker_accepts_only_within_ten_minutes_of_their_authentication_and_the_event_keeps_it()
    {
        // The identity server dates the authentication with its own clock, so this case lives in the present: the workday is yesterday in Mexico City.
        var zone = DateTimeZoneProviders.Tzdb["America/Mexico_City"];
        var now = SystemClock.Instance.GetCurrentInstant();
        var yesterday = now.InZone(zone).Date.PlusDays(-1);
        var nine = (yesterday + new LocalTime(9, 0)).InZoneStrictly(zone).ToInstant();
        var clock = new FieldEncryptionTests.MutableClock(now);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var admin = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(admin, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, admin, "TenantAdmin", "Tenant", null);
        using var adminClient = api.CreateClient(await TokenAsync(identity, admin));
        var (saved, policy) = await PutAsync(adminClient, "/api/v1/policies/Correction/reauth_on_accept", new JsonObject
        {
            ["scopeType"] = "Employee",
            ["scopeId"] = employee.ToString(),
            ["validFrom"] = "2026-01-01",
            ["value"] = true,
            ["changeReason"] = "Aceptar una corrección pide autenticación reciente.",
        });
        saved.ShouldBe(HttpStatusCode.OK, policy.ToJsonString());

        clock.Now = nine;
        var (punched, punchBody) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(nine)));
        punched.ShouldBe(HttpStatusCode.Created, punchBody.ToJsonString());
        var punch = Guid.Parse((string)punchBody["punch"]!["punchId"]!);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = nine + Duration.FromHours(11);
        var proposal = ChangeTime(employee, punch, Rfc3339.Format(nine - Duration.FromMinutes(15)));
        proposal["workdayDate"] = yesterday.ToString("uuuu-MM-dd", CultureInfo.InvariantCulture);
        var (correction, content) = await ProposedAsync(hr, proposal);

        // Eleven minutes after the sign-in of the worker the authentication is no longer recent: 401 with the challenge of RFC 9470, and nothing is kept.
        clock.Now = SystemClock.Instance.GetCurrentInstant() + Duration.FromMinutes(11);
        var key = Guid.NewGuid();
        var (stale, problem, challenge) = await AcceptWithHeadersAsync(client, correction, content, key);
        stale.ShouldBe(HttpStatusCode.Unauthorized, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ReauthenticationRequired");
        challenge.ShouldBe("Bearer error=\"insufficient_user_authentication\", max_age=600");
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status").ShouldBe(["PendingEmployee"]);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id;", correction)).ShouldBe(1);

        // Within the window the same request, with the same key, runs (a 401 is not stored under the key). Here the clock of the API is a minute behind
        // the identity server, so the authentication is dated after the acceptance: it is recent (within the skew), and the event keeps the time of the
        // acceptance, never a later one (CK_PunchCorrectionEvent_ReauthAtUtc).
        clock.Now = now - Duration.FromMinutes(1);
        var (fresh, answer) = await AcceptAsync(client, correction, content, key);
        fresh.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var accepted = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", Guid.Parse((string)answer["eventId"]!));
        ((DateTime)accepted["ReauthAtUtc"]!).ShouldBe((DateTime)accepted["RecordedAtUtc"]!);

        // With the clocks in step the event keeps when they authenticated: the sign-in of this test, minutes before the acceptance, to the second.
        clock.Now = SystemClock.Instance.GetCurrentInstant();
        var again = ChangeTime(employee, punch, Rfc3339.Format(nine - Duration.FromMinutes(20)));
        again["workdayDate"] = yesterday.ToString("uuuu-MM-dd", CultureInfo.InvariantCulture);
        var (second, secondContent) = await ProposedAsync(hr, again);
        clock.Now = SystemClock.Instance.GetCurrentInstant() + Duration.FromMinutes(5);
        var (inStep, inStepAnswer) = await AcceptAsync(client, second, secondContent, Guid.NewGuid());
        inStep.ShouldBe(HttpStatusCode.OK, inStepAnswer.ToJsonString());
        var later = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", Guid.Parse((string)inStepAnswer["eventId"]!));
        var reauthAt = Instant.FromDateTimeUtc(DateTime.SpecifyKind((DateTime)later["ReauthAtUtc"]!, DateTimeKind.Utc));
        var recordedAt = Instant.FromDateTimeUtc(DateTime.SpecifyKind((DateTime)later["RecordedAtUtc"]!, DateTimeKind.Utc));
        reauthAt.ShouldBeGreaterThanOrEqualTo(Instant.FromUnixTimeSeconds(now.ToUnixTimeSeconds()), "the sign-in came after the start of this test");
        reauthAt.ToUnixTimeTicks().ShouldBe(reauthAt.ToUnixTimeSeconds() * NodaConstants.TicksPerSecond, "auth_time is a number of seconds");
        (recordedAt - reauthAt).ShouldBeGreaterThan(Duration.FromMinutes(1), "the time of the sign-in, not that of the acceptance");
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        ((string?)BodyOf(chain.Entries[2])["reauthAt"]).ShouldBe(Rfc3339.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind((DateTime)accepted["ReauthAtUtc"]!, DateTimeKind.Utc))));
        ((string?)BodyOf(chain.Entries[^1])["reauthAt"]).ShouldBe(Rfc3339.Format(reauthAt));
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    private const string Base64UrlAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    internal static JsonObject ChangeTime(Guid employee, Guid punch, string at) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = Workday,
        ["kind"] = "ChangeTime",
        ["targetPunchId"] = punch.ToString(),
        ["proposed"] = new JsonObject { ["occurredAt"] = at },
        ["reasonCode"] = "ForgotToPunch",
        ["reasonText"] = "El trabajador avisó que entró antes.",
    };

    private static JsonObject AddExit(Guid employee, string at) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = Workday,
        ["kind"] = "AddPunch",
        ["proposed"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = at },
        ["reasonCode"] = "ForgotToPunch",
        ["reasonText"] = "El trabajador avisó que salió a las 18:00.",
    };

    private static JsonObject Reassign(Guid employee, Guid punch, string to, string workday = Workday) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = workday,
        ["kind"] = "ReassignWorkdayDate",
        ["targetPunchId"] = punch.ToString(),
        ["proposed"] = new JsonObject { ["workdayDate"] = to },
        ["reasonCode"] = "Other",
        ["reasonText"] = "La entrada pertenece al turno del día anterior.",
    };

    private static JsonObject Invalidate(Guid employee, Guid punch) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = Workday,
        ["kind"] = "InvalidatePunch",
        ["targetPunchId"] = punch.ToString(),
        ["reasonCode"] = "Other",
        ["reasonText"] = "El marcaje se hizo por error desde otro teléfono.",
    };

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    // The fields of a JSON object as plain values: a text, a flag, null, or the JSON of anything else.
    private static object?[] Pick(JsonObject node, params string[] fields) =>
    [
        .. fields.Select(field => node[field] switch
        {
            null => (object?)null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            JsonValue value when value.TryGetValue<bool>(out var flag) => flag,
            var other => other.ToJsonString(),
        }),
    ];

    internal static async Task<(Guid Id, string Content)> ProposedAsync(HttpClient client, JsonObject body)
    {
        var (status, answer) = await SendAsync(client, Corrections, body, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.Created, answer.ToJsonString());
        return (Guid.Parse((string)answer["correctionId"]!), (string)answer["contentSha256"]!);
    }

    internal static async Task<(HttpStatusCode Status, JsonObject Body)> AcceptAsync(HttpClient client, Guid correction, string? content, Guid? key)
    {
        var (status, body, _) = await AcceptWithHeadersAsync(client, correction, content, key);
        return (status, body);
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Challenge)> AcceptWithHeadersAsync(
        HttpClient client, Guid correction, string? content, Guid? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"{Corrections}/{correction}/accept", UriKind.Relative))
        {
            Content = JsonContent.Create(new JsonObject { ["contentSha256"] = content }),
        };
        if (key is { } value)
        {
            request.Headers.Add("Idempotency-Key", value.ToString());
        }

        // Through the gateway when the API trusts it; otherwise the header is ignored.
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "189.203.4.12, 10.40.0.5");
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.WwwAuthenticate.ToString() is { Length: > 0 } header ? header : null);
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> SendAsync(HttpClient client, string path, JsonObject body, Guid key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key.ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> PutAsync(HttpClient client, string path, JsonObject body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(path, UriKind.Relative)) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        return (response.StatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!.AsObject());
    }

    internal static async Task<(byte[] Address, byte[] Salt)> NetworkAsync(TestDatabase database, long auditEntry)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT IpAddress, IpSalt FROM compl.AuditEntryNetwork WHERE AuditEntryId = @id;";
        command.Parameters.AddWithValue("@id", auditEntry);
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue("the entry keeps the address apart");
        return ((byte[])reader[0], (byte[])reader[1]);
    }

    private static async Task<int> CountAsync(TestDatabase database, string query, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", id);
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
