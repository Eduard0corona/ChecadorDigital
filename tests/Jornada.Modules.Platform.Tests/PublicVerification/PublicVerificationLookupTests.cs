using System.Security.Cryptography;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.Modules.Platform.PublicVerification;
using Microsoft.Extensions.Primitives;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.PublicVerification;

/// <summary>
/// What <c>/verify</c> does with what a person typed or uploaded and with what the registry found (07 API-PublicVerify, RF-AUT-004; BLK-F1-031 part
/// 31e): the key of the lookup, the two files of a manifest, the choice between the JSON and the page, and the answer, <c>Authentic</c> or
/// <c>NoMatch</c>, in both. The host tests (<c>PublicVerificationEndpointsTests</c> of Jornada.Api.Tests) call the endpoints.
/// </summary>
public sealed class PublicVerificationLookupTests
{
    private const string LegalName = "Empresa X, S.A. de C.V.";

    private static readonly Instant Now = Instant.FromUtc(2027, 2, 10, 17, 0);

    [Theory]
    [InlineData("V7Q2-K9M4-XP3D", "V7Q2-K9M4-XP3D", null)]
    [InlineData("v7q2k9m4xp3d", "V7Q2-K9M4-XP3D", null)]
    [InlineData("\tV7Q2 K9M4 XP3D\n", "V7Q2-K9M4-XP3D", null)]
    [InlineData("v7q-2k9-m4x-p3d", "V7Q2-K9M4-XP3D", null)]
    [InlineData("ILO0-ilo0-1100", "1100-1100-1100", null)]
    [InlineData("0199a000-0000-7000-8000-000000000302", null, "0199a000-0000-7000-8000-000000000302")]
    [InlineData(" 0199A000-0000-7000-8000-000000000302 ", null, "0199a000-0000-7000-8000-000000000302")]
    [InlineData("0199a000000070008000000000000302", null, null)]
    [InlineData("{0199a000-0000-7000-8000-000000000302}", null, null)]
    [InlineData("V7Q2-K9M4-XP3U", null, null)]
    [InlineData("V7Q2-K9M4-XP3Ð", null, null)]
    [InlineData("ıiii-0000-0000", null, null)]
    [InlineData("V7Q2_K9M4_XP3D", null, null)]
    [InlineData("V7Q2-K9M4-XP3", null, null)]
    [InlineData("V7Q2-K9M4-XP3DD", null, null)]
    [InlineData("", null, null)]
    [InlineData("   ", null, null)]
    [InlineData(null, null, null)]
    public void The_key_of_what_a_person_typed_is_a_folio_a_code_in_its_printed_form_or_nothing(string? typed, string? code, string? folio) =>
        PublicVerificationKey.Parse(typed).ShouldBe(new PublicVerificationKey(code, folio is null ? null : Guid.Parse(folio)));

    [Fact]
    public void A_text_longer_than_any_code_or_folio_is_not_looked_at()
    {
        // 64 characters of spaces and hyphens around a code is still a code; one more is nothing.
        var padded = "V7Q2-K9M4-XP3D".PadLeft(PublicVerificationKey.MaxTypedLength, '-');
        PublicVerificationKey.Parse(padded).Code.ShouldBe("V7Q2-K9M4-XP3D");
        PublicVerificationKey.Parse("-" + padded).ShouldBe(default);
    }

    [Fact]
    public void An_upload_is_the_exact_bytes_of_both_files_in_base64()
    {
        byte[] manifest = [.. "{\"v\":1}"u8, 0x00, 0xFF];
        byte[] signature = [.. "eyJhbGciOiJFUzI1NiJ9..c2ln"u8];

        var files = new PublicManifestUpload(Convert.ToBase64String(manifest), Convert.ToBase64String(signature)).Files().ShouldNotBeNull();

        files.Manifest.ShouldBe(manifest);
        files.Signature.ShouldBe(signature);

        // The largest signature that is taken.
        new PublicManifestUpload(Convert.ToBase64String(manifest), Convert.ToBase64String(new byte[PublicManifestUpload.MaxSignatureBytes])).Files().ShouldNotBeNull();
    }

    [Theory]
    [InlineData(null, "c2ln")]
    [InlineData("e30=", null)]
    [InlineData("", "c2ln")]
    [InlineData("e30=", "")]
    [InlineData("e30", "c2ln")] // no padding
    [InlineData("e30=", "c2ln!")]
    [InlineData("e30-", "c2ln")] // base64url is not base64
    [InlineData("e30=", "c2ln_A==")]
    public void An_upload_with_a_file_missing_or_out_of_base64_has_no_files(string? manifestJson, string? manifestJws) =>
        new PublicManifestUpload(manifestJson, manifestJws).Files().ShouldBeNull();

