using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jornada.Verifier;

/// <summary>
/// <c>jornada-signature/v1</c>: the signature <c>manifest.jws</c> of the manifest of the evidence package (05 §5.7, SEC-054, RF-AUT-003 CA2;
/// ADR-IMP-011). It is a JWS in its compact serialization with the payload detached (RFC 7515 §7.1 and appendix F):
/// <c>BASE64URL(header) ".." BASE64URL(signature)</c>, whose payload is the exact bytes of <c>manifest.json</c>.
/// </summary>
/// <remarks>
/// <para>
/// The protected header is the canonical form (JCS) of exactly <c>{"alg":"ES256","kid":"export-signing-v{n}"}</c>, so its bytes depend only on the
/// <c>kid</c>. The key is never in the token (no <c>jwk</c>, <c>jku</c>, <c>x5u</c>, <c>x5c</c>): it is the one of that <c>kid</c> in the published JWK
/// Set (<see cref="JwksV1"/>). The signing input is the one of RFC 7515 §5.1, <c>ASCII(BASE64URL(header) "." BASE64URL(manifest))</c> (never the
/// unencoded payload of RFC 7797), and the signature is ES256 (RFC 7518 §3.4): ECDSA over P-256 with SHA-256, as the 64 bytes <c>r ‖ s</c>, which is
/// what Key Vault gives for ES256. Both a low and a high <c>s</c> verify: Key Vault does not normalize it.
/// </para>
/// <para>
/// The file holds exactly the ASCII of the compact serialization, without a final line feed, and its base64url is strict: no padding, no character
/// outside <c>A–Z a–z 0–9 - _</c>, and zero in the bits the last character carries beyond the bytes, so each signature has one file.
/// </para>
/// </remarks>
/// <param name="Kid">The <c>kid</c> of the key that signed: <c>export-signing-v{n}</c> (<see cref="IsKid"/>), the name of the key in Key Vault.</param>
/// <param name="Signature">The signature, <c>r ‖ s</c>: 64 bytes, each half in [1, n−1].</param>
public sealed partial record ManifestSignatureV1(string Kid, ReadOnlyMemory<byte> Signature)
{
    /// <summary>The name of the specification.</summary>
    public const string Specification = "jornada-signature/v1";

    /// <summary>The value of <c>alg</c>: ECDSA over P-256 with SHA-256 (RFC 7518 §3.4).</summary>
    public const string Algorithm = "ES256";

    /// <summary>What every <c>kid</c> starts with: the name of the keys in Key Vault (05 §5.7), followed by their version.</summary>
    public const string KidPrefix = "export-signing-v";

    /// <summary>The bytes of a signature: <c>r ‖ s</c>, 32 each.</summary>
    public const int SignatureLength = 2 * P256.Size;

    /// <summary>The largest version of a key, the nine digits a <c>kid</c> admits.</summary>
    public const int MaxKeyVersion = 999_999_999;

    /// <summary>Whether a text is a <c>kid</c> of the profile: <c>^export-signing-v[1-9][0-9]{0,8}$</c>, the version without leading zeros.</summary>
    public static bool IsKid(string? kid) => kid is not null && KidText().IsMatch(kid);

    /// <summary>The <c>kid</c> of a version of the key: <c>export-signing-v{version}</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The version is below 1 or above <see cref="MaxKeyVersion"/>.</exception>
    public static string KidOf(int version)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(version, MaxKeyVersion);
        return KidPrefix + version.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The bytes of the protected header of a signature by <paramref name="kid"/>: the canonical form of <c>{"alg":"ES256","kid":…}</c>.</summary>
    /// <exception cref="ArgumentException">The <c>kid</c> is not of the profile.</exception>
    public static byte[] ProtectedHeader(string kid)
    {
        RequireKid(kid, nameof(kid));
        return Jcs.Canonicalize(new JsonObject { ["alg"] = Algorithm, ["kid"] = kid });
    }

