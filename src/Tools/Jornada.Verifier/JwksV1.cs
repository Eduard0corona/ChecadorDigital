using System.Buffers.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jornada.Verifier;

/// <summary>
/// The JWK Set of <c>jornada-signature/v1</c> (RFC 7517 §5; 05 §5.7, SEC-054; ADR-IMP-011): the public keys that verify <c>manifest.jws</c>, served
/// at <c>https://verify.jornada.mx/.well-known/jwks.json</c>. A key of the profile is an EC P-256 public key for ES256:
/// <c>{"alg":"ES256","crv":"P-256","kid":"export-signing-v{n}","kty":"EC","use":"sig","x","y"}</c>, with <c>x</c> and <c>y</c> as 32 bytes in
/// base64url without padding.
/// </summary>
/// <remarks>
/// <para>
/// The writer (<see cref="Create"/>, <see cref="Canonicalize"/>) gives the canonical bytes (JCS) of <c>{"keys":[…]}</c>, the keys sorted by their
/// <c>kid</c> in ordinal order. Every key ever used stays published: a package signed by <c>export-signing-v1</c> is verified with it after
/// <c>export-signing-v2</c> is the one that signs.
/// </para>
/// <para>
/// The reader (<see cref="Read"/>) is lenient where RFC 7517 asks for it and strict where a verifier needs one answer, the same in every
/// implementation:
/// <list type="number">
/// <item>the bytes are JSON under the restrictions of the canonical form (05 §5.3: UTF-8, no repeated member, no fraction, integers within ±(2⁵³−1),
/// ASCII member names, at most 64 levels), with any whitespace and member order (<see cref="JwksError.InvalidJson"/>);</item>
/// <item>they are an object whose member <c>keys</c> is an array of objects (<see cref="JwksError.Malformed"/>); other members of the set are
/// ignored;</item>
/// <item>no two entries have the same <c>kid</c>, compared as ordinal text, whatever they are (<see cref="JwksError.DuplicateKid"/>). An entry
/// without a <c>kid</c>, or whose <c>kid</c> is not a string, is ignored.</item>
/// </list>
/// An entry with a <c>kid</c> is listed (<see cref="Kids"/>) and is a key (<see cref="Keys"/>) only when it is exactly a key of the profile: its
/// <c>kid</c> has the form of <see cref="ManifestSignatureV1.IsKid"/>; its members are <c>kty</c>, <c>crv</c>, <c>kid</c>, <c>x</c> and <c>y</c>, plus
/// <c>alg</c> and <c>use</c> if present, and nothing else (a <c>d</c>, a <c>key_ops</c> or an <c>x5c</c> makes it something else); <c>kty</c> is
/// <c>EC</c>, <c>crv</c> is <c>P-256</c>, <c>alg</c> is <c>ES256</c> and <c>use</c> is <c>sig</c>; <c>x</c> and <c>y</c> are strict base64url of 32
/// bytes each, below p, and a point of the curve. An entry that is listed but is not a key (another <c>kty</c> or <c>crv</c>, or out of that form)
/// is ignored until a signature names its <c>kid</c>: then the verdict is <see cref="SignatureBreak.MalformedKey"/>, never another key.
/// </para>
/// </remarks>
public sealed class JwksV1
{
    /// <summary>The value of <c>kty</c> of a key of the profile.</summary>
    public const string KeyType = "EC";

    /// <summary>The value of <c>crv</c> of a key of the profile.</summary>
    public const string Curve = "P-256";

    /// <summary>The value of <c>use</c> of a key of the profile: signature.</summary>
    public const string Use = "sig";

    private static readonly string[] RequiredMembers = ["crv", "kid", "kty", "x", "y"];
    private static readonly string[] OptionalMembers = ["alg", "use"];

    private JwksV1(IReadOnlyList<JwkV1> keys, IReadOnlyList<string> kids)
    {
        Keys = keys;
        Kids = kids;
    }

    /// <summary>The keys of the profile in the set, sorted by <c>kid</c> in ordinal order.</summary>
    public IReadOnlyList<JwkV1> Keys { get; }

    /// <summary>
    /// The <c>kid</c> of every entry of the set, sorted in ordinal order: those of <see cref="Keys"/> and those of the entries that are not keys of the
    /// profile. A signature that names one of the latter is <see cref="SignatureBreak.MalformedKey"/>.
    /// </summary>
    public IReadOnlyList<string> Kids { get; }

