using System.Buffers.Text;
using System.Net;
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
/// The acceptance that HR registers on paper, by the CCT or by the RIT (RN-189, RN-161, BLK-F1-020 part 20g): only for a worker within its reach with a
/// relation in force at the employer of the agreement, only the version pending for them and with the hash of its exact text; with the same evidence as an
/// act of the person (who registered, the trusted time, the IP committed with the salt of the audit entry), and nothing of its reference in the chain.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string PaperReference = "Papel firmado, expediente E-001 del archivo de RH";
}

public sealed partial class StructureEndpointsAgreementAcceptancesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RN_189_HR_registers_the_acceptance_of_the_pending_version_with_the_evidence_of_an_act_of_the_person_and_its_reference_out_of_the_chain()
    {
        await using var identity = await IdentityServer.StartAsync(sql);

        // Behind the gateway, as in production: the address of the person of HR who registers comes in X-Forwarded-For and reaches the act and its audit entry.
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton(Gateway)));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        var (employer, site) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (otherSite, _) = await WorkSiteAsync(admin, "CDMX-02", employer);
        var (otherEmployer, otherEmployerSite) = await StructureAsync(admin, "OTR990101AB1", "MTY-01");
        var first = await HiredAsync(hr, Worker("E-001", employer, site, email: "uno@example.com"));
        var second = await HiredAsync(hr, Worker("E-002", employer, otherSite, email: "dos@example.com"));
        var foreign = await HiredAsync(hr, Worker("X-001", otherEmployer, otherEmployerSite, email: "otra@example.com"));
        var (_, agreement, etag) = await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(employer, AgreementDrafts.Complete()));
        var id = (string)agreement["id"]!;
        var (_, afterV1, _) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/publish", Substantial(true), ifMatch: etag);
        var v1 = (string)afterV1["versions"]![0]!["id"]!;
        var hash = (string)afterV1["versions"]![0]!["contentSha256"]!;
        var path = AcceptancesOf(first);

        // What is registered: the version, a channel of HR, a reference in one line and the hash of the text; the app and the web are for the person.
        var (invalid, problem, _) = await SendAsync(hr, HttpMethod.Post, path, new JsonObject());
        invalid.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ValidationFailed");
        problem["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal)
            .ShouldBe(["channel", "contentSha256", "externalReference", "versionId"]);
        var (web, webProblem, _) = await SendAsync(hr, HttpMethod.Post, path, Registration(v1, "Web", PaperReference, hash));
        web.ShouldBe(HttpStatusCode.BadRequest, webProblem.ToJsonString());
        webProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["channel"]);
        var (lines, linesProblem, _) = await SendAsync(hr, HttpMethod.Post, path, Registration(v1, "Paper", "Papel firmado\nexpediente 3", hash));
        lines.ShouldBe(HttpStatusCode.BadRequest, linesProblem.ToJsonString());
        linesProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["externalReference"]);

        // Who may: HR and the administrator; the auditor and payroll read the progress but do not register acceptances.
        (await SendAsync(auditor, HttpMethod.Post, path, Registration(v1, "Paper", PaperReference, hash))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(payroll, HttpMethod.Post, path, Registration(v1, "Paper", PaperReference, hash))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // A worker who does not exist or is out of reach, or a version that does not exist, is not found; a worker of another employer has no relation
        // in force with the employer of the agreement.
        (await SendAsync(hr, HttpMethod.Post, AcceptancesOf(Guid.NewGuid().ToString()), Registration(v1, "Paper", PaperReference, hash)))
            .Status.ShouldBe(HttpStatusCode.NotFound);
        using var siteHr = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(otherSite));
        (await SendAsync(siteHr, HttpMethod.Post, path, Registration(v1, "Paper", PaperReference, hash))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Post, path, Registration(Guid.NewGuid().ToString(), "Paper", PaperReference, hash))).Status.ShouldBe(HttpStatusCode.NotFound);
        var (unrelated, unrelatedProblem, _) = await SendAsync(hr, HttpMethod.Post, AcceptancesOf(foreign), Registration(v1, "Paper", PaperReference, hash));
        unrelated.ShouldBe(HttpStatusCode.Conflict, unrelatedProblem.ToJsonString());
        ((string?)unrelatedProblem["code"]).ShouldBe("InvalidStateTransition");

        // What the paper carries must be the exact text of the version.
        var (stale, staleProblem, _) = await SendAsync(hr, HttpMethod.Post, path, Registration(v1, "Paper", PaperReference, new string('0', 64)));
        stale.ShouldBe(HttpStatusCode.Conflict, staleProblem.ToJsonString());
        ((string?)staleProblem["code"]).ShouldBe("AgreementContentMismatch");

        // HR registers the signed paper through the gateway (201, without Location); the same Idempotency-Key answers the same act, and nothing is pending.
        var key = Guid.NewGuid().ToString();
        var (recorded, act) = await AnswerThroughGatewayAsync(hr, path, Registration(v1, "Paper", $"  {PaperReference} ", hash.ToUpperInvariant()), key);
        recorded.ShouldBe(HttpStatusCode.Created, act.ToJsonString());
        ((string?)act["action"], (string?)act["channel"], (string?)act["status"], (string?)act["versionId"], (int)act["versionNumber"]!)
            .ShouldBe(("Accepted", "Paper", "Accepted", v1, 1));
        var acceptanceId = (string)act["acceptanceId"]!;
        var (replayed, replay) = await AnswerThroughGatewayAsync(hr, path, Registration(v1, "Paper", $"  {PaperReference} ", hash.ToUpperInvariant()), key);
        replayed.ShouldBe(HttpStatusCode.Created, replay.ToJsonString());
        ((string?)replay["acceptanceId"]).ShouldBe(acceptanceId);
        var (nothing, nothingProblem, _) = await SendAsync(admin, HttpMethod.Post, path, Registration(v1, "Cct", "Cláusula 12 del contrato colectivo", hash));
        nothing.ShouldBe(HttpStatusCode.Conflict, nothingProblem.ToJsonString());
        ((string?)nothingProblem["code"]).ShouldBe("InvalidStateTransition");

        // HR of a work site registers the clause of the CCT for a worker of its site.
        var (byClause, clauseAct, _) = await SendAsync(siteHr, HttpMethod.Post, AcceptancesOf(second), Registration(v1, "Cct", "Cláusula 12 del contrato colectivo", hash));
        byClause.ShouldBe(HttpStatusCode.Created, clauseAct.ToJsonString());
        ((string?)clauseAct["channel"], (string?)clauseAct["status"]).ShouldBe(("Cct", "Accepted"));

        // The evidence (RN-161): who registered it and when, the hash of the text, the channel and the reference trimmed as it was kept, the IP committed
        // with the salt that the audit entry keeps beside it; chained in the record of the worker without anything of the reference, not even its hash.
        var row = await AcceptanceRowAsync(identity.Database, Guid.Parse(acceptanceId));
        (row.Action, row.Channel, row.ActorKind).ShouldBe(("Accepted", "Paper", "User"));
        row.ContentSha256.ShouldBe(Convert.FromHexString(hash));
        row.DeviceId.ShouldBeNull();
        row.ReauthAtUtc.ShouldBeNull();
        (await EvidenceOfAsync(identity.Database, Guid.Parse(acceptanceId))).ShouldBe((PaperReference, null));
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.EntityType == "AgreementAcceptance").ToList();
        audited.Select(static entry => entry.Action).ShouldBe(["AgreementAcceptanceRecorded", "AgreementAcceptanceRecorded"]);
        var entry = audited[0];
        (entry.EntityId, entry.ActorUserId, entry.ActorRole).ShouldBe((acceptanceId, row.ActorUserId, Roles.HrGeneralist.Code));
        entry.ChangesJson.ShouldNotBeNull().ShouldNotContain(PaperReference, Case.Sensitive, "the reference is free text, so the audit keeps only its digest");
        var network = await AuditNetworkAsync(identity.Database, entry.Id);
        network.ShouldNotBeNull();
        var (address, salt) = network.Value;
        address.ShouldBe(IPAddress.Parse(GatewayAddress).GetAddressBytes());
        row.IpCommitment.ShouldBe(HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(GatewayAddress)));
        entry.IpCommitment.ShouldBe(row.IpCommitment);
        var ledger = await LedgerEntriesAsync(identity.Database, Guid.Parse(first));
        ledger.Select(static fact => fact.EntryType).ShouldBe(["AgreementAccepted"]);
        (ledger[0].SourceId, ledger[0].Seq).ShouldBe((Guid.Parse(acceptanceId), row.LedgerSeq));
        ledger[0].Canonical.ShouldContain("\"channel\":\"Paper\"");
        ledger[0].Canonical.ShouldContain("\"evidenceSha256\":null", Case.Sensitive, "the hash of the scanned paper, which waits for the attachments");
        ledger[0].Canonical.ShouldNotContain(PaperReference, Case.Sensitive, "the reference is free text and stays out of the chain");
        var referenceHash = SHA256.HashData(Encoding.UTF8.GetBytes(PaperReference));
        ledger[0].Canonical.ShouldNotContain(Base64Url.EncodeToString(referenceHash), Case.Sensitive, "its hash could be guessed from the chain");
        ledger[0].Canonical.ShouldNotContain(Convert.ToHexString(referenceHash), Case.Insensitive);

        // The standing of both follows in the same transaction, and so does the progress; one message per act for whoever consumes them.
        (await StandingRowsAsync(identity.Database)).Select(static row => (row.Employee, row.Status)).Order()
            .ShouldBe(new[] { (first, "Accepted"), (second, "Accepted") }.Order());
        var (_, progress, _) = await SendAsync(hr, HttpMethod.Get, $"{Agreements}/{id}/acceptance-progress");
        Standings(progress).ShouldBe([("E-001", "Accepted", 1, null), ("E-002", "Accepted", 1, null)]);
        var messages = await AgreementAcceptedMessagesAsync(identity.Database);
        messages.Count.ShouldBe(2);
        messages.ShouldAllBe(message => message.Contains(id));

        // The worker is of their tenant: HR of tenant B does not find them.
        using var otherHr = await PersonInAsync(identity, api, Roles.HrGeneralist, TestDatabase.TenantB.Value);
        (await SendAsync(otherHr, HttpMethod.Post, path, Registration(v1, "Paper", PaperReference, hash))).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RN_189_two_registrations_of_the_same_pending_version_at_once_record_one_act_and_one_entry_in_the_chain()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (employer, site) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var worker = await HiredAsync(hr, Worker("E-001", employer, site, email: "uno@example.com"));
        var (_, agreement, etag) = await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(employer, AgreementDrafts.Complete()));
        var id = (string)agreement["id"]!;
        var (_, published, _) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/publish", Substantial(true), ifMatch: etag);
        var v1 = (string)published["versions"]![0]!["id"]!;
        var hash = (string)published["versions"]![0]!["contentSha256"]!;
        var path = AcceptancesOf(worker);

        // HR registers the signed paper while the administrator registers the clause of the CCT, with two keys. A publication holds the row of the
        // agreement meanwhile, so both wait for the same lock; once it ends, the first registers the act and the second finds nothing pending.
        await using var holder = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = await holder.BeginTransactionAsync(Token);
        await using (var hold = holder.CreateCommand())
        {
            // The statement of the handler, whole: the key of the id is a nonclustered index, so only reading the row locks what the handler waits for.
            hold.Transaction = (SqlTransaction)transaction;
            hold.CommandText = "SELECT * FROM [compl].[TimeRecordingAgreement] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = @id;";
            hold.Parameters.Add(new SqlParameter("@id", Guid.Parse(id)));
            await using var held = await hold.ExecuteReaderAsync(Token);
            (await held.ReadAsync(Token)).ShouldBeTrue();
        }

        var both = Task.WhenAll(
            SendAsync(hr, HttpMethod.Post, path, Registration(v1, "Paper", PaperReference, hash)),
            SendAsync(admin, HttpMethod.Post, path, Registration(v1, "Cct", "Cláusula 12 del contrato colectivo", hash)));
        await Task.Delay(TimeSpan.FromMilliseconds(500), Token);
        both.IsCompleted.ShouldBeFalse("both wait for the row of the agreement");
        await transaction.RollbackAsync(Token);
        var answers = await both;

        answers.Select(static answer => answer.Status).Order().ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict]);
        ((string?)answers.Single(static answer => answer.Status == HttpStatusCode.Conflict).Body["code"]).ShouldBe("InvalidStateTransition");
        (await AcceptanceCountAsync(identity.Database, Guid.Parse(worker))).ShouldBe(1, "one act of the version, never two");
        (await LedgerEntriesAsync(identity.Database, Guid.Parse(worker))).Select(static fact => fact.EntryType).ShouldBe(["AgreementAccepted"]);
        (await StandingRowsAsync(identity.Database)).Select(static row => (row.Employee, row.Status)).ShouldBe([(worker, "Accepted")]);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static string AcceptancesOf(string employee) => $"{Employees}/{employee}/agreement-acceptances";

    /// <summary>The acts of a worker in <c>compl.AgreementAcceptance</c>, read as the owner of the database in tenant A.</summary>
    private protected static async Task<int> AcceptanceCountAsync(TestDatabase database, Guid employee)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM compl.AgreementAcceptance WHERE EmployeeId = @employee;";
        command.Parameters.Add(new SqlParameter("@employee", employee));
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private protected static JsonObject Registration(string versionId, string channel, string reference, string contentSha256) => new()
    {
        ["versionId"] = versionId,
        ["channel"] = channel,
        ["externalReference"] = reference,
        ["contentSha256"] = contentSha256,
    };

    /// <summary>The evidence of an act kept in its row: the reference in text and the scanned paper, read as the owner of the database in tenant A.</summary>
    private protected static async Task<(string? Reference, Guid? Attachment)> EvidenceOfAsync(TestDatabase database, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ExternalReference, EvidenceAttachmentId FROM compl.AgreementAcceptance WHERE Id = @id;";
        command.Parameters.Add(new SqlParameter("@id", id));
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue();
        return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetGuid(1));
    }
}
