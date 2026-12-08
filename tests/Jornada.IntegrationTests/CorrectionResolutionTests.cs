using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Corrections;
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
/// <c>POST /corrections/{id}/resolve</c> (BLK-F1-019 part 19g; 07 API-Corrections, RN-164, D14): HR applies a proposal of the employer that the worker
/// rejected or did not answer, with its justification and its evidence (described in words until the attachments, <c>PA-019-2</c>) and a recent
/// authentication. The resolution keeps its evidence in a new event chained as <c>CorrectionResolved</c> and applies the correction as an acceptance does,
/// but in dispute: the original punch never changes, its value in force (or the punch an <c>AddPunch</c> creates) carries <c>IsDisputed</c>.
/// </summary>
/// <remarks>
/// The identity server dates the authentication with its own clock, and a resolution always asks for a recent one (07 §2.2), so these cases live in the
/// present: the workday is a day of the last week in Mexico City, and the resolution happens now.
/// </remarks>
public sealed class CorrectionResolutionTests(SqlServerFixture sql)
{
    private const string Corrections = "/api/v1/corrections";
    private const string Justification = "El reloj checador del centro registró la entrada a las 08:45 y el trabajador no lo objetó por escrito.";
    private const string Evidence = "Bitácora del vigilante del 14 de enero, hoja 3, firmada por el supervisor.";

    // The gateway in front of the API (SEC-020): the address of HR is the one it forwards.
    private static readonly ClientAddressPolicy Gateway = new(RequestFrontEnd.AppService, [IPNetwork.Parse("10.40.0.0/24")]);

