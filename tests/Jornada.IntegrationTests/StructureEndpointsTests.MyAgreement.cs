using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The agreement of the worker (RF-ADM-013, D15, RN-161, RN-189, BLK-F1-020 part 20f-1): the worker reads the agreement of the employer of their relation in
/// force, accepts or declines the exact version pending, and the act keeps its evidence (the person, the trusted time, the IP committed with the salt of
/// the audit entry, the hash of the text) chained in their record as <c>AgreementAccepted</c>; what they accepted stays downloadable as the exact text.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string MyAgreement = "/api/v1/me/agreement";
    private protected const string AcceptMyAgreement = "/api/v1/me/agreement/accept";
    private protected const string DeclineMyAgreement = "/api/v1/me/agreement/decline";
    private protected const string GatewayAddress = "189.203.4.12";
}

public sealed partial class StructureEndpointsMyAgreementTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_013_the_worker_answers_the_exact_version_pending_and_the_act_keeps_its_evidence_chained_in_their_record()
    {
        await using var identity = await IdentityServer.StartAsync(sql);

        // Behind the gateway, as in production: the address of the worker who answers comes in X-Forwarded-For and reaches the act and its audit entry.
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton(Gateway)));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var unrelated = await PersonAsync(identity, api, Roles.Employee, "Self");
        var (user, employee, client) = await WorkerInAsync(identity, api, TenantA);
        using var worker = client;
        var employer = await EmployerOfAsync(identity.Database, employee);

        // Without a relation in force there is no agreement to read; human resources do not answer for a worker.
        var (orphan, orphanProblem, _) = await SendAsync(unrelated, HttpMethod.Get, MyAgreement);
        orphan.ShouldBe(HttpStatusCode.NotFound, orphanProblem.ToJsonString());
        (await SendAsync(hr, HttpMethod.Get, MyAgreement)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Post, AcceptMyAgreement, Answer(Guid.NewGuid().ToString(), new string('0', 64)))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Before a publication: the employer of the relation, without agreement and nothing pending.
        var (read, none, _) = await SendAsync(worker, HttpMethod.Get, MyAgreement);
        read.ShouldBe(HttpStatusCode.OK, none.ToJsonString());
        ((string?)none["employerId"], (string?)none["status"]).ShouldBe((employer, "WithoutAgreement"));
        none["agreementId"].ShouldBeNull();
        none["accepted"].ShouldBeNull();
        none["pending"].ShouldBeNull();

        // v1 is published: the worker sees its exact text and the SHA-256 of it, which is what is accepted.
        var (_, created, etag) = await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(employer, AgreementDrafts.Complete()));
        var id = (string)created["id"]!;
        var (_, afterV1, v1Etag) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/publish", Substantial(true), ifMatch: etag);
        var v1 = (string)afterV1["versions"]![0]!["id"]!;
        var (_, pending, _) = await SendAsync(worker, HttpMethod.Get, MyAgreement);
        ((string?)pending["agreementId"], (string?)pending["status"]).ShouldBe((id, "WithoutAgreement"));
        ((string?)pending["title"]).ShouldNotBeNullOrWhiteSpace();
        var shown = pending["pending"]!;
        ((string?)shown["versionId"], (int)shown["versionNumber"]!, (bool)shown["isSubstantial"]!).ShouldBe((v1, 1, true));
        var text = (string)shown["contentMarkdown"]!;
        var hash = (string)shown["contentSha256"]!;
        hash.ShouldBe(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))));

        // What is answered must be what was read: a malformed hash, another hash, or a version of no agreement of theirs are refused.
        var (invalid, problem, _) = await SendAsync(worker, HttpMethod.Post, AcceptMyAgreement, new JsonObject { ["contentSha256"] = "xyz" });
        invalid.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ValidationFailed");
        problem["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["contentSha256", "versionId"]);
        var (stale, staleProblem, _) = await SendAsync(worker, HttpMethod.Post, AcceptMyAgreement, Answer(v1, new string('0', 64)));
        stale.ShouldBe(HttpStatusCode.Conflict, staleProblem.ToJsonString());
        ((string?)staleProblem["code"]).ShouldBe("AgreementContentMismatch");
        (await SendAsync(worker, HttpMethod.Post, AcceptMyAgreement, Answer(Guid.NewGuid().ToString(), hash))).Status.ShouldBe(HttpStatusCode.NotFound);

        // Declining v1 (201), and declining it again is refused: declining does not block the record of the workday.
        var (declined, declinedAct, _) = await SendAsync(worker, HttpMethod.Post, DeclineMyAgreement, Answer(v1, hash));
        declined.ShouldBe(HttpStatusCode.Created, declinedAct.ToJsonString());
        ((string?)declinedAct["action"], (string?)declinedAct["status"], (string?)declinedAct["channel"]).ShouldBe(("Declined", "Declined", "Web"));
        var (twice, twiceProblem, _) = await SendAsync(worker, HttpMethod.Post, DeclineMyAgreement, Answer(v1, hash));
        twice.ShouldBe(HttpStatusCode.Conflict, twiceProblem.ToJsonString());
        ((string?)twiceProblem["code"]).ShouldBe("InvalidStateTransition");

        // Then accepting it through the gateway (201); the same Idempotency-Key answers the same act, and nothing is pending any more.
        var key = Guid.NewGuid().ToString();
        var (accepted, act) = await AnswerThroughGatewayAsync(worker, AcceptMyAgreement, Answer(v1, hash.ToUpperInvariant()), key);
        accepted.ShouldBe(HttpStatusCode.Created, act.ToJsonString());
        ((string?)act["action"], (string?)act["status"], (string?)act["versionId"], (int)act["versionNumber"]!).ShouldBe(("Accepted", "Accepted", v1, 1));
        var acceptanceId = (string)act["acceptanceId"]!;
        var (replayed, replay) = await AnswerThroughGatewayAsync(worker, AcceptMyAgreement, Answer(v1, hash.ToUpperInvariant()), key);
        replayed.ShouldBe(HttpStatusCode.Created, replay.ToJsonString());
        ((string?)replay["acceptanceId"]).ShouldBe(acceptanceId);
        var (nothing, nothingProblem, _) = await SendAsync(worker, HttpMethod.Post, AcceptMyAgreement, Answer(v1, hash));
        nothing.ShouldBe(HttpStatusCode.Conflict, nothingProblem.ToJsonString());
        ((string?)nothingProblem["code"]).ShouldBe("InvalidStateTransition");
        var (_, standing, _) = await SendAsync(worker, HttpMethod.Get, MyAgreement);
        ((string?)standing["status"]).ShouldBe("Accepted");
        standing["pending"].ShouldBeNull();
        var kept = standing["accepted"]!;
        ((string?)kept["versionId"], (int)kept["versionNumber"]!, (string?)kept["channel"], (string?)kept["contentSha256"]).ShouldBe((v1, 1, "Web", hash));

        // The evidence (RN-161): the act of the person, with the hash of the exact text and the IP committed with the salt that the audit entry keeps
        // beside the IP for a year (ADR-004); chained in their record, in its own transaction with the projection of the standing.
        var row = await AcceptanceRowAsync(identity.Database, Guid.Parse(acceptanceId));
        (row.Action, row.Channel, row.ActorUserId, row.ActorKind).ShouldBe(("Accepted", "Web", user, "User"));
        row.ContentSha256.ShouldBe(Convert.FromHexString(hash));
        row.DeviceId.ShouldBeNull("the web has no device");
        row.ReauthAtUtc.ShouldBeNull("no policy asks to authenticate again for the agreement");
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.EntityType == "AgreementAcceptance").ToList();
        audited.Select(static entry => entry.Action).ShouldBe(["AgreementDeclined", "AgreementAccepted"]);
        var entry = audited[1];
        (entry.EntityId, entry.ActorUserId).ShouldBe((acceptanceId, user));
        var network = await AuditNetworkAsync(identity.Database, entry.Id);
        network.ShouldNotBeNull();
        var (address, salt) = network.Value;
        address.ShouldBe(IPAddress.Parse(GatewayAddress).GetAddressBytes());
        row.IpCommitment.ShouldBe(HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(GatewayAddress)));
        entry.IpCommitment.ShouldBe(row.IpCommitment);
        var ledger = await LedgerEntriesAsync(identity.Database, employee);
        ledger.Select(static fact => fact.EntryType).ShouldBe(["AgreementAccepted", "AgreementAccepted"], "declining enters the chain too, with body.action");
        ledger[1].SourceId.ShouldBe(Guid.Parse(acceptanceId));
        ledger[1].Seq.ShouldBe(row.LedgerSeq);
        ledger[0].Canonical.ShouldContain("\"action\":\"Declined\"");
        ledger[1].Canonical.ShouldContain("\"action\":\"Accepted\"");
        ledger[1].Canonical.ShouldContain($"\"contentSha256\":\"{Base64Url.EncodeToString(Convert.FromHexString(hash))}\"");
        ledger[1].Canonical.ShouldContain($"\"ipCommitment\":\"{Base64Url.EncodeToString(row.IpCommitment!)}\"");
        (await StandingRowsAsync(identity.Database)).ShouldBe(new[] { (employee.ToString("D"), "Accepted", (string?)v1, (string?)null) });
        var messages = await AgreementAcceptedMessagesAsync(identity.Database);
        messages.Count.ShouldBe(2);
        messages.ShouldAllBe(message => message.Contains(employee.ToString("D")) && message.Contains(id));

        // What was accepted is downloadable as the exact text, with its digest; a version of nothing of theirs is not found.
        var download = await DownloadAsync(worker, v1);
        download.Status.ShouldBe(HttpStatusCode.OK);
        (download.ContentType, download.Text).ShouldBe(("text/markdown", text));
        download.Digest.ShouldBe($"sha-256=:{Convert.ToBase64String(Convert.FromHexString(hash))}:");
        download.Disposition.ShouldNotBeNull().ShouldContain("convenio-v1.md");
        (await DownloadAsync(worker, Guid.NewGuid().ToString())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await DownloadAsync(unrelated, v1)).Status.ShouldBe(HttpStatusCode.NotFound);

        // A substantial v2: the worker keeps v1 accepted and has v2 pending; v1 is no longer the version to answer, and both are downloadable.
        var (_, _, draftEtag) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/versions", DraftEdit(AgreementDrafts.Complete("Cambio sustancial.\n")), ifMatch: v1Etag);
        var (_, afterV2, _) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/publish", Substantial(true), ifMatch: draftEtag);
        var v2 = (string)afterV2["versions"]![0]!["id"]!;
        var (_, reacceptance, _) = await SendAsync(worker, HttpMethod.Get, MyAgreement);
        ((string?)reacceptance["status"]).ShouldBe("PendingReacceptance");
        ((string?)reacceptance["accepted"]!["versionId"]).ShouldBe(v1);
        ((string?)reacceptance["pending"]!["versionId"], (int)reacceptance["pending"]!["versionNumber"]!).ShouldBe((v2, 2));
        var (old, oldProblem, _) = await SendAsync(worker, HttpMethod.Post, AcceptMyAgreement, Answer(v1, hash));
        old.ShouldBe(HttpStatusCode.Conflict, oldProblem.ToJsonString());
        ((string?)oldProblem["code"]).ShouldBe("InvalidStateTransition");
        (await DownloadAsync(worker, v1)).Status.ShouldBe(HttpStatusCode.OK);
        (await DownloadAsync(worker, v2)).Status.ShouldBe(HttpStatusCode.OK);

        // The agreement of another employer of the same tenant is not theirs (SEC-003): its version, with its exact hash, is not found to answer or to
        // download, and nothing enters the chain of the worker.
        var otherEmployer = await EmployerAsync(admin, "XYZ010101AAA");
        var (_, foreign, foreignEtag) = await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(otherEmployer, AgreementDrafts.Complete()));
        var (_, foreignPublished, _) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{(string)foreign["id"]!}/publish", Substantial(true), ifMatch: foreignEtag);
        var foreignVersion = (string)foreignPublished["versions"]![0]!["id"]!;
        var foreignHash = (string)foreignPublished["versions"]![0]!["contentSha256"]!;
        (await SendAsync(worker, HttpMethod.Post, AcceptMyAgreement, Answer(foreignVersion, foreignHash))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(worker, HttpMethod.Post, DeclineMyAgreement, Answer(foreignVersion, foreignHash))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await DownloadAsync(worker, foreignVersion)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await LedgerEntriesAsync(identity.Database, employee)).Count.ShouldBe(2, "no act on the agreement of another employer enters their chain");

        // The agreement is of its tenant: a worker of tenant B has none, and the versions of tenant A are not found for them.
        var (_, _, otherClient) = await WorkerInAsync(identity, api, TestDatabase.TenantB.Value);
        using var otherWorker = otherClient;
        var (_, elsewhere, _) = await SendAsync(otherWorker, HttpMethod.Get, MyAgreement);
        ((string?)elsewhere["status"]).ShouldBe("WithoutAgreement");
        elsewhere["agreementId"].ShouldBeNull();
        (await DownloadAsync(otherWorker, v1)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(otherWorker, HttpMethod.Post, AcceptMyAgreement, Answer(v2, hash))).Status.ShouldBe(HttpStatusCode.NotFound);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject Answer(string versionId, string contentSha256) => new() { ["versionId"] = versionId, ["contentSha256"] = contentSha256 };

    /// <summary>A person hired in the tenant (a relation in force since 2000) with the role of worker, with their token for that tenant.</summary>
    private protected static async Task<(Guid User, Guid Employee, HttpClient Client)> WorkerInAsync(IdentityServer identity, ApiServer api, Guid tenant)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, tenant);
        var employee = await ApiServer.HireAsync(identity.Database, tenant, user);
        await ApiServer.GrantAsync(identity.Database, tenant, user, Roles.Employee.Code, "Self");
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = tenant.ToString() });
        return (user, employee, api.CreateClient(tokens.AccessToken!));
    }

    private protected static async Task<string> EmployerOfAsync(TestDatabase database, Guid employee)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EmployerId FROM org.Employment WHERE EmployeeId = @employee;";
        command.Parameters.Add(new SqlParameter("@employee", employee));
        return ((Guid)(await command.ExecuteScalarAsync(Token))!).ToString("D");
    }

    /// <summary>An answer as it comes through the gateway, with the address of the worker and the given <c>Idempotency-Key</c>.</summary>
    private protected static async Task<(HttpStatusCode Status, JsonObject Body)> AnswerThroughGatewayAsync(HttpClient client, string path, JsonObject body, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", $"{GatewayAddress}, 10.40.0.5");
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    private protected static async Task<(HttpStatusCode Status, string? ContentType, string Text, string? Digest, string? Disposition)> DownloadAsync(HttpClient client, string version)
    {
        using var response = await client.GetAsync($"{MyAgreement}/versions/{version}/document", Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        var digest = response.Headers.TryGetValues("Repr-Digest", out var values) ? string.Join(",", values) : null;
        return (response.StatusCode, response.Content.Headers.ContentType?.MediaType, text, digest, response.Content.Headers.ContentDisposition?.ToString());
    }

    private protected sealed record AcceptanceRow(
        string Action, string Channel, byte[] ContentSha256, byte[]? IpCommitment, Guid? DeviceId, DateTime? ReauthAtUtc, long LedgerSeq, Guid ActorUserId, string ActorKind);

    private protected static async Task<AcceptanceRow> AcceptanceRowAsync(TestDatabase database, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Action, Channel, ContentSha256, IpCommitment, DeviceId, ReauthAtUtc, LedgerSeq, ActorUserId, ActorKind
            FROM compl.AgreementAcceptance WHERE Id = @id;
            """;
        command.Parameters.Add(new SqlParameter("@id", id));
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue();
        return new AcceptanceRow(
            reader.GetString(0),
            reader.GetString(1),
            (byte[])reader[2],
            reader.IsDBNull(3) ? null : (byte[])reader[3],
            reader.IsDBNull(4) ? null : reader.GetGuid(4),
            reader.IsDBNull(5) ? null : reader.GetDateTime(5),
            reader.GetInt64(6),
            reader.GetGuid(7),
            reader.GetString(8));
    }

    /// <summary>The address and the salt kept beside an entry of the audit log, read as the owner of the database in tenant A.</summary>
    private protected static async Task<(byte[] Address, byte[] Salt)?> AuditNetworkAsync(TestDatabase database, long auditEntryId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT IpAddress, IpSalt FROM compl.AuditEntryNetwork WHERE AuditEntryId = @id;";
        command.Parameters.Add(new SqlParameter("@id", auditEntryId));
        await using var reader = await command.ExecuteReaderAsync(Token);
        return await reader.ReadAsync(Token) ? ((byte[])reader[0], (byte[])reader[1]) : null;
    }

    private protected static async Task<List<(long Seq, string EntryType, Guid SourceId, string Canonical)>> LedgerEntriesAsync(TestDatabase database, Guid employee)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Seq, EntryType, SourceId, CanonicalBytes FROM integ.LedgerEntry WHERE EmployeeId = @employee ORDER BY Seq;";
        command.Parameters.Add(new SqlParameter("@employee", employee));
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(long, string, Guid, string)> entries = [];
        while (await reader.ReadAsync(Token))
        {
            entries.Add((reader.GetInt64(0), reader.GetString(1), reader.GetGuid(2), Encoding.UTF8.GetString((byte[])reader[3])));
        }

        return entries;
    }

    private protected static async Task<List<string>> AgreementAcceptedMessagesAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT PayloadJson FROM outbox.OutboxMessage WHERE Type = 'AgreementAcceptedV1' ORDER BY Id;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<string> payloads = [];
        while (await reader.ReadAsync(Token))
        {
            payloads.Add(reader.GetString(0));
        }

        return payloads;
    }
}
