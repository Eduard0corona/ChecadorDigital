using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Platform.PublicVerification;

/// <summary>
/// What a person typed to look a document up in the public registry of verification (RF-AUT-004; BLK-F1-031 part 31e): its folio (a UUID, 06
/// <c>ExportJobId</c>) or its code of verification, normalized to the form a document prints (<see cref="PublicVerifications.IsCode"/>). Neither when the
/// text is neither: the answer is then <c>NoMatch</c> without a read.
/// </summary>
/// <param name="Code">The code, as the registry keeps it.</param>
/// <param name="Folio">The folio.</param>
internal readonly record struct PublicVerificationKey(string? Code, Guid? Folio)
{
    /// <summary>The longest text that is looked at; a code with a separator between each pair of symbols has 23, a folio 36.</summary>
    public const int MaxTypedLength = 64;

    /// <summary>The symbols of a code, without its hyphens.</summary>
    public const int CodeSymbols = 12;

    /// <summary>
    /// The key of <paramref name="typed"/>, after trimming it: a folio when it is a UUID in its usual form (<c>0199a000-0000-7000-8000-000000000302</c>, any
    /// case); otherwise a code when, without its spaces and hyphens, it has 12 symbols of Crockford's base32 in any case, with the aliases of Crockford (I
    /// and L are 1, O is 0); the code then gets its hyphens back every 4 symbols (<c>v7q2 k9m4 xp3d</c> is <c>V7Q2-K9M4-XP3D</c>). Only ASCII letters and
    /// digits count as symbols, so a letter of another alphabet that upper-cases to one of them (<c>ı</c> to <c>I</c>) is not taken for it.
    /// </summary>
    /// <param name="typed">What the person typed (the segment of the path, already decoded).</param>
    public static PublicVerificationKey Parse(string? typed)
    {
        if (typed is null || typed.Length > MaxTypedLength)
        {
            return default;
        }

        var text = typed.Trim();
        if (Guid.TryParseExact(text, "D", out var folio))
        {
            return new PublicVerificationKey(null, folio);
        }

        Span<char> symbols = stackalloc char[CodeSymbols];
        var count = 0;
        foreach (var character in text)
        {
            if (character == '-' || char.IsWhiteSpace(character))
            {
                continue;
            }

            if (count == CodeSymbols || Symbol(character) is not { } symbol)
            {
                return default;
            }

            symbols[count++] = symbol;
        }

        if (count != CodeSymbols)
        {
            return default;
        }

        var code = new string(symbols);
        return new PublicVerificationKey(string.Join('-', code[..4], code[4..8], code[8..]), null);
    }

    // A symbol of Crockford's base32 in capitals (0-9, A-Z without I, L, O and U), from an ASCII letter or digit; null for anything else, U included.
    private static char? Symbol(char character)
    {
        if (!char.IsAsciiLetterOrDigit(character))
        {
            return null;
        }

        return char.ToUpperInvariant(character) switch
        {
            'I' or 'L' => '1',
            'O' => '0',
            'U' => null,
            var symbol => symbol,
        };
    }
}

/// <summary>
/// The answer of <c>/verify</c> (07 API-PublicVerify, RF-AUT-004): <c>Authentic</c> with what a third party may know of the document, or <c>NoMatch</c> with
/// the same members, all null, whatever the reason (no record, revoked, expired, a signature that does not verify, or a text that is not a code, a folio or
/// a manifest), so the answer tells nothing more than "No coincide". Never the tenant, the folio, the code or any other id: nothing personal (PRV-002).
/// </summary>
/// <param name="Result"><c>Authentic</c> or <c>NoMatch</c>.</param>
/// <param name="Kind">The kind of document (06 ENT-PublicVerificationRecord <c>Kind</c>: <c>AuthorityExport</c>, …); null with <c>NoMatch</c>.</param>
/// <param name="GeneratedOn">The date it was generated, <c>yyyy-MM-dd</c> in the zone of the Centre (<c>America/Mexico_City</c>); null with <c>NoMatch</c>.</param>
/// <param name="EmployerName">The legal name of the employer, or "Patrón registrado" for a persona física; null with <c>NoMatch</c>.</param>
/// <param name="RecordCount">Its rows; null with <c>NoMatch</c>.</param>
internal sealed record PublicVerificationView(string Result, string? Kind, string? GeneratedOn, string? EmployerName, int? RecordCount)
{
    /// <summary>The record exists and vouches for its document now.</summary>
    public const string Authentic = "Authentic";

    /// <summary>Anything else.</summary>
    public const string NoMatch = "NoMatch";

    /// <summary>The name shown for an employer who is a persona física, whose name is personal data (06 ENT-PublicVerificationRecord).</summary>
    public const string RegisteredEmployer = "Patrón registrado";

    /// <summary>The zone of the date of generation (05 §12: the zone of reference of the country).</summary>
    public const string TimeZone = "America/Mexico_City";

