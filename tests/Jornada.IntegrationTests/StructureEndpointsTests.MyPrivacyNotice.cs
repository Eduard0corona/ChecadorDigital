using System.Buffers.Text;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The privacy notice and the consents of the worker (RF-ADM-014, PRV-005, PRV-006, PRV-007, BLK-F1-020 part 20f-2): the worker reads the simplified notice of
/// the employer of their relation in force and records that they saw it before any capture, grants and revokes their separate consents against the full
/// notice, and each event keeps its evidence (the person, the trusted time, the hash of what was read) chained in their record as <c>ConsentRecorded</c>, with
/// the IP in the audit log.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string MyPrivacyNotice = "/api/v1/me/privacy-notice";
    private protected const string AcknowledgeMyPrivacyNotice = "/api/v1/me/privacy-notice/acknowledge";
    private protected const string MyConsents = "/api/v1/me/consents";
}

public sealed partial class StructureEndpointsMyPrivacyNoticeTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_014_the_worker_sees_the_simplified_notice_before_any_capture_and_grants_and_revokes_their_consents_with_the_evidence_chained()
    {
        await using var identity = await IdentityServer.StartAsync(sql);

        // Behind the gateway, as in production: the address of the worker who answers comes in X-Forwarded-For and reaches the audit log.
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton(Gateway)));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var unrelated = await PersonAsync(identity, api, Roles.Employee, "Self");
        var (user, employee, client) = await WorkerInAsync(identity, api, TenantA);
        using var worker = client;
        var employer = await EmployerOfAsync(identity.Database, employee);

        // Without a relation in force there is no notice to read; human resources do not see it nor act for a worker.
        var (orphan, orphanProblem, _) = await SendAsync(unrelated, HttpMethod.Get, MyPrivacyNotice);
        orphan.ShouldBe(HttpStatusCode.NotFound, orphanProblem.ToJsonString());
        (await SendAsync(unrelated, HttpMethod.Get, MyConsents)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Get, MyPrivacyNotice)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Get, MyConsents)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Post, AcknowledgeMyPrivacyNotice, Answer(Guid.NewGuid().ToString(), new string('0', 64)))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Post, $"{MyConsents}/Location/revoke")).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Before a notice: the employer of the relation and nothing to see; no consent granted, and none can be granted.
        var (read, none, _) = await SendAsync(worker, HttpMethod.Get, MyPrivacyNotice);
        read.ShouldBe(HttpStatusCode.OK, none.ToJsonString());
        ((string?)none["employerId"], (bool)none["mustAcknowledge"]!).ShouldBe((employer, false));
        none["privacyNoticeId"].ShouldBeNull();
        none["simplified"].ShouldBeNull();
        none["full"].ShouldBeNull();
        none["lastAcknowledged"].ShouldBeNull();
        var (_, nothingGranted, _) = await SendAsync(worker, HttpMethod.Get, MyConsents);
        ConsentItems(nothingGranted).ShouldBe([("Location", false, null), ("Communications", false, null)]);
        var (unpublished, unpublishedProblem, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Location/grant", Answer(Guid.NewGuid().ToString(), new string('0', 64)));
        unpublished.ShouldBe(HttpStatusCode.Conflict, unpublishedProblem.ToJsonString());
        ((string?)unpublishedProblem["code"]).ShouldBe("PrivacyNoticeNotPublished");

        // The administrator publishes the simplified and the full notices: the worker must see the simplified one, with its exact text and its SHA-256.
        var (_, created, etag) = await SendAsync(
            admin, HttpMethod.Post, PrivacyNotices, new JsonObject
            {
                ["employerId"] = employer,
                ["dataContact"] = NoticeContact,
                ["fullDraftMarkdown"] = PrivacyNoticeDrafts.Full(),
                ["simplifiedDraftMarkdown"] = PrivacyNoticeDrafts.Simplified(),
            });
        var noticeId = (string)created["id"]!;
        var (_, _, simplifiedEtag) = await SendAsync(admin, HttpMethod.Post, $"{PrivacyNotices}/{noticeId}/publish", Kind("Simplified"), ifMatch: etag);
        var (published, afterFull, fullEtag) = await SendAsync(admin, HttpMethod.Post, $"{PrivacyNotices}/{noticeId}/publish", Kind("Full"), ifMatch: simplifiedEtag);
        published.ShouldBe(HttpStatusCode.OK, afterFull.ToJsonString());
        var (_, notice, _) = await SendAsync(worker, HttpMethod.Get, MyPrivacyNotice);
        ((string?)notice["privacyNoticeId"], (string?)notice["dataContact"], (bool)notice["mustAcknowledge"]!).ShouldBe((noticeId, NoticeContact, true));
        notice["lastAcknowledged"].ShouldBeNull();
        var simplified = notice["simplified"]!;
        ((string?)simplified["kind"], (int)simplified["versionNumber"]!, (bool)simplified["isSubstantial"]!).ShouldBe(("Simplified", 1, true));
        var simplifiedId = (string)simplified["id"]!;
        var simplifiedText = (string)simplified["contentMarkdown"]!;
        var simplifiedHash = (string)simplified["contentSha256"]!;
        simplifiedHash.ShouldBe(Sha256(simplifiedText));
        simplifiedText.ShouldContain(NoticeContact, Case.Sensitive, "the variables are resolved when it is published");
        var full = notice["full"]!;
        ((string?)full["kind"], (int)full["versionNumber"]!, (string?)full["status"]).ShouldBe(("Full", 1, "Published"));
        var fullId = (string)full["id"]!;
        var fullHash = (string)full["contentSha256"]!;

        // What is recorded as seen must be what was read: a malformed body, the full notice, another hash or a version of another notice are refused.
        var (invalid, problem, _) = await SendAsync(worker, HttpMethod.Post, AcknowledgeMyPrivacyNotice, new JsonObject { ["contentSha256"] = "xyz" });
        invalid.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        problem["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["contentSha256", "versionId"]);
        var (fullShown, fullShownProblem, _) = await SendAsync(worker, HttpMethod.Post, AcknowledgeMyPrivacyNotice, Answer(fullId, fullHash));
        fullShown.ShouldBe(HttpStatusCode.Conflict, fullShownProblem.ToJsonString());
        ((string?)fullShownProblem["code"]).ShouldBe("InvalidStateTransition");
        var (mismatch, mismatchProblem, _) = await SendAsync(worker, HttpMethod.Post, AcknowledgeMyPrivacyNotice, Answer(simplifiedId, new string('0', 64)));
        mismatch.ShouldBe(HttpStatusCode.Conflict, mismatchProblem.ToJsonString());
        ((string?)mismatchProblem["code"]).ShouldBe("PrivacyNoticeContentMismatch");
        (await SendAsync(worker, HttpMethod.Post, AcknowledgeMyPrivacyNotice, Answer(Guid.NewGuid().ToString(), simplifiedHash))).Status.ShouldBe(HttpStatusCode.NotFound);

        // "Entendido" through the gateway (201); the same Idempotency-Key answers the same event, and another request finds it already seen (200).
        var key = Guid.NewGuid().ToString();
        var (acknowledged, acknowledgement) = await AnswerThroughGatewayAsync(worker, AcknowledgeMyPrivacyNotice, Answer(simplifiedId, simplifiedHash.ToUpperInvariant()), key);
        acknowledged.ShouldBe(HttpStatusCode.Created, acknowledgement.ToJsonString());
        ((string?)acknowledgement["versionId"], (int)acknowledgement["versionNumber"]!).ShouldBe((simplifiedId, 1));
        var shownId = (string)acknowledgement["id"]!;
        var (replayed, replay) = await AnswerThroughGatewayAsync(worker, AcknowledgeMyPrivacyNotice, Answer(simplifiedId, simplifiedHash.ToUpperInvariant()), key);
        replayed.ShouldBe(HttpStatusCode.Created, replay.ToJsonString());
        ((string?)replay["id"]).ShouldBe(shownId);
        var (again, seenAgain, _) = await SendAsync(worker, HttpMethod.Post, AcknowledgeMyPrivacyNotice, Answer(simplifiedId, simplifiedHash));
        again.ShouldBe(HttpStatusCode.OK, seenAgain.ToJsonString());
        ((string?)seenAgain["id"], (string?)seenAgain["acknowledgedAt"]).ShouldBe((shownId, (string?)acknowledgement["acknowledgedAt"]));
        var (_, seen, _) = await SendAsync(worker, HttpMethod.Get, MyPrivacyNotice);
        ((bool)seen["mustAcknowledge"]!, (string?)seen["lastAcknowledged"]!["versionId"]).ShouldBe((false, simplifiedId));

        // A consent is granted against the full notice read: another purpose, no body, the simplified notice or another hash are refused.
        var (biometric, biometricProblem, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Biometric/grant", Answer(fullId, fullHash));
        biometric.ShouldBe(HttpStatusCode.BadRequest, biometricProblem.ToJsonString());
        biometricProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["purpose"]);
        var (bodiless, bodilessProblem, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Location/grant");
        bodiless.ShouldBe(HttpStatusCode.BadRequest, bodilessProblem.ToJsonString());
        bodilessProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["body"]);
        var (wrongKind, wrongKindProblem, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Location/grant", Answer(simplifiedId, simplifiedHash));
        wrongKind.ShouldBe(HttpStatusCode.Conflict, wrongKindProblem.ToJsonString());
        ((string?)wrongKindProblem["code"]).ShouldBe("InvalidStateTransition");
        var (wrongHash, wrongHashProblem, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Location/grant", Answer(fullId, new string('0', 64)));
        wrongHash.ShouldBe(HttpStatusCode.Conflict, wrongHashProblem.ToJsonString());
        ((string?)wrongHashProblem["code"]).ShouldBe("PrivacyNoticeContentMismatch");

        // Granting the location (201) and again (200, nothing recorded); revoking what was never granted records nothing; revoking the location (201).
        var (granted, grant) = await AnswerThroughGatewayAsync(worker, $"{MyConsents}/Location/grant", Answer(fullId, fullHash), Guid.NewGuid().ToString());
        granted.ShouldBe(HttpStatusCode.Created, grant.ToJsonString());
        ((string?)grant["purpose"], (bool)grant["granted"]!, (string?)grant["privacyNoticeVersionId"]).ShouldBe(("Location", true, fullId));
        var (twice, sameGrant, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Location/grant", Answer(fullId, fullHash));
        twice.ShouldBe(HttpStatusCode.OK, sameGrant.ToJsonString());
        ((string?)sameGrant["changedAt"]).ShouldBe((string?)grant["changedAt"]);
        var (_, afterGrant, _) = await SendAsync(worker, HttpMethod.Get, MyConsents);
        ConsentItems(afterGrant).ShouldBe([("Location", true, fullId), ("Communications", false, null)]);
        var (neverGranted, communications, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Communications/revoke");
        neverGranted.ShouldBe(HttpStatusCode.OK, communications.ToJsonString());
        ((bool)communications["granted"]!, (string?)communications["changedAt"]).ShouldBe((false, null));
        var (revoked, revocation, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Location/revoke");
        revoked.ShouldBe(HttpStatusCode.Created, revocation.ToJsonString());
        ((bool)revocation["granted"]!, (string?)revocation["privacyNoticeVersionId"]).ShouldBe((false, fullId));
        var (_, afterRevoke, _) = await SendAsync(worker, HttpMethod.Get, MyConsents);
        ConsentItems(afterRevoke).ShouldBe([("Location", false, fullId), ("Communications", false, null)]);

        // The evidence: each event of the person with the version and the hash of what was read, chained in their record as ConsentRecorded; the IP of the
        // person is in the audit entry (06 ENT-ConsentEvent has no column for it).
        var rows = await ConsentRowsAsync(identity.Database, employee);
        rows.Select(static row => (row.Purpose, row.Action, row.VersionId)).ShouldBe(
        [
            ("PrivacyNoticeShown", "Shown", Guid.Parse(simplifiedId)),
            ("Location", "Granted", Guid.Parse(fullId)),
            ("Location", "Revoked", Guid.Parse(fullId)),
        ]);
        rows.Select(static row => Convert.ToHexStringLower(row.ContentSha256)).ShouldBe([simplifiedHash, fullHash, fullHash]);
        rows.ShouldAllBe(row => row.ActorUserId == user && row.ActorKind == "User" && row.DeviceId == null);
        rows[0].Id.ShouldBe(Guid.Parse(shownId));
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.EntityType == "ConsentEvent").ToList();
        audited.Select(static entry => entry.Action).ShouldBe(["PrivacyNoticeAcknowledged", "ConsentGranted", "ConsentRevoked"]);
        audited.Select(static entry => entry.EntityId).ShouldBe([.. rows.Select(static row => row.Id.ToString("D"))]);
        audited.ShouldAllBe(entry => entry.ActorUserId == user);
        foreach (var entry in audited.Take(2))
        {
            var network = await AuditNetworkAsync(identity.Database, entry.Id);
            network.ShouldNotBeNull();
            network.Value.Address.ShouldBe(IPAddress.Parse(GatewayAddress).GetAddressBytes());
        }

        var ledger = await LedgerEntriesAsync(identity.Database, employee);
        ledger.Select(static fact => fact.EntryType).ShouldBe(["ConsentRecorded", "ConsentRecorded", "ConsentRecorded"]);
        ledger.Select(static fact => fact.SourceId).ShouldBe([.. rows.Select(static row => row.Id)]);
        ledger.Select(static fact => fact.Seq).ShouldBe([.. rows.Select(static row => row.LedgerSeq)]);
        ledger[0].Canonical.ShouldContain("\"purpose\":\"PrivacyNoticeShown\"");
        ledger[0].Canonical.ShouldContain($"\"noticeVersionId\":\"{simplifiedId}\"");
        ledger[0].Canonical.ShouldContain($"\"contentSha256\":\"{Base64Url.EncodeToString(Convert.FromHexString(simplifiedHash))}\"");
        ledger[1].Canonical.ShouldContain("\"action\":\"Granted\"");
        ledger[2].Canonical.ShouldContain("\"action\":\"Revoked\"");
        ledger[2].Canonical.ShouldContain($"\"contentSha256\":\"{Base64Url.EncodeToString(Convert.FromHexString(fullHash))}\"");

        // "Leer aviso completo": the versions in force of their notice download as the exact text with its digest; any other version is not found.
        var download = await NoticeDownloadAsync(worker, fullId);
        download.Status.ShouldBe(HttpStatusCode.OK);
        download.ContentType.ShouldBe("text/markdown");
        Sha256(download.Text).ShouldBe(fullHash);
        download.Digest.ShouldBe($"sha-256=:{Convert.ToBase64String(Convert.FromHexString(fullHash))}:");
        download.Disposition.ShouldNotBeNull().ShouldContain("aviso-de-privacidad-integral-v1.md");
        (await NoticeDownloadAsync(worker, simplifiedId)).Text.ShouldBe(simplifiedText);
        (await NoticeDownloadAsync(worker, Guid.NewGuid().ToString())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await NoticeDownloadAsync(unrelated, fullId)).Status.ShouldBe(HttpStatusCode.NotFound);

        // A substantial v2 of the simplified notice: the worker must see it before any capture; v1 is no longer the one to see, and stays downloadable.
        var (_, _, draftEtag) = await SendAsync(
            admin, HttpMethod.Put, $"{PrivacyNotices}/{noticeId}", Edit(NoticeContact, null, PrivacyNoticeDrafts.Simplified("Cambio sustancial.\n")), ifMatch: fullEtag);
        var (_, afterV2, _) = await SendAsync(admin, HttpMethod.Post, $"{PrivacyNotices}/{noticeId}/publish", Kind("Simplified", substantial: true), ifMatch: draftEtag);
        var v2 = (string)afterV2["versions"]![0]!["id"]!;
        var (_, newVersion, _) = await SendAsync(worker, HttpMethod.Get, MyPrivacyNotice);
        ((bool)newVersion["mustAcknowledge"]!, (string?)newVersion["simplified"]!["id"], (int)newVersion["simplified"]!["versionNumber"]!).ShouldBe((true, v2, 2));
        ((string?)newVersion["lastAcknowledged"]!["versionId"]).ShouldBe(simplifiedId);
        var (old, oldProblem, _) = await SendAsync(worker, HttpMethod.Post, AcknowledgeMyPrivacyNotice, Answer(simplifiedId, simplifiedHash));
        old.ShouldBe(HttpStatusCode.Conflict, oldProblem.ToJsonString());
        ((string?)oldProblem["code"]).ShouldBe("InvalidStateTransition");
        (await NoticeDownloadAsync(worker, simplifiedId)).Status.ShouldBe(HttpStatusCode.OK, "a version the person saw stays readable");

        // The notice of another employer of the same tenant is not theirs (SEC-003): its versions, with their exact hashes, are not found to acknowledge, to
        // grant a consent against or to download, and nothing is recorded for the worker.
        var foreignEmployer = await EmployerAsync(admin, "XYZ010101AAA");
        var (_, foreign, foreignEtag) = await SendAsync(
            admin, HttpMethod.Post, PrivacyNotices, new JsonObject
            {
                ["employerId"] = foreignEmployer,
                ["dataContact"] = NoticeContact,
                ["fullDraftMarkdown"] = PrivacyNoticeDrafts.Full(),
                ["simplifiedDraftMarkdown"] = PrivacyNoticeDrafts.Simplified(),
            });
        var foreignId = (string)foreign["id"]!;
        var (_, foreignSimplified, foreignSimplifiedEtag) = await SendAsync(
            admin, HttpMethod.Post, $"{PrivacyNotices}/{foreignId}/publish", Kind("Simplified"), ifMatch: foreignEtag);
        var (_, foreignFull, _) = await SendAsync(admin, HttpMethod.Post, $"{PrivacyNotices}/{foreignId}/publish", Kind("Full"), ifMatch: foreignSimplifiedEtag);
        var (foreignSimplifiedId, foreignSimplifiedHash) = VersionOf(foreignSimplified, "Simplified");
        var (foreignFullId, foreignFullHash) = VersionOf(foreignFull, "Full");
        var foreignAcknowledgement = Answer(foreignSimplifiedId, foreignSimplifiedHash);
        (await SendAsync(worker, HttpMethod.Post, AcknowledgeMyPrivacyNotice, foreignAcknowledgement)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Location/grant", Answer(foreignFullId, foreignFullHash))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await NoticeDownloadAsync(worker, foreignFullId)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await ConsentRowsAsync(identity.Database, employee)).Count.ShouldBe(3, "no event on the notice of another employer is recorded for the worker");

        // A transfer to that employer: a consent is given to the responsible of the data, the employer of the notice it refers to (LFPDPPP art. 15 fr. III,
        // PRV-006). Before the new employer nothing is granted until the worker grants it against its full notice, and they see its notice as the first
        // time; what they granted to the first employer stays in their record and stays downloadable.
        var (regranted, _, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Location/grant", Answer(fullId, fullHash));
        regranted.ShouldBe(HttpStatusCode.Created);
        await TransferAsync(identity.Database, employee, Guid.Parse(foreignEmployer));
        var (_, transferred, _) = await SendAsync(worker, HttpMethod.Get, MyConsents);
        ConsentItems(transferred).ShouldBe([("Location", false, null), ("Communications", false, null)]);
        var (_, newEmployer, _) = await SendAsync(worker, HttpMethod.Get, MyPrivacyNotice);
        ((string?)newEmployer["employerId"], (string?)newEmployer["privacyNoticeId"], (bool)newEmployer["mustAcknowledge"]!).ShouldBe((foreignEmployer, foreignId, true));
        newEmployer["lastAcknowledged"].ShouldBeNull();
        var (grantedThere, grantThere) = await AnswerThroughGatewayAsync(
            worker, $"{MyConsents}/Location/grant", Answer(foreignFullId, foreignFullHash), Guid.NewGuid().ToString());
        grantedThere.ShouldBe(HttpStatusCode.Created, grantThere.ToJsonString());
        ((bool)grantThere["granted"]!, (string?)grantThere["privacyNoticeVersionId"]).ShouldBe((true, foreignFullId));
        var (_, afterTransfer, _) = await SendAsync(worker, HttpMethod.Get, MyConsents);
        ConsentItems(afterTransfer).ShouldBe([("Location", true, foreignFullId), ("Communications", false, null)]);
        (await ConsentRowsAsync(identity.Database, employee)).Select(static row => (row.Purpose, row.Action, row.VersionId)).Skip(3).ShouldBe(
        [
            ("Location", "Granted", Guid.Parse(fullId)),
            ("Location", "Granted", Guid.Parse(foreignFullId)),
        ]);
        (await NoticeDownloadAsync(worker, fullId)).Status.ShouldBe(HttpStatusCode.OK, "a version the person consented on stays readable");

        // The notice is of its tenant: a worker of tenant B has none, and the versions of tenant A are not found for them.
        var (_, _, otherClient) = await WorkerInAsync(identity, api, TestDatabase.TenantB.Value);
        using var otherWorker = otherClient;
        var (_, elsewhere, _) = await SendAsync(otherWorker, HttpMethod.Get, MyPrivacyNotice);
        elsewhere["privacyNoticeId"].ShouldBeNull();
        (await NoticeDownloadAsync(otherWorker, fullId)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(otherWorker, HttpMethod.Post, AcknowledgeMyPrivacyNotice, Answer(v2, simplifiedHash))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(otherWorker, HttpMethod.Post, $"{MyConsents}/Location/grant", Answer(fullId, fullHash))).Status.ShouldBe(HttpStatusCode.Conflict);
    }

    /// <summary>The id and the hash of the version in force of the given kind in the view of a notice.</summary>
    [Fact]
    public async Task RF_ADM_014_a_change_of_consent_that_waits_too_long_for_another_one_of_the_same_person_is_told_to_try_again_and_writes_nothing()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (_, employee, client) = await WorkerInAsync(identity, api, TenantA);
        using var worker = client;
        var employer = await EmployerOfAsync(identity.Database, employee);
        var (_, created, etag) = await SendAsync(
            admin, HttpMethod.Post, PrivacyNotices, new JsonObject
            {
                ["employerId"] = employer,
                ["dataContact"] = NoticeContact,
                ["fullDraftMarkdown"] = PrivacyNoticeDrafts.Full(),
                ["simplifiedDraftMarkdown"] = PrivacyNoticeDrafts.Simplified(),
            });
        var noticeId = (string)created["id"]!;
        var (_, _, simplifiedEtag) = await SendAsync(admin, HttpMethod.Post, $"{PrivacyNotices}/{noticeId}/publish", Kind("Simplified"), ifMatch: etag);
        var (_, published, _) = await SendAsync(admin, HttpMethod.Post, $"{PrivacyNotices}/{noticeId}/publish", Kind("Full"), ifMatch: simplifiedEtag);
        var (fullId, fullHash) = VersionOf(published, "Full");
        var rowsBefore = (await ConsentRowsAsync(identity.Database, employee)).Count;
        var chainBefore = (await LedgerEntriesAsync(identity.Database, employee)).Count;

        // Another change of the consents of the same person holds their lock past the wait of the API: two taps, or the web and the app at once.
        await using var holder = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = await holder.BeginTransactionAsync(Token);
        await using (var take = holder.CreateCommand())
        {
            take.Transaction = (SqlTransaction)transaction;
            take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
            take.Parameters.AddWithValue("@resource", $"compl.ConsentEvent/{employee:N}");
            ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
        }

        var (busy, busyProblem, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Location/grant", Answer(fullId, fullHash));
        busy.ShouldBe(HttpStatusCode.Conflict, busyProblem.ToJsonString());
        ((string?)busyProblem["code"]).ShouldBe("ConsentsBusy");
        (await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Communications/revoke")).Status.ShouldBe(HttpStatusCode.Conflict, "revoking waits for the same lock");
        (await ConsentRowsAsync(identity.Database, employee)).Count.ShouldBe(rowsBefore, "nothing is recorded while another change is in progress");
        (await LedgerEntriesAsync(identity.Database, employee)).Count.ShouldBe(chainBefore);
        await transaction.RollbackAsync(Token);

        // Once the other change ends, the grant is recorded once.
        var (granted, grant, _) = await SendAsync(worker, HttpMethod.Post, $"{MyConsents}/Location/grant", Answer(fullId, fullHash));
        granted.ShouldBe(HttpStatusCode.Created, grant.ToJsonString());
        (await ConsentRowsAsync(identity.Database, employee)).Skip(rowsBefore).Select(static row => (row.Purpose, row.Action)).ShouldBe([("Location", "Granted")]);
        (await LedgerEntriesAsync(identity.Database, employee)).Count.ShouldBe(chainBefore + 1);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static (string Id, string ContentSha256) VersionOf(JsonObject view, string kind)
    {
        var version = view["versions"]!.AsArray().Single(item => (string?)item!["kind"] == kind && (string?)item["status"] == "Published")!;
        return ((string)version["id"]!, (string)version["contentSha256"]!);
    }

    /// <summary>
    /// The transfer of the worker to <paramref name="employer"/> as the owner of the database records it: the relation in force ends the day before yesterday
    /// and the new one starts yesterday, in the reference zone of the dates of the relations.
    /// </summary>
    private protected static async Task TransferAsync(TestDatabase database, Guid employee, Guid employer)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'Central Standard Time (Mexico)' AS date);
            DECLARE @ended date = DATEADD(day, -2, @today), @hired date = DATEADD(day, -1, @today);
            UPDATE org.Employment SET TerminationDate = @ended, TerminationReasonCode = 'EmployerTransfer' WHERE EmployeeId = @employee AND TerminationDate IS NULL;
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, IsTrustedPosition, PayPeriodFrequency, CreatedAtUtc)
            VALUES (NEWID(), @tenant, @employee, @employer, N'B-001', @hired, @hired, 0, 'Weekly', SYSUTCDATETIME());
            """;
        command.Parameters.Add(new SqlParameter("@tenant", TestDatabase.TenantA.Value));
        command.Parameters.Add(new SqlParameter("@employee", employee));
        command.Parameters.Add(new SqlParameter("@employer", employer));
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(2);
    }

    private protected static List<(string Purpose, bool Granted, string? VersionId)> ConsentItems(JsonObject view) =>
        [.. view["items"]!.AsArray().Select(static item => ((string)item!["purpose"]!, (bool)item["granted"]!, (string?)item["privacyNoticeVersionId"]))];

    private protected static async Task<(HttpStatusCode Status, string? ContentType, string Text, string? Digest, string? Disposition)> NoticeDownloadAsync(HttpClient client, string version)
    {
        using var response = await client.GetAsync($"{MyPrivacyNotice}/versions/{version}/document", Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        var digest = response.Headers.TryGetValues("Repr-Digest", out var values) ? string.Join(",", values) : null;
        return (response.StatusCode, response.Content.Headers.ContentType?.MediaType, text, digest, response.Content.Headers.ContentDisposition?.ToString());
    }

    private protected sealed record ConsentRow(
        Guid Id, string Purpose, string Action, Guid VersionId, byte[] ContentSha256, Guid? DeviceId, long LedgerSeq, Guid ActorUserId, string ActorKind);

    private protected static async Task<List<ConsentRow>> ConsentRowsAsync(TestDatabase database, Guid employee)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Purpose, Action, PrivacyNoticeVersionId, ContentSha256, DeviceId, LedgerSeq, ActorUserId, ActorKind
            FROM compl.ConsentEvent WHERE EmployeeId = @employee ORDER BY LedgerSeq;
            """;
        command.Parameters.Add(new SqlParameter("@employee", employee));
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<ConsentRow> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add(new ConsentRow(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetGuid(3),
                (byte[])reader[4],
                reader.IsDBNull(5) ? null : reader.GetGuid(5),
                reader.GetInt64(6),
                reader.GetGuid(7),
                reader.GetString(8)));
        }

        return rows;
    }
}