    /// <summary>
    /// The JWS signing input (RFC 7515 §5.1) of a signature by <paramref name="kid"/> over the bytes of <c>manifest.json</c>:
    /// <c>ASCII(BASE64URL(header) "." BASE64URL(manifest))</c>. ES256 signs its SHA-256 (<see cref="SigningDigest"/>).
    /// </summary>
    /// <exception cref="ArgumentException">The <c>kid</c> is not of the profile.</exception>
    public static byte[] SigningInput(string kid, ReadOnlySpan<byte> manifest) =>
        Encoding.ASCII.GetBytes(Base64Url.EncodeToString(ProtectedHeader(kid)) + "." + Base64Url.EncodeToString(manifest));

    /// <summary>
    /// The SHA-256 of the signing input: what Key Vault signs with ES256 (its <c>sign</c> operation takes the digest, not the message). Key Vault gives
    /// back the 64 bytes <c>r ‖ s</c> that <see cref="Canonicalize"/> writes.
    /// </summary>
    /// <exception cref="ArgumentException">The <c>kid</c> is not of the profile.</exception>
    public static byte[] SigningDigest(string kid, ReadOnlySpan<byte> manifest) => SHA256.HashData(SigningInput(kid, manifest));

    /// <summary>The bytes of <c>manifest.jws</c>: <c>BASE64URL(header) ".." BASE64URL(signature)</c> in ASCII, without a final line feed.</summary>
    /// <exception cref="ArgumentException">The <c>kid</c> is not of the profile, or the signature is not 64 bytes with each half in [1, n−1]. Whether it
    /// verifies is not checked here: <see cref="Verify(ManifestSignatureV1, ReadOnlyMemory{byte}, JwksV1)"/> does it with the key.</exception>
    public byte[] Canonicalize()
    {
        RequireKid(Kid, nameof(Kid));
        if (!P256.IsSignature(Signature.Span))
        {
            throw new ArgumentException("An ES256 signature is 64 bytes, r and s, each one between 1 and n-1.", nameof(Signature));
        }

        return Encoding.ASCII.GetBytes(Base64Url.EncodeToString(ProtectedHeader(Kid)) + ".." + Base64Url.EncodeToString(Signature.Span));
    }

    /// <summary>The signature of the bytes of <c>manifest.jws</c>, after the first four checks of <see cref="Verify(ReadOnlyMemory{byte}, ReadOnlyMemory{byte}, JwksV1)"/>.</summary>
    /// <exception cref="SignatureFormatException">The bytes are not a signature of the profile; <see cref="SignatureFormatException.Break"/> says which
    /// check refused them (<see cref="SignatureBreak.MalformedJws"/>, <see cref="SignatureBreak.NotCanonicalHeader"/>,
    /// <see cref="SignatureBreak.UnsupportedHeader"/> or <see cref="SignatureBreak.MalformedSignature"/>).</exception>
    public static ManifestSignatureV1 Parse(ReadOnlyMemory<byte> bytes)
    {
        var problem = Read(bytes.Span, out var kid, out var signature);
        return problem is { } refused
            ? throw new SignatureFormatException(refused, $"The bytes are not a signature of {Specification}: {refused}.")
            : new ManifestSignatureV1(kid!, signature!);
    }

    /// <summary>
    /// Verifies the bytes of <c>manifest.jws</c> against the bytes of <c>manifest.json</c> with the keys of a JWK Set. The checks run in this order, and
    /// the first one that fails is the verdict, so every verifier reports the same break:
    /// <list type="number">
    /// <item>the bytes are <c>BASE64URL(header) ".." BASE64URL(signature)</c> in strict base64url, with the middle segment empty
    /// (<see cref="SignatureBreak.MalformedJws"/>);</item>
    /// <item>the header is its own canonical form (<see cref="SignatureBreak.NotCanonicalHeader"/>);</item>
    /// <item>the header is exactly <c>{"alg":"ES256","kid":"export-signing-v{n}"}</c> (<see cref="SignatureBreak.UnsupportedHeader"/>);</item>
    /// <item>the signature is 64 bytes with <c>r</c> and <c>s</c> in [1, n−1] (<see cref="SignatureBreak.MalformedSignature"/>);</item>
    /// <item>the set lists the <c>kid</c> (<see cref="SignatureBreak.UnknownKid"/>), and its entry is a key of the profile
    /// (<see cref="SignatureBreak.MalformedKey"/>);</item>
    /// <item>ECDSA verifies the signature over the signing input with that key (<see cref="SignatureBreak.BadSignature"/>).</item>
    /// </list>
    /// Never an exception, whatever the bytes. The manifest is not judged here: any bytes are a payload, and <see cref="ManifestV1.Read"/> reads them.
    /// </summary>
    public static SignatureVerification Verify(ReadOnlyMemory<byte> jws, ReadOnlyMemory<byte> manifest, JwksV1 jwks)
    {
        ArgumentNullException.ThrowIfNull(jwks);
        return Read(jws.Span, out var kid, out var signature) is { } refused
            ? new SignatureVerification(refused, kid)
            : Check(kid!, signature!, manifest.Span, jwks);
    }

