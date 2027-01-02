using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The privacy notices of an employer (RF-ADM-014, PRV-004, PRV-036, BLK-F1-020 part 20e): the administrator starts from the generated full and simplified
/// notices, writes the parts the server cannot fill, and publishes each kind only with a data contact and, the full one, with the six sections of art. 15;
/// each publication fixes the exact text with its hash and supersedes the version in force of its kind; only the administrator reaches it, and only in its
/// tenant; the audit log keeps the contact as a digest.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string PrivacyNotices = "/api/v1/privacy-notices";

    private protected const string NoticeContact = "Oficina de datos personales, datos@empresa.example";
}

public sealed partial class StructureEndpointsPrivacyNoticesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_014_an_administrator_publishes_the_privacy_notices_of_an_employer_only_with_the_data_contact_and_the_sections_of_art_15()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var employer = await EmployerAsync(admin, "CPR990101AB1");

        // Only the administrator (Agreement.Manage).
        (await SendAsync(hr, HttpMethod.Get, PrivacyNotices)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Post, PrivacyNotices, new JsonObject { ["employerId"] = employer })).Status.ShouldBe(HttpStatusCode.Forbidden);

        // The shape: the employer is required, a blank contact and a variable a notice does not have are refused, and the employer must be of the tenant.
        var (invalid, problem, _) = await SendAsync(
            admin, HttpMethod.Post, PrivacyNotices, new JsonObject { ["dataContact"] = "   ", ["fullDraftMarkdown"] = "Texto {inexistente}" });
        invalid.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        problem["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["dataContact", "employerId", "fullDraftMarkdown"]);
        ((string)problem["errors"]!["fullDraftMarkdown"]![0]!).ShouldContain("{inexistente}");
        (await SendAsync(admin, HttpMethod.Post, PrivacyNotices, new JsonObject { ["employerId"] = Guid.NewGuid().ToString() })).Status.ShouldBe(HttpStatusCode.NotFound);

        // Without drafts, the server writes the generated ones (PRV-004): the full one with the six sections, both naming the data contact.
        var (created, notice, etag) = await SendAsync(admin, HttpMethod.Post, PrivacyNotices, new JsonObject { ["employerId"] = employer });
        created.ShouldBe(HttpStatusCode.Created, notice.ToJsonString());
        etag.ShouldNotBeNull();
        var id = (string)notice["id"]!;
        ((string?)notice["dataContact"]).ShouldBeNull();
        notice["versions"]!.AsArray().ShouldBeEmpty();
        notice["fullDraftSections"]!.AsArray().ShouldAllBe(static section => (bool)section!["present"]!);
        ((string)notice["fullDraftMarkdown"]!).ShouldContain("{contacto_de_datos}");
        ((string)notice["simplifiedDraftMarkdown"]!).ShouldContain("{contacto_de_datos}");
        ((string?)notice["fullDraftSha256"]).ShouldBe(Sha256((string)notice["fullDraftMarkdown"]!));
        var variables = notice["variables"]!.AsArray().ToDictionary(static variable => (string)variable!["key"]!, static variable => (bool)variable!["available"]!);
        (variables["razon_social"], variables["contacto_de_datos"]).ShouldBe((true, true));
        (variables["domicilio_responsable"], variables["datos_por_metodo"], variables["retencion_foto_dias"], variables["subencargados"]).ShouldBe((false, false, false, false));
        var (duplicate, duplicateBody, _) = await SendAsync(admin, HttpMethod.Post, PrivacyNotices, new JsonObject { ["employerId"] = employer });
        duplicate.ShouldBe(HttpStatusCode.Conflict, duplicateBody.ToJsonString());
        ((string?)duplicateBody["code"]).ShouldBe("DuplicatePrivacyNotice");

        // Publishing needs the If-Match of what was read and a known kind, and no notice is published without a data contact (PRV-036).
        var publish = $"{PrivacyNotices}/{id}/publish";
        (await SendAsync(admin, HttpMethod.Post, publish, Kind("Full"))).Status.ShouldBe(HttpStatusCode.PreconditionRequired);
        var (unknownKind, unknownKindBody, _) = await SendAsync(admin, HttpMethod.Post, publish, Kind("Short"), ifMatch: etag);
        unknownKind.ShouldBe(HttpStatusCode.BadRequest, unknownKindBody.ToJsonString());
        unknownKindBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["kind"]);
        var (noContact, noContactBody, _) = await SendAsync(admin, HttpMethod.Post, publish, Kind("Full"), ifMatch: etag);
        noContact.ShouldBe(HttpStatusCode.UnprocessableEntity, noContactBody.ToJsonString());
        ((string?)noContactBody["code"]).ShouldBe("DataContactMissing");

        // With the contact, the generated text still has the parts without a source: saved, but not published.
        var item = $"{PrivacyNotices}/{id}";
        var generatedFull = (string)notice["fullDraftMarkdown"]!;
        var generatedSimplified = (string)notice["simplifiedDraftMarkdown"]!;
        var (saved, savedBody, savedEtag) = await SendAsync(admin, HttpMethod.Put, item, Edit($"  {NoticeContact} ", generatedFull, generatedSimplified), ifMatch: etag);
        saved.ShouldBe(HttpStatusCode.OK, savedBody.ToJsonString());
        ((string?)savedBody["dataContact"]).ShouldBe(NoticeContact, "trimmed");
        savedEtag.ShouldNotBe(etag);
        (await SendAsync(admin, HttpMethod.Put, item, Edit(NoticeContact, generatedFull, null), ifMatch: etag)).Status.ShouldBe(HttpStatusCode.PreconditionFailed, "stale");
        var (unfillable, unfillableBody, _) = await SendAsync(admin, HttpMethod.Post, publish, Kind("Full"), ifMatch: savedEtag);
        unfillable.ShouldBe(HttpStatusCode.UnprocessableEntity, unfillableBody.ToJsonString());
        ((string?)unfillableBody["code"]).ShouldBe("TemplateVariableUnavailable");
        ((string)unfillableBody["detail"]!).ShouldContain("{datos_por_metodo}");

        // A full draft without the section of the transfers is refused by name.
        var (_, _, partialEtag) = await SendAsync(
            admin, HttpMethod.Put, item, Edit(NoticeContact, PrivacyNoticeDrafts.FullWithout(["transferencias"]), PrivacyNoticeDrafts.Simplified()), ifMatch: savedEtag);
        var (unfinished, unfinishedBody, _) = await SendAsync(admin, HttpMethod.Post, publish, Kind("Full"), ifMatch: partialEtag);
        unfinished.ShouldBe(HttpStatusCode.UnprocessableEntity, unfinishedBody.ToJsonString());
        ((string?)unfinishedBody["code"]).ShouldBe("PrivacyNoticeSectionsMissing");
        ((string)unfinishedBody["detail"]!).ShouldContain("Transferencias de datos");

        // The full version 1: the legal name and the contact are filled in once, the text is fixed with its hash, and the draft of that kind becomes it.
        var full = PrivacyNoticeDrafts.Full();
        var (_, _, readyEtag) = await SendAsync(admin, HttpMethod.Put, item, Edit(NoticeContact, full, PrivacyNoticeDrafts.Simplified()), ifMatch: partialEtag);
        var (published, afterFull, fullEtag) = await SendAsync(admin, HttpMethod.Post, publish, Kind("Full"), ifMatch: readyEtag);
        published.ShouldBe(HttpStatusCode.OK, afterFull.ToJsonString());
        afterFull["fullDraftMarkdown"].ShouldBeNull("the draft became the version");
        afterFull["simplifiedDraftMarkdown"].ShouldNotBeNull("each kind is published on its own");
        var v1 = afterFull["versions"]!.AsArray().Single()!;
        ((string?)v1["kind"], (int)v1["versionNumber"]!, (string?)v1["status"], (bool)v1["isSubstantial"]!).ShouldBe(("Full", 1, "Published", true));
        var v1Id = (string)v1["id"]!;
        var (_, v1Text, _) = await SendAsync(admin, HttpMethod.Get, $"{item}/versions/{v1Id}");
        var content = (string)v1Text["contentMarkdown"]!;
        content.ShouldBe(full.Replace("{razon_social}", "Razón social CPR990101AB1", StringComparison.Ordinal).Replace("{contacto_de_datos}", NoticeContact, StringComparison.Ordinal));
        ((string?)v1Text["contentSha256"]).ShouldBe(Sha256(content));
        ((string?)v1["contentSha256"]).ShouldBe(Sha256(content));
        v1Text["sections"]!.AsArray().Count.ShouldBe(6);
        var (nothing, nothingBody, _) = await SendAsync(admin, HttpMethod.Post, publish, Kind("Full"), ifMatch: fullEtag);
        nothing.ShouldBe(HttpStatusCode.Conflict, nothingBody.ToJsonString());
        ((string?)nothingBody["code"]).ShouldBe("InvalidStateTransition");

        // The simplified version 1 has its own numbering and needs no sections.
        var (simplified, afterSimplified, simplifiedEtag) = await SendAsync(admin, HttpMethod.Post, publish, Kind("Simplified"), ifMatch: fullEtag);
        simplified.ShouldBe(HttpStatusCode.OK, afterSimplified.ToJsonString());
        afterSimplified["versions"]!.AsArray().Select(static version => ((string?)version!["kind"], (int)version["versionNumber"]!, (string?)version["status"]))
            .ShouldBe([("Simplified", 1, "Published"), ("Full", 1, "Published")], ignoreOrder: true);

        // The full version 2: the administrator must say whether the change is substantial; publishing it supersedes the full version 1 only.
        var (_, _, secondDraftEtag) = await SendAsync(
            admin, HttpMethod.Put, item, Edit(NoticeContact, PrivacyNoticeDrafts.Full("Versión con un ajuste menor.\n"), null), ifMatch: simplifiedEtag);
        var (unanswered, unansweredBody, _) = await SendAsync(admin, HttpMethod.Post, publish, Kind("Full"), ifMatch: secondDraftEtag);
        unanswered.ShouldBe(HttpStatusCode.BadRequest, unansweredBody.ToJsonString());
        unansweredBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["isSubstantial"]);
        var (republished, afterSecond, _) = await SendAsync(admin, HttpMethod.Post, publish, Kind("Full", substantial: false), ifMatch: secondDraftEtag);
        republished.ShouldBe(HttpStatusCode.OK, afterSecond.ToJsonString());
        afterSecond["versions"]!.AsArray().Select(static version => ((string?)version!["kind"], (int)version["versionNumber"]!, (string?)version["status"], (bool)version["isSubstantial"]!))
            .ShouldBe([("Full", 2, "Published", false), ("Simplified", 1, "Published", true), ("Full", 1, "Superseded", true)], ignoreOrder: true);
        var (_, v1Again, _) = await SendAsync(admin, HttpMethod.Get, $"{item}/versions/{v1Id}");
        ((string?)v1Again["contentMarkdown"]).ShouldBe(content, "a superseded version keeps its text");

        // The list, by employer, with the version in force of each kind; an employer of no one is not found.
        var (listed, list, _) = await SendAsync(admin, HttpMethod.Get, $"{PrivacyNotices}?employerId={employer}");
        listed.ShouldBe(HttpStatusCode.OK, list.ToJsonString());
        var summary = list["items"]!.AsArray().Single()!;
        ((string?)summary["id"], (bool)summary["hasDataContact"]!, (bool)summary["hasFullDraft"]!, (bool)summary["hasSimplifiedDraft"]!).ShouldBe((id, true, false, false));
        ((int)summary["fullInForce"]!["versionNumber"]!, (int)summary["simplifiedInForce"]!["versionNumber"]!).ShouldBe((2, 1));
        (await SendAsync(admin, HttpMethod.Get, $"{PrivacyNotices}?employerId={Guid.NewGuid()}")).Status.ShouldBe(HttpStatusCode.NotFound);

        // The audit log keeps each act with the hashes and the contact as a digest, never the text nor the contact in clear.
        var entries = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.EntityType is "PrivacyNotice" or "PrivacyNoticeVersion").ToList();
        entries.Select(static entry => entry.Action).ShouldBe(
            ["PrivacyNoticeCreated", "PrivacyNoticeSaved", "PrivacyNoticeSaved", "PrivacyNoticeSaved", "PrivacyNoticeVersionPublished", "PrivacyNoticeVersionPublished",
             "PrivacyNoticeSaved", "PrivacyNoticeVersionPublished"]);
        entries.ShouldAllBe(entry => entry.ChangesJson == null || (!entry.ChangesJson.Contains("Texto del aviso") && !entry.ChangesJson.Contains("datos@empresa")));
        entries[1].ChangesJson.ShouldNotBeNull().ShouldContain("dataContact");

        // Another tenant does not see it.
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        (await SendAsync(otherAdmin, HttpMethod.Get, item)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(otherAdmin, HttpMethod.Get, $"{item}/versions/{v1Id}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(otherAdmin, HttpMethod.Put, item, Edit(NoticeContact, null, null), ifMatch: etag)).Status.ShouldBe(HttpStatusCode.NotFound);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject Kind(string kind, bool? substantial = null) => new() { ["kind"] = kind, ["isSubstantial"] = substantial };

    private protected static JsonObject Edit(string? contact, string? full, string? simplified) => new()
    {
        ["dataContact"] = contact,
        ["fullDraftMarkdown"] = full,
        ["simplifiedDraftMarkdown"] = simplified,
    };
}