    /// <summary>The answer when nothing vouches for what was asked.</summary>
    public static readonly PublicVerificationView Nothing = new(NoMatch, null, null, null, null);

    /// <summary>
    /// The answer for <paramref name="entry"/> at <paramref name="now"/>: <c>Authentic</c> when it is there and in force (not revoked nor expired,
    /// <see cref="PublicVerificationEntry.IsInForceAt"/>); <see cref="Nothing"/> otherwise.
    /// </summary>
    /// <param name="entry">The record found, or null.</param>
    /// <param name="now">The instant of the verification.</param>
    public static PublicVerificationView Of(PublicVerificationEntry? entry, Instant now) =>
        entry is not null && entry.IsInForceAt(now)
            ? new PublicVerificationView(
                Authentic,
                entry.Kind.ToString(),
                LocalDatePattern.Iso.Format(GeneratedDate(entry)),
                entry.EmployerLegalName ?? RegisteredEmployer,
                entry.RecordCount)
            : Nothing;

    /// <summary>The date of generation of <paramref name="entry"/> in the zone of the Centre.</summary>
    internal static LocalDate GeneratedDate(PublicVerificationEntry entry) => entry.GeneratedAt.InZone(JornadaTzdb.Provider[TimeZone]).Date;
}

/// <summary>
/// The body of <c>POST /verify/manifests</c> (07 API-PublicVerify: "Sube manifest.json + manifest.jws"): the two files of the evidence package that the
/// registry and the published keys vouch for, each one as the base64 (RFC 4648 §4, with padding) of its exact bytes. Never the package: its other files
/// are checked against the manifest by the verifier (<c>jornada-verify</c>), not here. The whole body is at most <see cref="MaxBodyBytes"/>.
/// </summary>
/// <param name="ManifestJson">The bytes of <c>manifest.json</c>, in base64.</param>
/// <param name="ManifestJws">The bytes of <c>manifest.jws</c>, in base64.</param>
internal sealed record PublicManifestUpload(string? ManifestJson, string? ManifestJws)
{
    /// <summary>The largest body: the JSON of 07 §1.1 (≤ 256 KB), so a manifest of up to about 190 KB.</summary>
    public const int MaxBodyBytes = 256 * 1024;

    /// <summary>
    /// The largest <c>manifest.jws</c>: <c>jornada-signature/v1</c> has about 150 bytes (a header of a fixed form, two dots and 64 bytes of signature in
    /// base64url).
    /// </summary>
    public const int MaxSignatureBytes = 1024;

    /// <summary>
    /// Reads the body of <paramref name="request"/> as JSON, never more than <see cref="MaxBodyBytes"/> whatever the server allows: a body that is not
    /// JSON is a 415, one longer a 413 (07 §1.1, <c>PayloadTooLarge</c>) and one that does not parse a 400, each a <see cref="BadHttpRequestException"/>
    /// that the host answers as Problem Details without its message.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="options">The JSON of the host.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="BadHttpRequestException">The body is not JSON, is too long or does not parse.</exception>
    public static async Task<PublicManifestUpload> ReadAsync(HttpRequest request, JsonSerializerOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.HasJsonContentType())
        {
            throw new BadHttpRequestException("The body is not JSON.", StatusCodes.Status415UnsupportedMediaType);
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            throw new BadHttpRequestException("The body is too long.", StatusCodes.Status413PayloadTooLarge);
        }

        var body = new byte[MaxBodyBytes + 1];
        var length = 0;
        int read;
        while (length < body.Length && (read = await request.Body.ReadAsync(body.AsMemory(length), cancellationToken).ConfigureAwait(false)) > 0)
        {
            length += read;
        }

        if (length > MaxBodyBytes)
        {
            throw new BadHttpRequestException("The body is too long.", StatusCodes.Status413PayloadTooLarge);
        }