    /// <summary>
    /// Verifies a signature against the bytes of <c>manifest.json</c> with the keys of a JWK Set, from the check of the <c>kid</c> on: a signature
    /// built by hand with a <c>kid</c> out of the profile is <see cref="SignatureBreak.UnsupportedHeader"/>, and one out of its form
    /// <see cref="SignatureBreak.MalformedSignature"/>.
    /// </summary>
    public static SignatureVerification Verify(ManifestSignatureV1 signature, ReadOnlyMemory<byte> manifest, JwksV1 jwks)
    {
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(jwks);
        if (!IsKid(signature.Kid))
        {
            return new SignatureVerification(SignatureBreak.UnsupportedHeader, null);
        }

        return P256.IsSignature(signature.Signature.Span)
            ? Check(signature.Kid, signature.Signature.ToArray(), manifest.Span, jwks)
            : new SignatureVerification(SignatureBreak.MalformedSignature, signature.Kid);
    }

    private static SignatureVerification Check(string kid, byte[] signature, ReadOnlySpan<byte> manifest, JwksV1 jwks)
    {
        if (!jwks.Kids.Contains(kid, StringComparer.Ordinal))
        {
            return new SignatureVerification(SignatureBreak.UnknownKid, kid);
        }

        if (jwks.Find(kid) is not { } key)
        {
            return new SignatureVerification(SignatureBreak.MalformedKey, kid);
        }

        return P256.Verify(key.X.Span, key.Y.Span, SigningInput(kid, manifest), signature)
            ? new SignatureVerification(null, kid)
            : new SignatureVerification(SignatureBreak.BadSignature, kid);
    }

    // The first four checks, on the bytes alone. The kid is given once the header is supported.
    private static SignatureBreak? Read(ReadOnlySpan<byte> bytes, out string? kid, out byte[]? signature)
    {
        kid = null;
        signature = null;
        var dots = 0;
        foreach (var character in bytes)
        {
            if (character == (byte)'.')
            {
                dots++;
            }
            else if (!StrictBase64Url.IsAlphabet(character))
            {
                return SignatureBreak.MalformedJws;
            }
        }

        var first = bytes.IndexOf((byte)'.');
        if (dots != 2 || bytes[first + 1] != (byte)'.'
            || !StrictBase64Url.TryDecode(bytes[..first], out var header) || !StrictBase64Url.TryDecode(bytes[(first + 2)..], out var bytesOfSignature))
        {
            return SignatureBreak.MalformedJws;
        }

        if (!Jcs.IsCanonical(header))
        {
            return SignatureBreak.NotCanonicalHeader;
        }

        using (var document = JsonDocument.Parse(header))
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2
                || !root.TryGetProperty("alg", out var alg) || alg.ValueKind != JsonValueKind.String || alg.GetString() != Algorithm
                || !root.TryGetProperty("kid", out var named) || named.ValueKind != JsonValueKind.String || !IsKid(named.GetString()))
            {
                return SignatureBreak.UnsupportedHeader;
            }

