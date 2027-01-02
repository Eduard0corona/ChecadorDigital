using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The agreement of the electronic record of an employer (RF-ADM-013, RN-189, NRM-015, BLK-F1-020 part 20d): the administrator writes a draft, publishes
/// it only with every mandatory section and with variables the server can fill, and each publication fixes the exact text with its hash, supersedes the
/// version in force and announces itself with ids only; the version in force can be retired; only the administrator reaches it, and only in its tenant.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Agreements = "/api/v1/agreements";
}

public sealed partial class StructureEndpointsAgreementsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_013_an_administrator_publishes_the_agreement_of_an_employer_only_with_the_sections_of_nrm_015_and_each_version_fixes_its_text()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var employer = await EmployerAsync(admin, "CPR990101AB1");

        // Only the administrator (Agreement.Manage).
        (await SendAsync(hr, HttpMethod.Get, Agreements)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Post, Agreements, AgreementDraft(employer, AgreementDrafts.Complete()))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // The shape: the employer and the title are required, a variable the agreement does not have is refused, and the employer must be of the tenant.
        var (incomplete, problem, _) = await SendAsync(admin, HttpMethod.Post, Agreements, new JsonObject { ["draftMarkdown"] = "Texto {inexistente}" });
        incomplete.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        problem["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["draftMarkdown", "employerId", "title"]);
        ((string)problem["errors"]!["draftMarkdown"]![0]!).ShouldContain("{inexistente}");
        (await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(Guid.NewGuid().ToString(), null))).Status.ShouldBe(HttpStatusCode.NotFound);

        // A first draft without the section of the probative effects nor of the periodic confirmation.
        var partial = AgreementDrafts.Without(["efectos-probatorios", "confirmacion-periodica"], "Firmado por {razon_social}.\n");
        var (created, agreement, etag) = await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(employer, partial));
        created.ShouldBe(HttpStatusCode.Created, agreement.ToJsonString());
        etag.ShouldNotBeNull();
        var id = (string)agreement["id"]!;
        ((string?)agreement["draftSha256"]).ShouldBe(Sha256(partial));
        agreement["versions"]!.AsArray().ShouldBeEmpty();
        agreement["draftSections"]!.AsArray().Where(static section => !(bool)section!["present"]!).Select(static section => (string)section!["key"]!)
            .ShouldBe(["efectos-probatorios", "confirmacion-periodica"]);
        var variables = agreement["variables"]!.AsArray().ToDictionary(static variable => (string)variable!["key"]!, static variable => (bool)variable!["available"]!);
        variables["razon_social"].ShouldBeTrue();
        variables["plazo_respuesta_correcciones"].ShouldBeFalse("its policy is not per employer");
        var (duplicate, duplicateBody, _) = await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(employer, null));
        duplicate.ShouldBe(HttpStatusCode.Conflict, duplicateBody.ToJsonString());
        ((string?)duplicateBody["code"]).ShouldBe("DuplicateAgreement");

        // Publishing needs the If-Match of what was read, and every section of NRM-015.
        var publish = $"{Agreements}/{id}/publish";
        (await SendAsync(admin, HttpMethod.Post, publish, Substantial(true))).Status.ShouldBe(HttpStatusCode.PreconditionRequired);
        (await SendAsync(admin, HttpMethod.Post, publish, Substantial(true), ifMatch: "\"AAAAAAAAAAA\"")).Status.ShouldBe(HttpStatusCode.PreconditionFailed);
        var (unfinished, unfinishedBody, _) = await SendAsync(admin, HttpMethod.Post, publish, Substantial(true), ifMatch: etag);
        unfinished.ShouldBe(HttpStatusCode.UnprocessableEntity, unfinishedBody.ToJsonString());
        ((string?)unfinishedBody["code"]).ShouldBe("AgreementSectionsMissing");
        ((string)unfinishedBody["detail"]!).ShouldContain("Efectos probatorios");

        // A complete draft that inserts a variable without a source is saved, but not published.
        var drafts = $"{Agreements}/{id}/versions";
        var (saved, savedBody, savedEtag) = await SendAsync(
            admin, HttpMethod.Post, drafts, DraftEdit(AgreementDrafts.Complete("Plazo: {plazo_respuesta_correcciones} días.\n")), ifMatch: etag);
        saved.ShouldBe(HttpStatusCode.OK, savedBody.ToJsonString());
        savedEtag.ShouldNotBe(etag);
        (await SendAsync(admin, HttpMethod.Post, drafts, DraftEdit(AgreementDrafts.Complete()), ifMatch: etag)).Status.ShouldBe(HttpStatusCode.PreconditionFailed, "stale");
        var (unfillable, unfillableBody, _) = await SendAsync(admin, HttpMethod.Post, publish, Substantial(true), ifMatch: savedEtag);
        unfillable.ShouldBe(HttpStatusCode.UnprocessableEntity, unfillableBody.ToJsonString());
        ((string?)unfillableBody["code"]).ShouldBe("TemplateVariableUnavailable");
        ((string)unfillableBody["detail"]!).ShouldContain("{plazo_respuesta_correcciones}");

        // The first version: the legal name of the employer is filled in once, the text is fixed with its hash, and it is substantial whatever was said.
        var first = AgreementDrafts.Complete("Firmado por {razon_social}.\n");
        var (_, _, readyEtag) = await SendAsync(admin, HttpMethod.Post, drafts, DraftEdit(first), ifMatch: savedEtag);
        var (published, afterFirst, firstEtag) = await SendAsync(admin, HttpMethod.Post, publish, Substantial(false), ifMatch: readyEtag);
        published.ShouldBe(HttpStatusCode.OK, afterFirst.ToJsonString());
        afterFirst["draftMarkdown"].ShouldBeNull("the draft became the version");
        var v1 = afterFirst["versions"]!.AsArray().Single()!;
        ((int)v1["versionNumber"]!, (string?)v1["status"], (bool)v1["isSubstantial"]!).ShouldBe((1, "Published", true));
        var v1Id = (string)v1["id"]!;
        var (_, v1Text, _) = await SendAsync(admin, HttpMethod.Get, $"{Agreements}/{id}/versions/{v1Id}");
        var content = (string)v1Text["contentMarkdown"]!;
        content.ShouldBe(first.Replace("{razon_social}", "Razón social CPR990101AB1", StringComparison.Ordinal));
        ((string?)v1Text["contentSha256"]).ShouldBe(Sha256(content));
        ((string?)v1["contentSha256"]).ShouldBe(Sha256(content));
        v1Text["sections"]!.AsArray().Count.ShouldBe(9);
        var (nothing, nothingBody, _) = await SendAsync(admin, HttpMethod.Post, publish, Substantial(true), ifMatch: firstEtag);
        nothing.ShouldBe(HttpStatusCode.Conflict, nothingBody.ToJsonString());
        ((string?)nothingBody["code"]).ShouldBe("InvalidStateTransition");

        // The second version: the administrator must say whether the change is substantial; publishing it supersedes the first one.
        var (_, _, secondDraftEtag) = await SendAsync(admin, HttpMethod.Post, drafts, DraftEdit(AgreementDrafts.Complete("Versión con un ajuste menor.\n")), ifMatch: firstEtag);
        var (unanswered, unansweredBody, _) = await SendAsync(admin, HttpMethod.Post, publish, new JsonObject(), ifMatch: secondDraftEtag);
        unanswered.ShouldBe(HttpStatusCode.BadRequest, unansweredBody.ToJsonString());
        unansweredBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["isSubstantial"]);
        var (republished, afterSecond, secondEtag) = await SendAsync(admin, HttpMethod.Post, publish, Substantial(false), ifMatch: secondDraftEtag);
        republished.ShouldBe(HttpStatusCode.OK, afterSecond.ToJsonString());
        afterSecond["versions"]!.AsArray().Select(static version => ((int)version!["versionNumber"]!, (string?)version["status"], (bool)version["isSubstantial"]!))
            .ShouldBe([(2, "Published", false), (1, "Superseded", true)]);
        var (_, v1Again, _) = await SendAsync(admin, HttpMethod.Get, $"{Agreements}/{id}/versions/{v1Id}");
        ((string?)v1Again["contentMarkdown"]).ShouldBe(content, "a superseded version keeps its text");

        // The list, by employer; an employer of no one is not found.
        var (listed, list, _) = await SendAsync(admin, HttpMethod.Get, $"{Agreements}?employerId={employer}");
        listed.ShouldBe(HttpStatusCode.OK, list.ToJsonString());
        var item = list["items"]!.AsArray().Single()!;
        ((string?)item["id"], (bool)item["hasDraft"]!, (int)item["versionInForce"]!["versionNumber"]!).ShouldBe((id, false, 2));
        (await SendAsync(admin, HttpMethod.Get, $"{Agreements}?employerId={Guid.NewGuid()}")).Status.ShouldBe(HttpStatusCode.NotFound);

        // Retiring the version in force leaves the agreement without one, once.
        var retire = $"{Agreements}/{id}/retire";
        var (retired, afterRetire, retiredEtag) = await SendAsync(admin, HttpMethod.Post, retire, ifMatch: secondEtag);
        retired.ShouldBe(HttpStatusCode.OK, afterRetire.ToJsonString());
        afterRetire["versions"]!.AsArray().Select(static version => (string?)version!["status"]).ShouldBe(["Retired", "Superseded"]);
        (await SendAsync(admin, HttpMethod.Get, Agreements)).Body["items"]!.AsArray().Single()!["versionInForce"].ShouldBeNull();
        (await SendAsync(admin, HttpMethod.Post, retire, ifMatch: retiredEtag)).Body["code"]!.GetValue<string>().ShouldBe("InvalidStateTransition");

        // The audit log keeps each act with the hashes, never the text; each publication went to the outbox with ids only.
        var entries = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.EntityType is "TimeRecordingAgreement" or "TimeRecordingAgreementVersion").ToList();
        entries.Select(static entry => entry.Action).ShouldBe(
            ["AgreementCreated", "AgreementDraftSaved", "AgreementDraftSaved", "AgreementVersionPublished", "AgreementDraftSaved", "AgreementVersionPublished",
             "AgreementVersionRetired"]);
        entries.ShouldAllBe(entry => entry.ChangesJson == null || !entry.ChangesJson.Contains("Texto acordado"));
        var payloads = await PublishedAgreementVersionsAsync(identity.Database);
        payloads.Count.ShouldBe(2);
        payloads[0].Select(static pair => pair.Key).Order(StringComparer.Ordinal).ShouldBe(["agreementId", "agreementVersionId", "employerId", "isSubstantial", "versionNumber"]);
        ((string?)payloads[0]["agreementVersionId"], (string?)payloads[0]["employerId"], (bool)payloads[0]["isSubstantial"]!).ShouldBe((v1Id, employer, true));
        ((int)payloads[1]["versionNumber"]!, (bool)payloads[1]["isSubstantial"]!).ShouldBe((2, false));

        // Another tenant does not see it.
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        (await SendAsync(otherAdmin, HttpMethod.Get, $"{Agreements}/{id}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(otherAdmin, HttpMethod.Get, $"{Agreements}/{id}/versions/{v1Id}")).Status.ShouldBe(HttpStatusCode.NotFound);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject AgreementDraft(string employer, string? draft) => new()
    {
        ["employerId"] = employer,
        ["title"] = "  Convenio de registro electrónico ",
        ["draftMarkdown"] = draft,
    };

    private protected static JsonObject DraftEdit(string draft) => new() { ["title"] = "Convenio de registro electrónico", ["draftMarkdown"] = draft };

    private protected static JsonObject Substantial(bool value) => new() { ["isSubstantial"] = value };

    private protected static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The payloads of <c>AgreementVersionPublishedV1</c> in the outbox, in the order they were written.</summary>
    private protected static async Task<List<JsonObject>> PublishedAgreementVersionsAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT o.PayloadJson FROM outbox.OutboxMessage AS o WHERE o.Type = 'AgreementVersionPublishedV1' ORDER BY o.Id;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<JsonObject> payloads = [];
        while (await reader.ReadAsync(Token))
        {
            payloads.Add(JsonNode.Parse(reader.GetString(0))!.AsObject());
        }

        return payloads;
    }
}