        try
        {
            return JsonSerializer.Deserialize<PublicManifestUpload>(body.AsSpan(0, length), options)
                ?? throw new BadHttpRequestException("The body is null.", StatusCodes.Status400BadRequest);
        }
        catch (JsonException)
        {
            throw new BadHttpRequestException("The body does not parse.", StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>
    /// The bytes of both files, or null when either is missing, is not base64, is empty, or the signature is longer than <see cref="MaxSignatureBytes"/>.
    /// The size of the manifest is bounded by the body.
    /// </summary>
    public (byte[] Manifest, byte[] Signature)? Files() =>
        Decode(ManifestJson, MaxBodyBytes) is { } manifest && Decode(ManifestJws, MaxSignatureBytes) is { } signature ? (manifest, signature) : null;

    private static byte[]? Decode(string? base64, int maxBytes)
    {
        if (string.IsNullOrEmpty(base64) || base64.Length > (maxBytes + 2) / 3 * 4)
        {
            return null;
        }

        var bytes = new byte[base64.Length / 4 * 3];
        return Convert.TryFromBase64String(base64, bytes, out var written) && written is > 0 && written <= maxBytes ? bytes[..written] : null;
    }
}

/// <summary>
/// The choice between the JSON and the page of <c>GET /verify/{code}</c> by its <c>Accept</c> (07 API-PublicVerify: "HTML o JSON por <c>Accept</c>";
/// RFC 9110 §12.5.1). Never a 406: whatever does not prefer JSON gets the page.
/// </summary>
internal static class PublicVerificationRepresentation
{
    /// <summary>
    /// Whether the request gets the JSON: without an <c>Accept</c> (or with one that does not parse) any representation will do, and the JSON is the one
    /// of the contract; with one, when <c>application/json</c> is acceptable (q &gt; 0) and at least as acceptable as <c>text/html</c>. Each type takes
    /// the quality of the most specific range that matches it (<c>application/json</c>, then <c>application/*</c>, then <c>*/*</c>). A browser that
    /// navigates (<c>text/html,…,*/*;q=0.8</c>) gets the page; the client of the web (<c>application/json, application/problem+json</c>), <c>curl</c> and
    /// <c>fetch</c> (<c>*/*</c>) get the JSON.
    /// </summary>
    /// <param name="accept">The values of the header <c>Accept</c>.</param>
    public static bool PrefersJson(StringValues accept)
    {
        if (StringValues.IsNullOrEmpty(accept) || !MediaTypeHeaderValue.TryParseList(accept, out var ranges) || ranges.Count == 0)
        {
            return true;
        }

        var json = Quality(ranges, "application", "json");
        return json > 0 && json >= Quality(ranges, "text", "html");
    }

    // The quality the most specific matching range gives a type (the highest one among ranges equally specific), 0 when none matches.
    private static double Quality(IList<MediaTypeHeaderValue> ranges, string type, string subtype)
    {
        var specificity = -1;
        var quality = 0d;
        foreach (var range in ranges)
        {
            var match = range.MatchesAllTypes ? 0
                : !range.Type.Equals(type, StringComparison.OrdinalIgnoreCase) ? -1
                : range.MatchesAllSubTypes ? 1
                : range.SubType.Equals(subtype, StringComparison.OrdinalIgnoreCase) ? 2
                : -1;
            if (match < 0 || match < specificity)
            {
                continue;
            }

            var q = range.Quality ?? 1d;
            quality = match > specificity ? q : Math.Max(quality, q);
            specificity = match;
        }

        return quality;
    }
}

/// <summary>
/// The page of <c>GET /verify/{code}</c> for a browser (07: "Página pública: Auténtico / No coincide, fecha, razón social y número de registros, sin datos
/// personales"): a minimal HTML in es-MX written by the server, with the same result as the JSON. No script, no style, no image and no form, so the CSP of
/// the host (SEC-044) allows it as it is; the legal name is encoded as HTML text. The page of UX-132 (capture, upload, the design of 09) is part 31f.
/// </summary>
internal static class PublicVerificationPage
{
    /// <summary>The media type of the page.</summary>
    public const string ContentType = "text/html; charset=utf-8";

    // RF-AUT-004 CA1 writes the date as 03-feb-2027: the abbreviations of the months in Spanish, without a period (not those of a culture, which change).
    private static readonly string[] Months = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];

    // Encodes what HTML gives a meaning to (<, >, &, the quotes) and leaves the letters of Spanish as they are.
    private static readonly HtmlEncoder Text = HtmlEncoder.Create(UnicodeRanges.All);

    /// <summary>The page of <paramref name="entry"/> at <paramref name="now"/>, with the result of <see cref="PublicVerificationView.Of"/>.</summary>
    /// <param name="entry">The record found, or null.</param>
    /// <param name="now">The instant of the verification.</param>
    public static string Of(PublicVerificationEntry? entry, Instant now)
    {
        var html = new StringBuilder(1024)
            .Append("<!DOCTYPE html>\n<html lang=\"es-MX\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<meta name=\"robots\" content=\"noindex\">\n")
            .Append("<title>Verificación de autenticidad</title>\n</head>\n<body>\n<main>\n<h1>Verificación de autenticidad</h1>\n");
        if (entry is not null && PublicVerificationView.Of(entry, now) is { Result: PublicVerificationView.Authentic, EmployerName: { } employer, RecordCount: { } count })
        {
            var date = PublicVerificationView.GeneratedDate(entry);
            html.Append("<p>Auténtico — generado el ")
                .Append(string.Create(CultureInfo.InvariantCulture, $"{date.Day:00}-{Months[date.Month - 1]}-{date.Year:0000}"))
                .Append(" por ").Append(Text.Encode(employer)).Append("</p>\n<p>Número de registros: ")
                .Append(count.ToString("#,0", CultureInfo.InvariantCulture)).Append("</p>\n");
        }
        else
        {
            html.Append("<p>No coincide</p>\n<p>No hay un documento vigente con ese código o folio. Revisa que esté escrito como aparece en el documento.</p>\n");
        }

        return html.Append("</main>\n</body>\n</html>\n").ToString();
    }
}
