using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Exports;
using Jornada.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The public verification of <c>/verify</c> end to end (07 API-PublicVerify, RF-AUT-004; BLK-F1-031 part 31e): the real Jornada.Api, with its login
/// <c>jornada_app_role</c>, reads <c>plat.PublicVerificationRecord</c> in SQL Server without a session or a tenant, by the code (as printed or as a person
/// types it), by the folio and by a <c>manifest.json</c> with its <c>manifest.jws</c> signed with the keys the host publishes; a revoked or expired record,
/// a code it does not have and an altered signature answer <c>NoMatch</c> with the same members; the page in HTML says the same; and no answer carries the
/// tenant, the folio, the code or an id. The host tests (<c>PublicVerificationEndpointsTests</c> of Jornada.Api.Tests) cover the rest with the registry
/// in memory.
/// </summary>
public sealed class PublicVerificationEndpointsTests(SqlServerFixture sql)
{
    private const string Code = "V7Q2-K9M4-XP3D";

    private const string PersonaFisica = "0000-ZZZZ-9ABH";

    private const string Revoked = "1111-2222-3333";

    private const string Expired = "4444-5555-6666";

    private const string LegalName = "Comercial del Norte, S.A. de C.V.";

    private const string NoMatch = """{"result":"NoMatch","kind":null,"generatedOn":null,"employerName":null,"recordCount":null}""";

    private const string BrowserAccept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";

    private static readonly Guid Folio = Guid.Parse("0199e000-0000-7000-8000-0000000003a1");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_AUT_004_CA1_the_Api_reads_the_registry_by_code_by_folio_and_by_a_signed_manifest_without_a_session_and_answers_JSON_or_the_page()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var manifest = Encoding.UTF8.GetBytes($$"""{"v":1,"kind":"AuthorityExport","folio":"{{Folio}}","verificationCode":"{{Code}}"}""");
        var signer = (IManifestSigner)api.Factory.Services.GetRequiredService<IManifestKeySet>();
        var signature = (await signer.SignAsync(manifest, Token)).Canonicalize();
        await SeedAsync(identity.Database, SHA256.HashData(manifest));
        using var client = api.CreateClient();

        // 21:15 of 3-feb-2026 in the Centre (the 4th in UTC); by the printed code, by what a person types and by the folio.
        const string Authentic = """{"result":"Authentic","kind":"AuthorityExport","generatedOn":"2026-02-03","employerName":"Comercial del Norte, S.A. de C.V.","recordCount":1240}""";
        foreach (var typed in new[] { Code, "v7q2 k9m4 xp3d", "V7Q2K9M4XP3D", Folio.ToString() })
        {
            using var response = await client.GetAsync("/verify/" + Uri.EscapeDataString(typed), Token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, typed);
            (await response.Content.ReadAsStringAsync(Token)).ShouldBe(Authentic, typed);
            response.Headers.CacheControl!.ToString().ShouldBe("no-store");
            response.Headers.Contains("Set-Cookie").ShouldBeFalse();
        }

        // The page of a browser says the same, written by the server.
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/verify/" + Code))
        {
            request.Headers.TryAddWithoutValidation("Accept", BrowserAccept);
            using var page = await client.SendAsync(request, Token);
            page.Content.Headers.ContentType!.MediaType.ShouldBe("text/html");
            var html = await page.Content.ReadAsStringAsync(Token);
            html.ShouldContain("<p>Auténtico — generado el 03-feb-2026 por Comercial del Norte, S.A. de C.V.</p>");
            html.ShouldContain("<p>Número de registros: 1,240</p>");
        }

        // A persona física: its name never reached the registry.
        using (var fisica = await client.GetAsync("/verify/" + PersonaFisica, Token))
        {
            ((string?)JsonNode.Parse(await fisica.Content.ReadAsStringAsync(Token))!["employerName"]).ShouldBe("Patrón registrado");
        }