            kid = named.GetString()!;
        }

        if (!P256.IsSignature(bytesOfSignature))
        {
            return SignatureBreak.MalformedSignature;
        }

        signature = bytesOfSignature;
        return null;
    }

    private static void RequireKid(string kid, string parameter)
    {
        if (!IsKid(kid))
        {
            throw new ArgumentException("A kid is export-signing-v followed by a version of 1 to 9 digits without leading zeros.", parameter);
        }
    }

    // \z and never $, as in the other specifications: the same verdict as the reference verifier (re.fullmatch) on the same text.
    [GeneratedRegex(@"^export-signing-v[1-9][0-9]{0,8}\z", RegexOptions.CultureInvariant)]
    private static partial Regex KidText();
}

/// <summary>
/// The first thing that keeps <c>manifest.jws</c> from proving that the platform signed <c>manifest.json</c>, in the order of the checks. The names are
/// those of the vectors (<c>signature-v1/signature.json</c>) and of the reference verifier.
/// </summary>
public enum SignatureBreak
{
    /// <summary>The bytes are not <c>BASE64URL(header) ".." BASE64URL(signature)</c>: another number of segments, a payload in the middle segment (the
    /// profile only admits it detached), padding, whitespace or a final line feed, a character outside base64url, or a segment that is not strict
    /// base64url (a length of the form 4k+1, or bits beyond the bytes that are not zero).</summary>
    MalformedJws,

    /// <summary>The protected header is not its own canonical form: not JSON, whitespace, another order of its members, an escape the canonical form
    /// does not write, or a repeated member.</summary>
    NotCanonicalHeader,

    /// <summary>The header is not exactly <c>{"alg":"ES256","kid":"export-signing-v{n}"}</c>: another algorithm (<c>none</c>, <c>HS256</c>…), another
    /// member (<c>typ</c>, <c>crit</c>, <c>b64</c>, <c>jwk</c>, <c>jku</c>, <c>x5u</c>, <c>x5c</c>…), or a <c>kid</c> out of its form.</summary>
    UnsupportedHeader,

    /// <summary>The signature is not 64 bytes (a signature in DER is longer), or <c>r</c> or <c>s</c> is 0 or n or more.</summary>
    MalformedSignature,

    /// <summary>The JWK Set has no entry with the <c>kid</c> of the header.</summary>
    UnknownKid,

    /// <summary>The entry of the <c>kid</c> is not exactly an EC P-256 public key for ES256: another <c>kty</c>, <c>crv</c>, <c>alg</c> or <c>use</c>,
    /// another member (a private <c>d</c>), coordinates that are not 32 bytes of strict base64url, not below p, or not a point of the curve.</summary>
    MalformedKey,

    /// <summary>ECDSA does not verify the signature over the signing input with the key: the manifest, the header or the signature was changed, or
    /// another key signed.</summary>
    BadSignature,
}

/// <summary>What the verification of <c>manifest.jws</c> found.</summary>
/// <param name="Break">Why the signature does not verify, or null when it does.</param>
/// <param name="Kid">The <c>kid</c> of the header once the header is of the profile (from <see cref="SignatureBreak.MalformedSignature"/> on, and when
/// it verifies), or null.</param>
public sealed record SignatureVerification(SignatureBreak? Break, string? Kid)
{
    /// <summary>Whether the key of <see cref="Kid"/> signed exactly these bytes of <c>manifest.json</c>.</summary>
    public bool IsValid => Break is null;
}

/// <summary>Bytes that are not a signature of <c>jornada-signature/v1</c>.</summary>
public sealed class SignatureFormatException : FormatException
{
    /// <summary>Creates the exception.</summary>
    public SignatureFormatException()
        : this(SignatureBreak.MalformedJws, "The bytes are not a signature of the profile.")
    {
    }

    /// <summary>Creates the exception.</summary>
    public SignatureFormatException(string message)
        : this(SignatureBreak.MalformedJws, message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public SignatureFormatException(string message, Exception innerException)
        : this(SignatureBreak.MalformedJws, message, innerException)
    {
    }

    /// <summary>Creates the exception.</summary>
    public SignatureFormatException(SignatureBreak @break, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Break = @break;
    }

    /// <summary>The check that refused the bytes.</summary>
    public SignatureBreak Break { get; }
}