    /// <summary>The set of the keys given, sorted by <c>kid</c>.</summary>
    /// <exception cref="ArgumentException">A key is not one of the profile (its <c>kid</c> is not <c>export-signing-v{n}</c>, or its coordinates are
    /// not 32 bytes each and a point of P-256), or two keys have the same <c>kid</c>.</exception>
    public static JwksV1 Create(IEnumerable<JwkV1> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var list = new List<JwkV1>();
        foreach (var key in keys)
        {
            ArgumentNullException.ThrowIfNull(key);
            if (!key.IsKey())
            {
                throw new ArgumentException("Each key of the set has a kid export-signing-v{n} and is a point of P-256 with coordinates of 32 bytes.", nameof(keys));
            }

            list.Add(key);
        }

        list.Sort(static (left, right) => string.CompareOrdinal(left.Kid, right.Kid));
        for (var index = 1; index < list.Count; index++)
        {
            if (list[index - 1].Kid == list[index].Kid)
            {
                throw new ArgumentException("No two keys of the set have the same kid.", nameof(keys));
            }
        }

        return new JwksV1(list, [.. list.Select(static key => key.Kid)]);
    }

    /// <summary>
    /// The canonical bytes of the set: <c>{"keys":[…]}</c> with each key of <see cref="Keys"/> as
    /// <c>{"alg":"ES256","crv":"P-256","kid","kty":"EC","use":"sig","x","y"}</c>. The entries of a set read from bytes that are not keys of the profile
    /// are not written.
    /// </summary>
    public byte[] Canonicalize() => Jcs.Canonicalize(new JsonObject { ["keys"] = new JsonArray([.. Keys.Select(static key => (JsonNode)key.ToJson())]) });

    /// <summary>The key of the profile with that <c>kid</c>, or null when the set has none (it does not list the <c>kid</c>, or its entry is not a key).</summary>
    public JwkV1? Find(string kid)
    {
        ArgumentNullException.ThrowIfNull(kid);
        foreach (var key in Keys)
        {
            if (key.Kid == kid)
            {
                return key;
            }
        }

        return null;
    }

    /// <summary>The set of the bytes of a JWK Set, or why they are not one (the rules of the remarks of <see cref="JwksV1"/>). Never an exception.</summary>
    public static JwksReading Read(ReadOnlyMemory<byte> bytes)
    {
        try
        {
            return new JwksReading(Parse(bytes), null);
        }
        catch (JwksFormatException exception)
        {
            return new JwksReading(null, exception.Error);
        }
    }

    /// <summary>The set of the bytes of a JWK Set.</summary>
    /// <exception cref="JwksFormatException">The bytes are not a JWK Set of the profile; <see cref="JwksFormatException.Error"/> says why.</exception>
    public static JwksV1 Parse(ReadOnlyMemory<byte> bytes)
    {
        try
        {
            Jcs.Canonicalize(bytes);
        }
        catch (CanonicalJsonException exception)
        {
            throw new JwksFormatException(JwksError.InvalidJson, "The JWK Set is not JSON under the restrictions of the canonical form.", exception);
        }

        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("keys", out var entries) || entries.ValueKind != JsonValueKind.Array
            || entries.EnumerateArray().Any(static entry => entry.ValueKind != JsonValueKind.Object))
        {
            throw new JwksFormatException(JwksError.Malformed, "A JWK Set is an object whose member keys is an array of objects.");
        }

        var kids = new List<string>();
        var keys = new List<JwkV1>();
        foreach (var entry in entries.EnumerateArray())
        {
            if (!entry.TryGetProperty("kid", out var kid) || kid.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var text = kid.GetString()!;
            if (kids.Contains(text, StringComparer.Ordinal))
            {
                throw new JwksFormatException(JwksError.DuplicateKid, "No two entries of a JWK Set have the same kid.");
            }

            kids.Add(text);
            if (Key(entry, text) is { } key)
            {
                keys.Add(key);
            }
        }

        kids.Sort(string.CompareOrdinal);
        keys.Sort(static (left, right) => string.CompareOrdinal(left.Kid, right.Kid));
        return new JwksV1(keys, kids);
    }