    private static readonly DateTimeZone MexicoCity = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_164_HR_resolves_a_rejected_change_of_time_with_its_justification_and_evidence_and_the_value_in_force_is_in_dispute()
    {
        var started = Now();
        var (day, nine) = DayOf(-1);
        var clock = new FieldEncryptionTests.MutableClock(nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.Replace(ServiceDescriptor.Singleton(Gateway));
        });
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = nine + Duration.FromHours(11);
        var proposedAt = nine - Duration.FromMinutes(15);
        var (correction, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, ChangeTime(employee, punch, day, proposedAt));
        clock.Now = nine + Duration.FromHours(11) + Duration.FromMinutes(5);
        (await RejectAsync(client, correction)).ShouldBe(HttpStatusCode.OK);
        var original = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch));
        var events = (await EventsAsync(identity.Database)).Count;

        // RN-164: Rejected → EmployerResolved by HR; the same key answers the same resolution (07 §1.4).
        var now = Now();
        clock.Now = now;
        var key = Guid.NewGuid();
        var (status, answer, _) = await ResolveAsync(hr, correction, Body(), key);
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var eventId = Guid.Parse((string)answer["eventId"]!);
        Same(answer, new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["eventId"] = eventId.ToString(),
            ["fromStatus"] = "Rejected",
            ["status"] = "EmployerResolved",
            ["recordedAt"] = Rfc3339.Format(now),
            ["appliedAt"] = Rfc3339.Format(now),
            ["createdPunchId"] = null,
        });
        var (replayed, again, _) = await ResolveAsync(hr, correction, Body(), key);
        replayed.ShouldBe(HttpStatusCode.OK, again.ToJsonString());
        Same(again, answer);

        // The row is applied and in dispute; its event, by HR, with the content it resolved, both notes, the commitment to its address and the time of
        // its recent authentication (07 §2.2), never after the resolution.
        var recordedAt = now.ToDateTimeUtc();
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status", "StatusChangedAtUtc", "AppliedAtUtc", "CreatedPunchId")
            .ShouldBe(["EmployerResolved", recordedAt, recordedAt, null]);
        var resolved = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", eventId);
        var person = (Guid)resolved["ActorUserId"]!;
        Pick(resolved, "CorrectionId", "EmployeeId", "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorKind", "RecordedAtUtc", "LedgerSeq")
            .ShouldBe([correction, employee, "EmployerResolved", "Rejected", "EmployerResolved", "Hr", "User", recordedAt, 4L]);
        Pick(resolved, "DeviceId", "EvidenceAttachmentId", "OnBehalfOfUserId").ShouldBe([null, null, null]);
        ((byte[])resolved["ContentSha256"]!).ShouldBe(Base64Url.DecodeFromChars(content));
        var reauthAt = (DateTime)resolved["ReauthAtUtc"]!;
        reauthAt.ShouldBeLessThanOrEqualTo(recordedAt);
        reauthAt.ShouldBeGreaterThanOrEqualTo(started.ToDateTimeUtc(), "the sign-in of HR in this test");

        // The justification and the evidence, each in its note of the correction, with its salt and its commitment (PA-019-2: the evidence in words).
        var justification = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)resolved["NoteId"]!);
        var evidence = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)resolved["EvidenceNoteId"]!);
        Pick(justification, "Kind", "EmployeeId", "SubjectId", "Text", "AuthorUserId", "CreatedAtUtc").ShouldBe(["EmployerResolution", employee, correction, Justification, person, recordedAt]);
        Pick(evidence, "Kind", "EmployeeId", "SubjectId", "Text", "AuthorUserId", "CreatedAtUtc").ShouldBe(["ResolutionEvidence", employee, correction, Evidence, person, recordedAt]);

        // The address in the entry of the audit log, under the salt of the commitment of the event; never the texts.
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "CorrectionResolved").ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId, audited.ActorUserId).ShouldBe(("PunchCorrection", correction.ToString("D"), (Guid?)person));
        var (address, salt) = await NetworkAsync(identity.Database, audited.Id);
        address.ShouldBe(IPAddress.Parse("189.203.4.12").GetAddressBytes());
        var commitment = HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes("189.203.4.12"));
        ((byte[])resolved["IpCommitment"]!).ShouldBe(commitment, "HMAC-SHA256(salt, canonical IP), ADR-004");
        audited.IpCommitment.ShouldBe(commitment);
        audited.ChangesJson!.ShouldNotContain("Bitácora", Case.Sensitive);

        // The chain: the punch, the proposal, the rejection and the resolution with the commitments of both notes; jornada-verify passes, and neither the
        // texts nor the address are in it.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "CorrectionResolved"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        Same(BodyOf(chain.Entries[3]), new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["resolution"] = "EmployerResolved",
            ["resolvedBy"] = person.ToString(),
            ["justificationCommitment"] = Base64Url.EncodeToString((byte[])justification["Commitment"]!),
            ["evidenceSha256"] = null,
            ["evidenceCommitment"] = Base64Url.EncodeToString((byte[])evidence["Commitment"]!),
            ["appliedPunchId"] = punch.ToString(),
        });
        LedgerEntryV1.Parse(chain.Entries[3].CanonicalBytes).Source.ShouldBe(eventId);
        var canonical = Encoding.UTF8.GetString(chain.Entries[3].CanonicalBytes.Span);
        canonical.ShouldNotContain("reloj checador", Case.Sensitive);
        canonical.ShouldNotContain("Bitácora", Case.Sensitive);
        canonical.ShouldNotContain("189.203", Case.Sensitive);

        // RN-162, RN-164: the punch is the one recorded (P-1); its value in force is the proposed time, corrected and in dispute.
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch)).ShouldBe(original);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch),
                "EffectiveOccurredAtUtc", "OriginalOccurredAtUtc", "IsCorrected", "IsDisputed", "CurrentStatus", "OpenCorrectionId")
            .ShouldBe([proposedAt.ToDateTimeUtc(), nine.ToDateTimeUtc(), true, true, "Valid", null]);

        // The events: the resolution for Notifications and Attendance, and the days of the old and new time, with the one before and after (05 §11.2).
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionResolvedV1), nameof(WorkdayInputsChangedV1)]);
        Read<CorrectionResolvedV1>(published[0]).ShouldBe(new CorrectionResolvedV1(correction, EmployeeId.From(employee), day, CorrectionStatusCode.EmployerResolved));
        Read<WorkdayInputsChangedV1>(published[1]).ShouldBe(
            new WorkdayInputsChangedV1(EmployeeId.From(employee), day.PlusDays(-1), day.PlusDays(1), WorkdayInputsChange.CorrectionApplied));

        // The detail shows the step with its justification and its evidence to whoever reaches the worker, the worker included (RN-164).
        foreach (var reader in new[] { hr, client })
        {
            var (read, detail) = await PunchReadTests.GetAsync(reader, $"{Corrections}/{correction}");
            read.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
            ((string?)detail["status"]).ShouldBe("EmployerResolved");
            var step = detail["timeline"]!.AsArray()[^1]!;
            Pick(step.AsObject(), "eventType", "fromStatus", "status", "note", "evidence", "reauthenticatedAt")
                .ShouldBe(["EmployerResolved", "Rejected", "EmployerResolved", Justification, Evidence, Rfc3339.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(reauthAt, DateTimeKind.Utc)))]);
        }

        // Once resolved there is nothing more to resolve (RN-187).
        var (twice, problem, _) = await ResolveAsync(hr, correction, Body(), Guid.NewGuid());
        twice.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("InvalidStateTransition");
    }

    [Fact]
    public async Task RN_164_an_added_punch_the_worker_did_not_answer_is_resolved_as_a_new_punch_in_dispute_chained_after_the_resolution()
    {
        var (day, nine) = DayOf(-7);
        var clock = new FieldEncryptionTests.MutableClock(nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await using var worker = RiskSignalAdditionTests.Worker(
            identity.Database, clock, static services => services.AddSingleton<ICorrectionDeadlineJobs>(new RecordingCorrectionDeadlineJobs()));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, nine);
        var entry = await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = nine + Duration.FromHours(11);
        var exit = nine + Duration.FromHours(9);
        var (correction, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, AddExit(employee, day, exit));

        // RN-163: the worker did not answer by the end of the fifth day, so the system left it NoResponse.
        clock.Now = Now() - Duration.FromHours(1);
        await ExpireAsync(worker, correction);
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"].ShouldBe("NoResponse");
        var events = (await EventsAsync(identity.Database)).Count;

        // RN-164: NoResponse → EmployerResolved, with the punch it created (07: createdPunchId).
        var now = Now();
        clock.Now = now;
        var (status, answer, _) = await ResolveAsync(hr, correction, Body(), Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        Pick(answer, "fromStatus", "status", "appliedAt").ShouldBe(["NoResponse", "EmployerResolved", Rfc3339.Format(now)]);
        var created = Guid.Parse((string)answer["createdPunchId"]!);
        var recordedAt = now.ToDateTimeUtc();
        var person = (Guid)(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", Guid.Parse((string)answer["eventId"]!)))["ActorUserId"]!;
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status", "AppliedAtUtc", "CreatedPunchId")
            .ShouldBe(["EmployerResolved", recordedAt, created]);

        // RF-COR-001: a punch of the channel Correction with its correction, the proposed time as an estimate (RN-007), recorded by HR who resolved it,
        // where the worker was placed then; its view is corrected and in dispute (RN-164: the whole punch comes from the resolution).
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", created);
        Pick(row, "EmployeeId", "EmployerId", "WorkSiteId", "ClientPunchId", "PunchType", "Channel", "CorrectionId", "RecordedByUserId")
            .ShouldBe([employee, entry["EmployerId"], entry["WorkSiteId"], created, "ClockOut", "Correction", correction, person]);
        Pick(row, "TrustedOccurredAtUtc", "TrustedTimeSource", "TimeEvidenceStatus", "ReceivedAtUtc", "RecordedAtUtc", "InitialStatus", "LedgerSeq")
            .ShouldBe([exit.ToDateTimeUtc(), "Unverifiable", "UnanchoredEstimate", recordedAt, recordedAt, "Valid", 5L]);
        ((byte[])row["EnvelopeSha256"]!).ShouldBe(Base64Url.DecodeFromChars(content), "the content HR resolved");
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", created),
                "EffectiveOccurredAtUtc", "EffectivePunchType", "CurrentStatus", "IsCorrected", "IsDisputed", "OpenCorrectionId")
            .ShouldBe([exit.ToDateTimeUtc(), "ClockOut", "Valid", true, true, null]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "IsCorrected", "IsDisputed").ShouldBe([false, false]);

        // 05 §5.5: the resolution names the punch it created, then the punch, under the employer of the proposal; jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "CorrectionResolved", "PunchRecorded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        ((string?)BodyOf(chain.Entries[3])["appliedPunchId"]).ShouldBe(created.ToString());
        var envelopes = chain.Entries.Select(static stored => LedgerEntryV1.Parse(stored.CanonicalBytes)).ToList();
        envelopes[4].Source.ShouldBe(created);
        envelopes[4].Employer.ShouldBe(envelopes[1].Employer);
        Pick(BodyOf(chain.Entries[4]), "channel", "correctionId", "status").ShouldBe(["Correction", correction.ToString(), "Valid"]);

        // The events: the resolution, the punch (channel Correction) and the days around its time (RN-004).
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionResolvedV1), nameof(PunchRecordedV1), nameof(WorkdayInputsChangedV1)]);
        Read<PunchRecordedV1>(published[1]).ShouldBe(new PunchRecordedV1(
            created, EmployeeId.From(employee), PunchTypeCode.ClockOut, exit, PunchStatusCode.Valid, PunchChannelCode.Correction, Offline: false));
        Read<WorkdayInputsChangedV1>(published[2]).ShouldBe(
            new WorkdayInputsChangedV1(EmployeeId.From(employee), day.PlusDays(-1), day.PlusDays(1), WorkdayInputsChange.CorrectionApplied));
    }

    [Fact]
    public async Task A_resolution_is_refused_without_its_texts_out_of_reach_of_its_own_record_before_the_worker_answered_and_without_a_recent_authentication()
    {
        var (day, nine) = DayOf(-1);
        var clock = new FieldEncryptionTests.MutableClock(nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, nine);

        // An administrator who is also a worker, with a punch of their own.
        var self = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(self, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, self, "Employee", "Self");
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, self, "TenantAdmin", "Tenant");
        var selfEmployee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, self);
        using var selfClient = api.CreateClient(await TokenAsync(identity, self));
        var ownPunch = await RiskSignalAdditionTests.PunchAsync(selfClient, nine + Duration.FromMinutes(1));

        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "Tenant");
        var (other, _) = await WorkerAsync(identity, api);
        using var hrElsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, other));
        clock.Now = nine + Duration.FromHours(11);
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, ChangeTime(employee, punch, day, nine - Duration.FromMinutes(15)));
        var (own, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, ChangeTime(selfEmployee, ownPunch, day, nine - Duration.FromMinutes(10)));
        clock.Now = Now();

        // The texts, by their field, never repeating them (a lone surrogate does not survive JSON: ResolveCorrectionValidatorTests); a member the body does
        // not know is refused, and so is an attachment, which the body does not have until the attachments exist (BLK-F2-010).
        var path = $"{Corrections}/{correction}/resolve";
        foreach (var (body, field) in new (JsonObject Body, string Field)[]
        {
            (new JsonObject { ["evidenceText"] = Evidence }, "justification"),
            (new JsonObject { ["justification"] = " ", ["evidenceText"] = Evidence }, "justification"),
            (new JsonObject { ["justification"] = new string('a', 1001), ["evidenceText"] = Evidence }, "justification"),
            (new JsonObject { ["justification"] = Justification }, "evidenceText"),
        })
        {
            var (status, problem, _) = await ResolveAsync(hr, correction, body, Guid.NewGuid());
            status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            problem["errors"]![field].ShouldNotBeNull(problem.ToJsonString());
            problem.ToJsonString().ShouldNotContain("aaaaaaaa");
        }

        foreach (var member in new[] { "counterProposal", "evidenceAttachmentId" })
        {
            var unknown = Body();
            unknown[member] = Guid.NewGuid().ToString();
            (await ResolveAsync(hr, correction, unknown, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.BadRequest, member);
        }

        using (var response = await hr.PostAsJsonAsync(path, Body(), Token))
        {
            ((int)response.StatusCode).ShouldBe(428, "07 §1.4: the key is required");
        }

        // Only HR resolves (Correction.Resolve): the worker has no permission; HR out of reach of the worker, or a correction that does not exist, is 404.
        (await ResolveAsync(client, correction, Body(), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await ResolveAsync(hrElsewhere, correction, Body(), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await ResolveAsync(hr, Guid.CreateVersion7(), Body(), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);

        // RN-187: while it waits for the worker there is nothing to resolve.
        var (early, problemOfEarly, _) = await ResolveAsync(hr, correction, Body(), Guid.NewGuid());
        early.ShouldBe(HttpStatusCode.Conflict, problemOfEarly.ToJsonString());
        ((string?)problemOfEarly["code"]).ShouldBe("InvalidStateTransition");

        // RN-164: the person who resolves is never the affected worker, whatever their role.
        (await RejectAsync(selfClient, own)).ShouldBe(HttpStatusCode.OK);
        var (conflict, problemOfConflict, _) = await ResolveAsync(selfClient, own, Body(), Guid.NewGuid());
        conflict.ShouldBe(HttpStatusCode.Forbidden, problemOfConflict.ToJsonString());
        ((string?)problemOfConflict["code"]).ShouldBe("ConflictOfInterest");

        // 07 §2.2: eleven minutes after the sign-in of HR the authentication is no longer recent: 401 with the challenge of RFC 9470, and nothing is kept.
        (await RejectAsync(client, correction)).ShouldBe(HttpStatusCode.OK);
        clock.Now = Now() + Duration.FromMinutes(11);
        var key = Guid.NewGuid();
        var (stale, problemOfStale, challenge) = await ResolveAsync(hr, correction, Body(), key);
        stale.ShouldBe(HttpStatusCode.Unauthorized, problemOfStale.ToJsonString());
        ((string?)problemOfStale["code"]).ShouldBe("ReauthenticationRequired");
        challenge.ShouldBe("Bearer error=\"insufficient_user_authentication\", max_age=600");
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status", "AppliedAtUtc").ShouldBe(["Rejected", null]);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id;", correction)).ShouldBe(2);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE SubjectId = @id;", correction)).ShouldBe(2, "the reason and the comment");
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(3);

        // Within the window, two resolutions at once, with two keys: the lock of the worker orders them, and the second finds it resolved.
        clock.Now = Now();
        var twice = await Task.WhenAll(
            ResolveAsync(hr, correction, Body(), Guid.NewGuid()),
            ResolveAsync(hr, correction, Body(), Guid.NewGuid()));
        twice.Select(static result => result.Status).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        ((string?)twice.Single(static result => result.Status == HttpStatusCode.Conflict).Body["code"]).ShouldBe("InvalidStateTransition", "the loser finds it resolved");
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "CorrectionResolved"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task CP_26_HR_rejects_the_counterproposal_of_the_worker_and_then_resolves_the_original_proposal_in_dispute()
    {
        var (day, nine) = DayOf(-1);
        var clock = new FieldEncryptionTests.MutableClock(nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = nine + Duration.FromHours(11);
        var proposedAt = nine - Duration.FromMinutes(15);
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, ChangeTime(employee, punch, day, proposedAt));

        // CP-26: the worker rejects it with the time they say is theirs; without a direct manager, the counterproposal waits for HR of the scope (RN-200).
        clock.Now = nine + Duration.FromHours(11) + Duration.FromMinutes(5);
        var counterAt = nine - Duration.FromMinutes(5);
        var rejection = new JsonObject { ["comment"] = "Entré a las 8:55.", ["counterProposal"] = new JsonObject { ["occurredAt"] = Rfc3339.Format(counterAt) } };
        var (rejected, answerOfRejection) = await CorrectionAnswerTests.SendAsync(client, $"{Corrections}/{correction}/reject", rejection, Guid.NewGuid());
        rejected.ShouldBe(HttpStatusCode.OK, answerOfRejection.ToJsonString());
        var counter = Guid.Parse((string)answerOfRejection["counterProposalId"]!);
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, counter);
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, counter), "AssigneeKind").ShouldBe(["HrOfScope"]);

        // While the counterproposal waits, the proposal it answers is not resolved: the counterproposal is decided first.
        var now = Now();
        clock.Now = now;
        var (early, problemOfEarly, _) = await ResolveAsync(hr, correction, Body(), Guid.NewGuid());
        early.ShouldBe(HttpStatusCode.Conflict, problemOfEarly.ToJsonString());
        ((string?)problemOfEarly["code"]).ShouldBe("InvalidStateTransition");

        // HR rejects the counterproposal from the inbox, and the worker delivers the decision to TimeTracking: it frees the punch (RN-187).
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(
            hr, stepId, "reject", new JsonObject { ["comment"] = "La caseta registra las 8:45." }, Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        await ApprovalApplicationTests.AppliedAsync(identity.Database, clock);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", counter), "Status").ShouldBe(["Rejected"]);

        // RN-164: then HR resolves the original without the agreement of the worker, and the value in force is the time of HR, in dispute.
        var (status, answer, _) = await ResolveAsync(hr, correction, Body(), Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        Pick(answer, "fromStatus", "status").ShouldBe(["Rejected", "EmployerResolved"]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "EffectiveOccurredAtUtc", "IsCorrected", "IsDisputed", "OpenCorrectionId")
            .ShouldBe([proposedAt.ToDateTimeUtc(), true, true, null]);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type)
            .ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "CorrectionProposed", "CorrectionResponded", "CorrectionResolved"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task CP_26_once_the_counterproposal_of_an_added_punch_is_approved_the_original_proposal_is_not_resolved_on_top_and_HR_withdraws_it()
    {
        var (day, nine) = DayOf(-1);
        var clock = new FieldEncryptionTests.MutableClock(nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        await RiskSignalAdditionTests.PunchAsync(client, nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = nine + Duration.FromHours(11);
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, AddExit(employee, day, nine + Duration.FromHours(9)));

        // CP-26: the worker rejects the exit at 18:00 with the one they say is theirs, at 17:00; HR of the scope approves it as it was (RN-200), and
        // TimeTracking adds its punch (RN-162).
        clock.Now = nine + Duration.FromHours(11) + Duration.FromMinutes(5);
        var counterAt = nine + Duration.FromHours(8);
        var rejection = new JsonObject
        {
            ["comment"] = "Salí a las 17:00.",
            ["counterProposal"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = Rfc3339.Format(counterAt) },
        };
        var (rejected, answerOfRejection) = await CorrectionAnswerTests.SendAsync(client, $"{Corrections}/{correction}/reject", rejection, Guid.NewGuid());
        rejected.ShouldBe(HttpStatusCode.OK, answerOfRejection.ToJsonString());
        var counter = Guid.Parse((string)answerOfRejection["counterProposalId"]!);
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, counter);
        var now = Now();
        clock.Now = now;
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(hr, stepId, "approve", new JsonObject(), Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        await ApprovalApplicationTests.AppliedAsync(identity.Database, clock);
        var agreed = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", counter);
        agreed["Status"].ShouldBe("Accepted");
        var created = agreed["CreatedPunchId"].ShouldBeOfType<Guid>();
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", created), "EffectiveOccurredAtUtc", "EffectivePunchType", "IsDisputed")
            .ShouldBe([counterAt.ToDateTimeUtc(), "ClockOut", false]);
        var punches = await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE EmployeeId = @id;", employee);
        var entries = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count;

        // RN-022, RN-160: the agreed counterproposal is the value in force, so the original is not resolved on top of it (it would add a second exit at
        // 18:00), and nothing is written.
        var (onTop, problem, _) = await ResolveAsync(hr, correction, Body(), Guid.NewGuid());
        onTop.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("InvalidStateTransition");
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"].ShouldBe("Rejected");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE EmployeeId = @id;", employee)).ShouldBe(punches);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(entries);

        // HR withdraws it instead (RN-187: Rejected → Withdrawn); the agreed exit stays as the only one.
        var (withdrawn, answer) = await CorrectionAnswerTests.SendAsync(hr, $"{Corrections}/{correction}/withdraw", null, Guid.NewGuid());
        withdrawn.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        Pick(answer, "fromStatus", "status").ShouldBe(["Rejected", "Withdrawn"]);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE EmployeeId = @id;", employee)).ShouldBe(punches);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(
            ["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "CorrectionProposed", "CorrectionResponded", "PunchRecorded", "CorrectionResponded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task CP_26_in_a_line_of_counterproposals_only_the_last_proposal_waiting_for_HR_is_resolved_so_an_added_punch_gets_a_single_exit()
    {
        var (day, nine) = DayOf(-1);
        var clock = new FieldEncryptionTests.MutableClock(nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        await RiskSignalAdditionTests.PunchAsync(client, nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = nine + Duration.FromHours(11);
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, AddExit(employee, day, nine + Duration.FromHours(9)));

        // RN-187: the worker rejects the exit at 18:00 with theirs, at 18:30; HR of the scope approves that one with changes, at 18:15 (part 19h-3b), and
        // the worker rejects the new proposal too, without another value. The first proposal and the last one both wait for HR.
        clock.Now = nine + Duration.FromHours(11) + Duration.FromMinutes(5);
        var rejection = new JsonObject
        {
            ["comment"] = "Salí a las 18:30.",
            ["counterProposal"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = Rfc3339.Format(nine + Duration.FromMinutes(570)) },
        };
        var (rejected, answerOfRejection) = await CorrectionAnswerTests.SendAsync(client, $"{Corrections}/{correction}/reject", rejection, Guid.NewGuid());
        rejected.ShouldBe(HttpStatusCode.OK, answerOfRejection.ToJsonString());
        var counter = Guid.Parse((string)answerOfRejection["counterProposalId"]!);
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, counter);
        var now = Now();
        clock.Now = now;
        var lastAt = nine + Duration.FromMinutes(555);
        var changes = ApprovalDecisionTests.Proposed(new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = Rfc3339.Format(lastAt) });
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(hr, stepId, "approve", new JsonObject { ["changes"] = changes }, Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        await ApprovalApplicationTests.AppliedAsync(identity.Database, clock);
        var last = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE ParentCorrectionId = @id;", counter);
        var lastId = (Guid)last["Id"]!;
        Pick(last, "Origin", "Status").ShouldBe(["Hr", "PendingEmployee"]);
        var (rejectedAgain, answerAgain) = await CorrectionAnswerTests.SendAsync(
            client, $"{Corrections}/{lastId}/reject", new JsonObject { ["comment"] = "Tampoco salí a esa hora." }, Guid.NewGuid());
        rejectedAgain.ShouldBe(HttpStatusCode.OK, answerAgain.ToJsonString());
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status").ShouldBe(["Rejected"]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", counter), "Status").ShouldBe(["Withdrawn"]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", lastId), "Status").ShouldBe(["Rejected"]);
        var punches = await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE EmployeeId = @id;", employee);
        var entries = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count;

        // RN-022, RN-160: only the last one of the line is resolved, so the first one is 409 and nothing is written.
        var (first, problem, _) = await ResolveAsync(hr, correction, Body(), Guid.NewGuid());
        first.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("InvalidStateTransition");
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"].ShouldBe("Rejected");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE EmployeeId = @id;", employee)).ShouldBe(punches);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(entries);

        // RN-164: HR resolves the last one, and its exit at 18:15 is added, in dispute.
        var (resolved, resolution, _) = await ResolveAsync(hr, lastId, Body(), Guid.NewGuid());
        resolved.ShouldBe(HttpStatusCode.OK, resolution.ToJsonString());
        Pick(resolution, "fromStatus", "status").ShouldBe(["Rejected", "EmployerResolved"]);
        var created = Guid.Parse((string)resolution["createdPunchId"]!);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", created), "EffectiveOccurredAtUtc", "EffectivePunchType", "IsDisputed")
            .ShouldBe([lastAt.ToDateTimeUtc(), "ClockOut", true]);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE EmployeeId = @id;", employee)).ShouldBe(punches + 1);

        // Resolved, the last one is the value in force: the first one is still not resolved on top of it, and the day keeps a single exit.
        var (onTop, problemOnTop, _) = await ResolveAsync(hr, correction, Body(), Guid.NewGuid());
        onTop.ShouldBe(HttpStatusCode.Conflict, problemOnTop.ToJsonString());
        ((string?)problemOnTop["code"]).ShouldBe("InvalidStateTransition");
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"].ShouldBe("Rejected");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE EmployeeId = @id;", employee)).ShouldBe(punches + 1);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Entries.Count.ShouldBe(entries + 2);
        chain.Columns.TakeLast(2).Select(static column => column.Type).ShouldBe(["CorrectionResolved", "PunchRecorded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    // Now, to the second: auth_time is a number of seconds, and the columns keep milliseconds.
    private static Instant Now() => Instant.FromUnixTimeSeconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeSeconds());

    // A day some days before today in Mexico City, and 09:00 of it, when the worker clocks in.
    private static (LocalDate Day, Instant Nine) DayOf(int days)
    {
        var day = SystemClock.Instance.GetCurrentInstant().InZone(MexicoCity).Date.PlusDays(days);
        return (day, (day + new LocalTime(9, 0)).InZoneStrictly(MexicoCity).ToInstant());
    }

    private static JsonObject Body() => new() { ["justification"] = Justification, ["evidenceText"] = Evidence };

    private static JsonObject ChangeTime(Guid employee, Guid punch, LocalDate day, Instant at)
    {
        var body = CorrectionAcceptanceTests.ChangeTime(employee, punch, Rfc3339.Format(at));
        body["workdayDate"] = day.ToString("uuuu-MM-dd", CultureInfo.InvariantCulture);
        return body;
    }

    private static JsonObject AddExit(Guid employee, LocalDate day, Instant at) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = day.ToString("uuuu-MM-dd", CultureInfo.InvariantCulture),
        ["kind"] = "AddPunch",
        ["proposed"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = Rfc3339.Format(at) },
        ["reasonCode"] = "ForgotToPunch",
        ["reasonText"] = "El trabajador avisó que salió a las 18:00.",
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

    private static async Task<HttpStatusCode> RejectAsync(HttpClient client, Guid correction) =>
        (await CorrectionAnswerTests.SendAsync(client, $"{Corrections}/{correction}/reject", new JsonObject { ["comment"] = "No es cierto." }, Guid.NewGuid())).Status;

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Challenge)> ResolveAsync(HttpClient client, Guid correction, JsonObject body, Guid key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"{Corrections}/{correction}/resolve", UriKind.Relative)) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key.ToString());

        // Through the gateway when the API trusts it; otherwise the header is ignored.
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "189.203.4.12, 10.40.0.5");
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.WwwAuthenticate.ToString() is { Length: > 0 } header ? header : null);
    }

    // The deadline of a proposal, as Hangfire runs it: in the scope of the tenant (TenantJobFilter).
    private static async Task ExpireAsync(ServiceProvider worker, Guid correction)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = worker.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CorrectionDeadlineJob>().RunAsync(TestDatabase.TenantA, correction, daysBefore: null, Token);
    }

    private static async Task<(byte[] Address, byte[] Salt)> NetworkAsync(TestDatabase database, long auditEntry)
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