        // The manifest and its signature, as the package holds them.
        using (var checkedManifest = await client.PostAsJsonAsync("/verify/manifests", Upload(manifest, signature), Token))
        {
            checkedManifest.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await checkedManifest.Content.ReadAsStringAsync(Token)).ShouldBe(Authentic);
        }

        // Nothing of the tenants nor any id in any answer.
        foreach (var path in new[] { "/verify/" + Code, "/verify/" + PersonaFisica, "/verify/" + Folio })
        {
            var body = await client.GetStringAsync(path, Token);
            foreach (var hidden in new[] { TestDatabase.TenantA.Value.ToString(), TestDatabase.TenantB.Value.ToString(), Folio.ToString(), Code, PersonaFisica })
            {
                body.ShouldNotContain(hidden, Case.Insensitive, path);
            }
        }
    }

    [Fact]
    public async Task A_revoked_or_expired_record_a_code_it_does_not_have_and_an_altered_signature_answer_NoMatch_with_the_same_members()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var manifest = Encoding.UTF8.GetBytes($$"""{"v":1,"folio":"{{Folio}}"}""");
        var signer = (IManifestSigner)api.Factory.Services.GetRequiredService<IManifestKeySet>();
        var signature = (await signer.SignAsync(manifest, Token)).Canonicalize();
        await SeedAsync(identity.Database, SHA256.HashData(manifest));
        using var client = api.CreateClient();

        foreach (var code in new[] { Revoked, Expired, "ZZZZ-ZZZZ-ZZZZ", "not a code" })
        {
            using var response = await client.GetAsync("/verify/" + Uri.EscapeDataString(code), Token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, code);
            (await response.Content.ReadAsStringAsync(Token)).ShouldBe(NoMatch, code);
        }

        // A signature of another manifest, by the same key: the manifest is registered, and still NoMatch.
        var other = (await signer.SignAsync("{\"v\":1}"u8.ToArray(), Token)).Canonicalize();
        using var forged = await client.PostAsJsonAsync("/verify/manifests", Upload(manifest, other), Token);
        (await forged.Content.ReadAsStringAsync(Token)).ShouldBe(NoMatch);

        // And the right one is Authentic, so the NoMatch above came from the signature.
        using var genuine = await client.PostAsJsonAsync("/verify/manifests", Upload(manifest, signature), Token);
        ((string?)JsonNode.Parse(await genuine.Content.ReadAsStringAsync(Token))!["result"]).ShouldBe("Authentic");
    }

    private static object Upload(byte[] manifest, byte[] signature) =>
        new { manifestJson = Convert.ToBase64String(manifest), manifestJws = Convert.ToBase64String(signature) };

    // The records as the worker registers them (part 31d), written here as the owner: one in force per tenant (a persona moral in A with the manifest, a
    // persona física in B), one revoked and one expired.
    private static async Task SeedAsync(TestDatabase database, byte[] manifestSha256)
    {
        await using var owner = await database.OpenAsync();
        var tenantA = TestDatabase.TenantA.Value;
        var tenantB = TestDatabase.TenantB.Value;
        var manifest = "0x" + Convert.ToHexString(manifestSha256);
        await AppendOnlyTests.ExecuteAsync(owner, $"""
            INSERT INTO plat.PublicVerificationRecord
                (Code, TenantId, ExportJobId, Kind, ManifestSha256, EmployerLegalName, RecordCount, GeneratedAtUtc, ExpiresAtUtc, RevokedAtUtc)
            VALUES
                ('{Code}', '{tenantA}', '{Folio}', 'AuthorityExport', {manifest}, N'{LegalName}', 1240, '2026-02-04T03:15:07.482', NULL, NULL),
                ('{PersonaFisica}', '{tenantB}', NEWID(), 'AuthorityExport', CRYPT_GEN_RANDOM(32), NULL, 7, '2026-02-04T03:15:07.482', NULL, NULL),
                ('{Revoked}', '{tenantA}', NEWID(), 'AuthorityExport', CRYPT_GEN_RANDOM(32), N'{LegalName}', 3, '2026-01-10T12:00:00', NULL, '2026-01-11T12:00:00'),
                ('{Expired}', '{tenantA}', NEWID(), 'AuthorityExport', CRYPT_GEN_RANDOM(32), N'{LegalName}', 3, '2026-01-10T12:00:00', '2026-02-01T00:00:00', NULL);
            """);
    }
}
