using System.Buffers.Text;
using System.Net;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// TST-069 through the API (BLK-F1-020 part 20k; NRM-014, NRM-015, D15, RN-168, RN-189, PRV-034): the agreement without its procedure of corrections is
/// not published; the worker punches while it waits for their answer; their acceptance in the app chains <c>AgreementAccepted</c> with the hash of the
/// exact text, which they download as it was; and the acceptance on paper that HR registers keeps its channel, with its reference out of the chain and
/// the scan still to come (the <c>SUPUESTO</c> of the block: <c>compl.Attachment</c> arrives with BLK-F2-010). With the real clocks, as in production.
/// </summary>
public sealed partial class StructureEndpointsAgreementEndToEndTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    [Trait("TST", "TST-069")]
    public async Task TST_069_the_agreement_needs_its_corrections_and_its_acceptance_in_the_app_or_on_paper_chains_its_exact_text_without_holding_the_punch()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (_, ana, anaClient) = await WorkerInAsync(identity, api, TenantA);
        using var anaApp = anaClient;
        var anaEmployer = await EmployerOfAsync(identity.Database, ana);

        // NRM-015: a draft without the procedure of errors and omissions nor the validation of corrections is saved, but publishing it is blocked
        // with the sections that are missing, and nothing reaches the worker.
        var withoutCorrections = AgreementDrafts.Without(["errores-y-omisiones", "validacion-de-correcciones"]);
        var (created, agreement, etag) = await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(anaEmployer, withoutCorrections));
        created.ShouldBe(HttpStatusCode.Created, agreement.ToJsonString());
        var id = (string)agreement["id"]!;
        agreement["draftSections"]!.AsArray().Where(static section => !(bool)section!["present"]!).Select(static section => (string)section!["key"]!)
            .ShouldBe(["errores-y-omisiones", "validacion-de-correcciones"]);
        var (blocked, blockedProblem, _) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/publish", Substantial(true), ifMatch: etag);
        blocked.ShouldBe(HttpStatusCode.UnprocessableEntity, blockedProblem.ToJsonString());
        ((string?)blockedProblem["code"]).ShouldBe("AgreementSectionsMissing");
        ((string)blockedProblem["detail"]!).ShouldContain("Procedimiento ante errores u omisiones");
        ((string)blockedProblem["detail"]!).ShouldContain("Validación de correcciones");
        var (_, unpublished, _) = await SendAsync(anaApp, HttpMethod.Get, MyAgreement);
        ((string?)unpublished["status"]).ShouldBe("WithoutAgreement");
        unpublished["pending"].ShouldBeNull();

        // With both sections the same agreement is published as v1, which is pending for Ana.
        var (saved, savedBody, savedEtag) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/versions", DraftEdit(AgreementDrafts.Complete()), ifMatch: etag);
        saved.ShouldBe(HttpStatusCode.OK, savedBody.ToJsonString());
        var (published, afterV1, _) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/publish", Substantial(true), ifMatch: savedEtag);
        published.ShouldBe(HttpStatusCode.OK, afterV1.ToJsonString());
        var v1 = (string)afterV1["versions"]![0]!["id"]!;

        // D15 and RN-168: without an agreement accepted, Ana punches and the punch is recorded and chained as any other; her standing does not change.
        var (punched, punch) = await PunchPipelineTests.PostAsync(
            anaApp, PunchPipelineTests.Envelope(Guid.CreateVersion7(), "ClockIn", PunchPipelineTests.WallClock(SystemClock.Instance.GetCurrentInstant())));
        punched.ShouldBe(HttpStatusCode.Created, punch.ToJsonString());
        ((string?)punch["punch"]!["status"]).ShouldBe("Valid", "the default rule of remote work asks for no method, and no agreement is asked for");
        var (_, pending, _) = await SendAsync(anaApp, HttpMethod.Get, MyAgreement);
        ((string?)pending["status"], (string?)pending["pending"]!["versionId"]).ShouldBe(("WithoutAgreement", v1));
        pending["accepted"].ShouldBeNull();
        var text = (string)pending["pending"]!["contentMarkdown"]!;
        var hash = (string)pending["pending"]!["contentSha256"]!;
        hash.ShouldBe(Sha256(text), "what the worker reads is the exact text whose hash is the evidence");

        // In the app: Ana accepts the exact version she read, and her chain gets AgreementAccepted with the hash of that text after her punch.
        var (accepted, act, _) = await SendAsync(anaApp, HttpMethod.Post, AcceptMyAgreement, Answer(v1, hash));
        accepted.ShouldBe(HttpStatusCode.Created, act.ToJsonString());
        ((string?)act["action"], (string?)act["status"], (string?)act["versionId"]).ShouldBe(("Accepted", "Accepted", v1));
        var acceptance = Guid.Parse((string)act["acceptanceId"]!);
        var ledger = await LedgerEntriesAsync(identity.Database, ana);
        ledger.Select(static fact => fact.EntryType).ShouldBe(["PunchRecorded", "AgreementAccepted"]);
        ledger[1].SourceId.ShouldBe(acceptance);
        ledger[1].Canonical.ShouldContain("\"action\":\"Accepted\"");
        ledger[1].Canonical.ShouldContain($"\"contentSha256\":\"{Base64Url.EncodeToString(Convert.FromHexString(hash))}\"");
        (await AcceptanceRowAsync(identity.Database, acceptance)).ContentSha256.ShouldBe(Convert.FromHexString(hash));

        // Ana downloads what she accepted: the same text, whose SHA-256 is the hash chained, and its digest says so.
        var (_, standing, _) = await SendAsync(anaApp, HttpMethod.Get, MyAgreement);
        ((string?)standing["status"], (string?)standing["accepted"]!["versionId"], (string?)standing["accepted"]!["contentSha256"]).ShouldBe(("Accepted", v1, hash));
        var download = await DownloadAsync(anaApp, v1);
        download.Status.ShouldBe(HttpStatusCode.OK);
        (download.ContentType, download.Text).ShouldBe(("text/markdown", text));
        Sha256(download.Text).ShouldBe(hash);
        download.Digest.ShouldBe($"sha-256=:{Convert.ToBase64String(Convert.FromHexString(hash))}:");

        // On paper: Bruno, hired by another employer of the tenant, signs the v1 of his employer, and HR registers it with its channel and reference.
        var (_, bruno, brunoClient) = await WorkerInAsync(identity, api, TenantA);
        using var brunoApp = brunoClient;
        var brunoEmployer = await EmployerOfAsync(identity.Database, bruno);
        var (_, brunoAgreement, brunoEtag) = await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(brunoEmployer, AgreementDrafts.Complete()));
        var brunoPublish = $"{Agreements}/{(string)brunoAgreement["id"]!}/publish";
        var (_, brunoPublished, _) = await SendAsync(admin, HttpMethod.Post, brunoPublish, Substantial(true), ifMatch: brunoEtag);
        var brunoV1 = (string)brunoPublished["versions"]![0]!["id"]!;
        var brunoHash = (string)brunoPublished["versions"]![0]!["contentSha256"]!;
        var (recorded, paper, _) = await SendAsync(hr, HttpMethod.Post, AcceptancesOf(bruno.ToString("D")), Registration(brunoV1, "Paper", PaperReference, brunoHash));
        recorded.ShouldBe(HttpStatusCode.Created, paper.ToJsonString());
        ((string?)paper["action"], (string?)paper["channel"], (string?)paper["status"], (string?)paper["versionId"]).ShouldBe(("Accepted", "Paper", "Accepted", brunoV1));
        var paperAcceptance = Guid.Parse((string)paper["acceptanceId"]!);
        (await AcceptanceRowAsync(identity.Database, paperAcceptance)).Channel.ShouldBe("Paper");
        (await EvidenceOfAsync(identity.Database, paperAcceptance)).ShouldBe((PaperReference, null), "the reference in text; the scan waits for compl.Attachment");
        var brunoLedger = await LedgerEntriesAsync(identity.Database, bruno);
        brunoLedger.Select(static fact => fact.EntryType).ShouldBe(["AgreementAccepted"]);
        brunoLedger[0].SourceId.ShouldBe(paperAcceptance);
        brunoLedger[0].Canonical.ShouldContain("\"channel\":\"Paper\"");
        brunoLedger[0].Canonical.ShouldContain("\"evidenceSha256\":null");
        brunoLedger[0].Canonical.ShouldContain($"\"contentSha256\":\"{Base64Url.EncodeToString(Convert.FromHexString(brunoHash))}\"");
        brunoLedger[0].Canonical.ShouldNotContain(PaperReference, Case.Sensitive, "the reference is free text and stays out of the chain");

        // Bruno sees the acceptance on paper as his, and downloads the text he signed.
        var (_, brunoStanding, _) = await SendAsync(brunoApp, HttpMethod.Get, MyAgreement);
        ((string?)brunoStanding["status"], (string?)brunoStanding["accepted"]!["versionId"], (string?)brunoStanding["accepted"]!["channel"])
            .ShouldBe(("Accepted", brunoV1, "Paper"));
        var signed = await DownloadAsync(brunoApp, brunoV1);
        signed.Status.ShouldBe(HttpStatusCode.OK);
        Sha256(signed.Text).ShouldBe(brunoHash);
    }
}