    [Fact]
    public void A_signature_longer_than_a_kilobyte_is_no_signature() =>
        new PublicManifestUpload("e30=", Convert.ToBase64String(new byte[PublicManifestUpload.MaxSignatureBytes + 1])).Files().ShouldBeNull();

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("*/*", true)]
    [InlineData("application/*", true)]
    [InlineData("application/json", true)]
    [InlineData("application/json; charset=utf-8", true)]
    [InlineData("application/json, application/problem+json", true)]
    [InlineData("text/html, application/json", true)]
    [InlineData("text/*;q=0.9, */*;q=0.9", true)]
    [InlineData("text/html;q=0.5, application/json", true)]
    [InlineData("text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8", false)]
    [InlineData("text/html", false)]
    [InlineData("text/*", false)]
    [InlineData("application/json;q=0", false)]
    [InlineData("application/json;q=0.4, */*;q=0.9", false)]
    [InlineData("application/json;q=0.5, text/html", false)]
    [InlineData("application/xml", false)]
    [InlineData("application/problem+json", false)]
    [InlineData("image/png", false)]
    public void The_JSON_goes_to_a_request_that_accepts_it_and_does_not_prefer_HTML_and_the_page_to_any_other(string? accept, bool json) =>
        PublicVerificationRepresentation.PrefersJson(accept is null ? StringValues.Empty : new StringValues(accept)).ShouldBe(json, accept);

    [Fact]
    public void The_answer_is_Authentic_with_what_a_third_party_may_know_only_while_the_record_is_in_force()
    {
        var entry = Entry();
        PublicVerificationView.Of(entry, Now).ShouldBe(new PublicVerificationView("Authentic", "AuthorityExport", "2027-02-03", LegalName, 1240));
        PublicVerificationView.Of(entry with { ExpiresAt = Now + Duration.FromMilliseconds(1) }, Now).Result.ShouldBe("Authentic");

        PublicVerificationView.Of(entry with { ExpiresAt = Now }, Now).ShouldBe(PublicVerificationView.Nothing);
        PublicVerificationView.Of(entry with { RevokedAt = Now }, Now).ShouldBe(PublicVerificationView.Nothing);
        PublicVerificationView.Of(entry with { RevokedAt = Now + Duration.FromDays(1) }, Now).ShouldBe(PublicVerificationView.Nothing, "a revocation counts once it is kept");
        PublicVerificationView.Of(null, Now).ShouldBe(PublicVerificationView.Nothing);
        PublicVerificationView.Nothing.ShouldBe(new PublicVerificationView("NoMatch", null, null, null, null));
    }

    [Fact]
    public void An_employer_who_is_a_persona_fisica_is_Patron_registrado()
    {
        PublicVerificationView.Of(Entry() with { EmployerLegalName = null }, Now).EmployerName.ShouldBe("Patrón registrado");
        PublicVerificationPage.Of(Entry() with { EmployerLegalName = null }, Now).ShouldContain("<p>Auténtico — generado el 03-feb-2027 por Patrón registrado</p>");
    }

    [Theory]
    [InlineData(2027, 2, 4, 5, 59, 59, 999, "2027-02-03", "03-feb-2027")] // 23:59:59.999 of the 3rd in the Centre
    [InlineData(2027, 2, 4, 6, 0, 0, 0, "2027-02-04", "04-feb-2027")] // its midnight
    [InlineData(2027, 1, 1, 5, 30, 0, 0, "2026-12-31", "31-dic-2026")]
    [InlineData(2027, 9, 1, 6, 0, 0, 0, "2027-09-01", "01-sep-2027")]
    public void The_date_of_generation_is_the_date_in_the_zone_of_the_Centre(
        int year, int month, int day, int hour, int minute, int second, int millisecond, string iso, string printed)
    {
        var entry = Entry() with { GeneratedAt = Instant.FromUtc(year, month, day, hour, minute, second) + Duration.FromMilliseconds(millisecond) };
        PublicVerificationView.Of(entry, Now).GeneratedOn.ShouldBe(iso);
        PublicVerificationPage.Of(entry, Now).ShouldContain("generado el " + printed + " por");
    }

    [Fact]
    public void RF_AUT_004_CA1_the_page_of_a_record_in_force_says_Autentico_generado_el_03_feb_2027_por_the_employer()
    {
        var page = PublicVerificationPage.Of(Entry(), Now);

        page.ShouldStartWith("<!DOCTYPE html>\n<html lang=\"es-MX\">");
        page.ShouldContain("<p>Auténtico — generado el 03-feb-2027 por Empresa X, S.A. de C.V.</p>");
        page.ShouldContain("<p>Número de registros: 1,240</p>");
        page.ShouldContain("<meta name=\"robots\" content=\"noindex\">");
        Bare(page);
    }

    [Fact]
    public void The_page_of_anything_else_says_No_coincide_and_is_the_same_whatever_the_reason()
    {
        var page = PublicVerificationPage.Of(null, Now);

        page.ShouldContain("<p>No coincide</p>");
        page.ShouldNotContain("Auténtico");
        PublicVerificationPage.Of(Entry() with { RevokedAt = Now }, Now).ShouldBe(page);
        PublicVerificationPage.Of(Entry() with { ExpiresAt = Now }, Now).ShouldBe(page);
        Bare(page);
    }

    [Fact]
    public void The_page_writes_the_legal_name_as_text()
    {
        var page = PublicVerificationPage.Of(Entry() with { EmployerLegalName = "<script>alert(1)</script> & \"Hijos\" Ñandú" }, Now);

        page.ShouldContain("por &lt;script&gt;alert(1)&lt;/script&gt; &amp; &quot;Hijos&quot; Ñandú</p>");
        Bare(page);
    }

    // No script, no style, no image, no form and no link: what the CSP of the host (SEC-044) allows as it is, and nothing that reaches another origin.
    private static void Bare(string page)
    {
        foreach (var element in new[] { "<script", "<style", "style=", "<img", "<form", "<link", "<a ", "<iframe", "on" + "load=" })
        {
            page.ShouldNotContain(element, Case.Insensitive);
        }
    }

    private static PublicVerificationEntry Entry() => new(
        "V7Q2-K9M4-XP3D",
        Guid.Parse("0199a000-0000-7000-8000-000000000302"),
        PublicVerificationKind.AuthorityExport,
        SHA256.HashData("manifest"u8),
        LegalName,
        1240,
        Instant.FromUtc(2027, 2, 4, 3, 15, 7),
        null,
        null);
}