    // The entry as a key of the profile, or null when it is anything else.
    private static JwkV1? Key(JsonElement entry, string kid)
    {
        var names = entry.EnumerateObject().Select(static member => member.Name).ToList();
        if (!RequiredMembers.All(names.Contains) || names.Any(name => !RequiredMembers.Contains(name) && !OptionalMembers.Contains(name))
            || !Is(entry, "kty", KeyType) || !Is(entry, "crv", Curve)
            || (entry.TryGetProperty("alg", out _) && !Is(entry, "alg", ManifestSignatureV1.Algorithm))
            || (entry.TryGetProperty("use", out _) && !Is(entry, "use", Use))
            || !Coordinate(entry, "x", out var x) || !Coordinate(entry, "y", out var y))
        {
            return null;
        }

        var key = new JwkV1(kid, x, y);
        return key.IsKey() ? key : null;
    }

    private static bool Is(JsonElement entry, string name, string value) =>
        entry.GetProperty(name) is { ValueKind: JsonValueKind.String } member && member.GetString() == value;

    private static bool Coordinate(JsonElement entry, string name, out byte[] bytes)
    {
        bytes = [];
        var member = entry.GetProperty(name);
        return member.ValueKind == JsonValueKind.String && StrictBase64Url.TryDecode(member.GetString()!, out bytes);
    }
}

/// <summary>
/// A key of <c>jornada-signature/v1</c>: the EC P-256 public key that verifies the signatures whose header names its <c>kid</c>. In Key Vault it is the
/// key <c>export-signing-v{n}</c>, which signs without leaving it (BLK-F1-030 part 30b).
/// </summary>
/// <param name="Kid">Its <c>kid</c>: <c>export-signing-v{n}</c> (<see cref="ManifestSignatureV1.IsKid"/>).</param>
/// <param name="X">The x coordinate: 32 bytes, big-endian.</param>
/// <param name="Y">The y coordinate: 32 bytes, big-endian.</param>
public sealed record JwkV1(string Kid, ReadOnlyMemory<byte> X, ReadOnlyMemory<byte> Y)
{
    /// <summary>Whether it is a key of the profile: a <c>kid</c> of the form <c>export-signing-v{n}</c> and a point of P-256 with coordinates of 32 bytes.</summary>
    public bool IsKey() => ManifestSignatureV1.IsKid(Kid) && P256.IsPoint(X.Span, Y.Span);

    internal JsonObject ToJson() => new()
    {
        ["alg"] = ManifestSignatureV1.Algorithm,
        ["crv"] = JwksV1.Curve,
        ["kid"] = Kid,
        ["kty"] = JwksV1.KeyType,
        ["use"] = JwksV1.Use,
        ["x"] = Base64Url.EncodeToString(X.Span),
        ["y"] = Base64Url.EncodeToString(Y.Span),
    };
}

/// <summary>Why bytes are not a JWK Set of <c>jornada-signature/v1</c>. The names are those of the vectors (<c>signature-v1/jwks.json</c>).</summary>
public enum JwksError
{
    /// <summary>The bytes are not JSON under the restrictions of the canonical form (05 §5.3): not UTF-8, a repeated member, a fraction, a nesting
    /// deeper than 64 levels…</summary>
    InvalidJson,

    /// <summary>The JSON is not an object whose member <c>keys</c> is an array of objects.</summary>
    Malformed,

    /// <summary>Two entries have the same <c>kid</c>: a verifier could not say which key it names.</summary>
    DuplicateKid,
}

/// <summary>A JWK Set read from bytes, or why they are not one.</summary>
/// <param name="Jwks">The set, or null when the bytes are not one.</param>
/// <param name="Error">Why they are not one, or null.</param>
public sealed record JwksReading(JwksV1? Jwks, JwksError? Error)
{
    /// <summary>Whether the bytes are a JWK Set.</summary>
    public bool IsValid => Error is null;
}

/// <summary>Bytes that are not a JWK Set of <c>jornada-signature/v1</c>.</summary>
public sealed class JwksFormatException : FormatException
{
    /// <summary>Creates the exception.</summary>
    public JwksFormatException()
        : this(JwksError.Malformed, "The bytes are not a JWK Set.")
    {
    }

    /// <summary>Creates the exception.</summary>
    public JwksFormatException(string message)
        : this(JwksError.Malformed, message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public JwksFormatException(string message, Exception innerException)
        : this(JwksError.Malformed, message, innerException)
    {
    }

    /// <summary>Creates the exception.</summary>
    public JwksFormatException(JwksError error, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Error = error;
    }

    /// <summary>Why the bytes are not a JWK Set.</summary>
    public JwksError Error { get; }
}
