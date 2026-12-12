using System.Buffers.Text;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The generator of the golden vectors of <c>vectors/signature-v1</c> (<c>jornada-signature/v1</c>: <c>manifest.jws</c> and the JWK Set, BLK-F1-030
/// part 30a-2). Every case is built here, deterministically, from the valid manifests of <c>package-v1</c> and the test keys of
/// <see cref="DeterministicEcdsa"/> (RFC 6979, so each signature is the same on every regeneration), and its expected verdict is written here by hand,
/// case by case: the generator refuses to write a case whose verdict is another. <see cref="SignatureGoldenVectorTests"/> checks that the committed
/// files are exactly what this builds, and rewrites them with <c>JORNADA_WRITE_VECTORS=1</c>. The files hold public keys, messages, signatures and
/// verdicts, never a private scalar. The reference verifier in Python recomputes every verdict on its own, with its own P-256.
/// </summary>
internal static class SignatureVectors
{
    private const string Kid1 = "export-signing-v1";
    private const string Kid2 = "export-signing-v2";
    private const string Kid3 = "export-signing-v3";

    // Test keys only (DeterministicEcdsa.PrivateKey): v1 and v2 are the JWK Set of the vectors, v3 is never published, and the attacker's key is the one
    // a token would bring in its own header. Their scalars come from these public labels and never leave this generator; no environment uses them.
    private static readonly BigInteger Key1 = DeterministicEcdsa.PrivateKey("jornada-test-export-signing-v1");
    private static readonly BigInteger Key2 = DeterministicEcdsa.PrivateKey("jornada-test-export-signing-v2");
    private static readonly BigInteger Key3 = DeterministicEcdsa.PrivateKey("jornada-test-export-signing-v3");
    private static readonly BigInteger Attacker = DeterministicEcdsa.PrivateKey("jornada-test-attacker");

    /// <summary>The two files of the vectors, by name.</summary>
    internal static IReadOnlyDictionary<string, JsonObject> Build()
    {
        var published = Text(JwksV1.Create([Jwk(Kid1, Key1), Jwk(Kid2, Key2)]).Canonicalize());
        return new Dictionary<string, JsonObject>(StringComparer.Ordinal)
        {
            ["signature.json"] = Signatures(published),
            ["jwks.json"] = KeySets(published),
        };
    }

    // --- manifest.jws --------------------------------------------------------------------------------------------------------------------------------

    private static JsonObject Signatures(string published)
    {
        var valid = PackageVectors.ValidManifests();
        var payloads = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, text) in valid)
        {
            payloads[name] = text;
        }

        var full = valid[0].Manifest;
        const string Changed = "full with one byte changed";
        const string LineFeed = "full with a final line feed";
        const string Empty = "empty";
        payloads[Changed] = Replace(full, "\"V7Q2-K9M4-XP3D\"", "\"V7Q2-K9M4-XP3E\"");
        payloads[LineFeed] = full + "\n";
        payloads[Empty] = "";

        var cases = new JsonArray();
        var lowAndHigh = new HashSet<bool>();
        void Add(string name, string manifest, string jwks, string jws, SignatureBreak? expected, string? kid = Kid1)
        {
            var named = expected is SignatureBreak.MalformedJws or SignatureBreak.NotCanonicalHeader or SignatureBreak.UnsupportedHeader ? null : kid;
            cases.Add(SignatureCase(name, manifest, payloads[manifest], jwks, jws, expected, named));
            if (expected is null)
            {
                lowAndHigh.Add(IsHighS(Base64Url.DecodeFromChars(jws.Split('.')[2])));
            }
        }

        var header = B64(ManifestSignatureV1.ProtectedHeader(Kid1));
        var signature = Sign(Key1, Kid1, full);
        var jws = header + ".." + B64(signature);
        var r = DeterministicEcdsa.Unsigned(signature.AsSpan(0, 32));
        var s = DeterministicEcdsa.Unsigned(signature.AsSpan(32));
        var n = DeterministicEcdsa.N;
        string With(byte[] bytes) => header + ".." + B64(bytes);
        static byte[] Rs(BigInteger r, BigInteger s) => [.. DeterministicEcdsa.Bytes(r), .. DeterministicEcdsa.Bytes(s)];
        string Jwks(Action<JsonObject> change) => Mutate(published, change);
        static JsonNode V1(JsonObject jwks) => jwks["keys"]![0]!;
        var offCurve = Jwks(node => V1(node)["y"] = B64(DeterministicEcdsa.Bytes(DeterministicEcdsa.Unsigned(Base64Url.DecodeFromChars(V1(node)["y"]!.GetValue<string>())) + 1)));
        var signingInput = ManifestSignatureV1.SigningInput(Kid1, Bytes(full));

        // Valid signatures: every valid manifest of package-v1, both keys of the set, both forms of s.
        foreach (var (name, text) in valid)
        {
            Add($"valid: {name}, signed by v1", name, published, Signed(Kid1, Key1, text), null);
        }

        Add("valid: full, signed by v2 (v1 and v2 published: rotation)", "full", published, Signed(Kid2, Key2, full), null, Kid2);
        Add("valid: full, signed by v1 with s replaced by n - s (a low and a high s both verify)", "full", published, With(Rs(r, n - s)), null);
        Add("valid: an empty payload (the signature does not judge the manifest)", Empty, published, Signed(Kid1, Key1, ""), null);
        Add("valid: a JWK Set with whitespace and its members in another order", "full", Reordered(published), jws, null);
        Add("valid: a JWK Set where v1 has neither alg nor use", "full", Jwks(node => { V1(node).AsObject().Remove("alg"); V1(node).AsObject().Remove("use"); }), jws, null);
        Add("valid: a JWK Set where v2 is off the curve (only the entry named is judged)", "full", Jwks(node => node["keys"]![1]!["y"] = V1(node)["x"]!.GetValue<string>()), jws, null);
        Add(
            "valid: a JWK Set with an RSA key and members the reader ignores",
            "full",
            Jwks(node =>
            {
                node["keys"]!.AsArray().Add(new JsonObject { ["kty"] = "RSA", ["kid"] = "legacy-rsa-1", ["n"] = "sXch", ["e"] = "AQAB" });
                node["issuer"] = "https://verify.jornada.mx";
            }),
            jws,
            null);

        // 1. The compact serialization with the payload detached, in strict base64url.
        var standard = B64(signature).Replace('-', '+').Replace('_', '/');
        Require(standard != B64(signature), "the signature of v1 over full has a - or a _ in base64url");
        Add("a final line feed", "full", published, jws + "\n", SignatureBreak.MalformedJws);
        Add("a final CRLF", "full", published, jws + "\r\n", SignatureBreak.MalformedJws);
        Add("a space before", "full", published, " " + jws, SignatureBreak.MalformedJws);
        Add("a BOM before", "full", published, "\uFEFF" + jws, SignatureBreak.MalformedJws);
        Add("the payload attached (not detached)", "full", published, header + "." + B64(Bytes(full)) + "." + B64(signature), SignatureBreak.MalformedJws);
        Add("one dot: header.signature", "full", published, header + "." + B64(signature), SignatureBreak.MalformedJws);
        Add("three dots", "full", published, header + "..." + B64(signature), SignatureBreak.MalformedJws);
        Add("a fourth segment", "full", published, jws + ".", SignatureBreak.MalformedJws);
        Add("the header with its padding (=)", "full", published, header + "=.." + B64(signature), SignatureBreak.MalformedJws);
        Add("the signature with its padding (==)", "full", published, jws + "==", SignatureBreak.MalformedJws);
        Add("the signature in standard base64 (+ and /)", "full", published, header + ".." + standard, SignatureBreak.MalformedJws);
        Add("bits beyond the bytes in the last character of the header", "full", published, ExtraBits(header) + ".." + B64(signature), SignatureBreak.MalformedJws);
        Add("bits beyond the bytes in the last character of the signature", "full", published, header + ".." + ExtraBits(B64(signature)), SignatureBreak.MalformedJws);
        Add("a header of 4k+1 characters", "full", published, header + "AA.." + B64(signature), SignatureBreak.MalformedJws);
        Add("a character outside ASCII", "full", published, jws + "\u00e9", SignatureBreak.MalformedJws);
        Add(
            "the JSON serialization (RFC 7515 §7.2)",
            "full",
            published,
            Canonical(new JsonObject { ["protected"] = header, ["signature"] = B64(signature) }),
            SignatureBreak.MalformedJws);
        Add("an empty file", "full", published, "", SignatureBreak.MalformedJws);

        // 2. The header in its canonical form. Each one carries a true signature of v1 over its own signing input: only the header is wrong.
        Add("a header with whitespace", "full", published, SignedRaw("{\"alg\": \"ES256\", \"kid\": \"export-signing-v1\"}", Key1, full), SignatureBreak.NotCanonicalHeader);
        Add("a header with its members in another order", "full", published, SignedRaw("{\"kid\":\"export-signing-v1\",\"alg\":\"ES256\"}", Key1, full), SignatureBreak.NotCanonicalHeader);
        Add("a header with escapes the canonical form does not write", "full", published, SignedRaw("{\"alg\":\"ES\\u0032\\u0035\\u0036\",\"kid\":\"export-signing-v1\"}", Key1, full), SignatureBreak.NotCanonicalHeader);
        Add("a header with a final line feed", "full", published, SignedRaw("{\"alg\":\"ES256\",\"kid\":\"export-signing-v1\"}\n", Key1, full), SignatureBreak.NotCanonicalHeader);
        Add("a header with alg twice (HS256, then ES256)", "full", published, SignedRaw("{\"alg\":\"HS256\",\"alg\":\"ES256\",\"kid\":\"export-signing-v1\"}", Key1, full), SignatureBreak.NotCanonicalHeader);
        Add("a header that is not JSON", "full", published, SignedRaw("not a header", Key1, full), SignatureBreak.NotCanonicalHeader);
        Add("an empty header", "full", published, ".." + B64(signature), SignatureBreak.NotCanonicalHeader);

        // 3. Exactly {"alg":"ES256","kid":"export-signing-v{n}"}: the key comes only from the JWK Set.
        string Header(Action<JsonObject> change)
        {
            var node = new JsonObject { ["alg"] = "ES256", ["kid"] = Kid1 };
            change(node);
            return Canonical(node);
        }

        var (attackerX, attackerY) = DeterministicEcdsa.PublicKey(Attacker);
        var attackerJwk = new JsonObject { ["crv"] = "P-256", ["kty"] = "EC", ["x"] = B64(attackerX), ["y"] = B64(attackerY) };
        var noneHeader = Header(node => node["alg"] = "none");
        var hs256Header = B64(Bytes(Header(node => node["alg"] = "HS256")));
        var v1Jwk = Canonical(JsonNode.Parse(published)!["keys"]![0]!.DeepClone());
        var b64Header = Header(node => { node["b64"] = false; node["crit"] = new JsonArray("b64"); });
        Add("alg none, without a signature", "full", published, B64(Bytes(noneHeader)) + "..", SignatureBreak.UnsupportedHeader);
        Add(
            "alg HS256, an HMAC keyed by the JWK of v1 (algorithm confusion)",
            "full",
            published,
            hs256Header + ".." + B64(HMACSHA256.HashData(Bytes(v1Jwk), Encoding.ASCII.GetBytes(hs256Header + "." + B64(Bytes(full))))),
            SignatureBreak.UnsupportedHeader);
        Add("alg ES384", "full", published, SignedRaw(Header(node => node["alg"] = "ES384"), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("alg RS256", "full", published, SignedRaw(Header(node => node["alg"] = "RS256"), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("alg es256 in lowercase", "full", published, SignedRaw(Header(node => node["alg"] = "es256"), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("alg null", "full", published, SignedRaw(Header(node => node["alg"] = null), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("with typ JOSE", "full", published, SignedRaw(Header(node => node["typ"] = "JOSE"), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("with cty json", "full", published, SignedRaw(Header(node => node["cty"] = "json"), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("with crit", "full", published, SignedRaw(Header(node => { node["crit"] = new JsonArray("exp"); node["exp"] = 1; }), Key1, full), SignatureBreak.UnsupportedHeader);
        Add(
            "with b64 false (RFC 7797), signed over the unencoded payload",
            "full",
            published,
            B64(Bytes(b64Header)) + ".." + B64(DeterministicEcdsa.Sign(Key1, [.. Encoding.ASCII.GetBytes(B64(Bytes(b64Header)) + "."), .. Bytes(full)])),
            SignatureBreak.UnsupportedHeader);
        Add("with the key of an attacker in jwk (key injection), signed by it", "full", published, SignedRaw(Header(node => node["jwk"] = attackerJwk.DeepClone()), Attacker, full), SignatureBreak.UnsupportedHeader);
        Add("with jku, signed by an attacker", "full", published, SignedRaw(Header(node => node["jku"] = "https://attacker.example/jwks.json"), Attacker, full), SignatureBreak.UnsupportedHeader);
        Add("with x5u, signed by an attacker", "full", published, SignedRaw(Header(node => node["x5u"] = "https://attacker.example/cert.pem"), Attacker, full), SignatureBreak.UnsupportedHeader);
        Add("with x5c, signed by an attacker", "full", published, SignedRaw(Header(node => node["x5c"] = new JsonArray("bm90IGEgY2VydGlmaWNhdGU=")), Attacker, full), SignatureBreak.UnsupportedHeader);
        Add("without kid", "full", published, SignedRaw(Header(node => node.Remove("kid")), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("without alg", "full", published, SignedRaw(Header(node => node.Remove("alg")), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("kid export-signing-v0", "full", published, SignedRaw(Header(node => node["kid"] = "export-signing-v0"), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("kid export-signing-v01 (a leading zero)", "full", published, SignedRaw(Header(node => node["kid"] = "export-signing-v01"), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("kid of a version of ten digits", "full", published, SignedRaw(Header(node => node["kid"] = "export-signing-v1000000000"), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("kid in uppercase", "full", published, SignedRaw(Header(node => node["kid"] = "EXPORT-SIGNING-V1"), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("kid with another prefix", "full", published, SignedRaw(Header(node => node["kid"] = "signing-v1"), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("kid with a final space", "full", published, SignedRaw(Header(node => node["kid"] = Kid1 + " "), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("kid as a number", "full", published, SignedRaw(Header(node => node["kid"] = 1), Key1, full), SignatureBreak.UnsupportedHeader);
        Add("a header that is an array", "full", published, SignedRaw("[\"ES256\",\"export-signing-v1\"]", Key1, full), SignatureBreak.UnsupportedHeader);
        Add("a header that is a string", "full", published, SignedRaw("\"ES256\"", Key1, full), SignatureBreak.UnsupportedHeader);

        // 4. Sixty-four bytes, r and s in [1, n - 1].
        Add("a signature of 63 bytes", "full", published, With(signature[..63]), SignatureBreak.MalformedSignature);
        Add("a signature of 65 bytes", "full", published, With([.. signature, 0]), SignatureBreak.MalformedSignature);
        Add("an empty signature", "full", published, header + "..", SignatureBreak.MalformedSignature);
        Add("the signature in DER (ASN.1), as OpenSSL writes it", "full", published, With(Der(signature, Key1, signingInput)), SignatureBreak.MalformedSignature);
        Add("r = 0", "full", published, With(Rs(0, s)), SignatureBreak.MalformedSignature);
        Add("s = 0", "full", published, With(Rs(r, 0)), SignatureBreak.MalformedSignature);
        Add("r = n", "full", published, With(Rs(n, s)), SignatureBreak.MalformedSignature);
        Add("s = n", "full", published, With(Rs(r, n)), SignatureBreak.MalformedSignature);
        Add("r = 2^256 - 1", "full", published, With(Rs((BigInteger.One << 256) - 1, s)), SignatureBreak.MalformedSignature);
        Add("s = n + 1 (1 modulo n)", "full", published, With(Rs(r, n + 1)), SignatureBreak.MalformedSignature);

        // 5. The kid in the JWK Set, and its entry exactly a key of the profile.
        Add("signed by v3, which is not published", "full", published, Signed(Kid3, Key3, full), SignatureBreak.UnknownKid, Kid3);
        Add("signed by v1, with a JWK Set that lists only v2", "full", Jwks(node => node["keys"]!.AsArray().RemoveAt(0)), jws, SignatureBreak.UnknownKid);
        Add("signed by v1, with an empty JWK Set", "full", "{\"keys\":[]}", jws, SignatureBreak.UnknownKid);
        Add("signed by v1, with a JWK Set that names it in another case", "full", Jwks(node => V1(node)["kid"] = "Export-Signing-v1"), jws, SignatureBreak.UnknownKid);
        Add("signed by v1, with a JWK Set where v1 has no kid", "full", Jwks(node => V1(node).AsObject().Remove("kid")), jws, SignatureBreak.UnknownKid);
        Add("v1 off the curve (y + 1)", "full", offCurve, jws, SignatureBreak.MalformedKey);
        Add("v1 with an x of 31 bytes", "full", Jwks(node => V1(node)["x"] = B64(Base64Url.DecodeFromChars(V1(node)["x"]!.GetValue<string>()).AsSpan(1))), jws, SignatureBreak.MalformedKey);
        Add("v1 with an x of 33 bytes (a leading zero)", "full", Jwks(node => V1(node)["x"] = B64([0, .. Base64Url.DecodeFromChars(V1(node)["x"]!.GetValue<string>())])), jws, SignatureBreak.MalformedKey);
        Add("v1 with crv P-384", "full", Jwks(node => V1(node)["crv"] = "P-384"), jws, SignatureBreak.MalformedKey);
        Add("v1 with kty RSA", "full", Jwks(node => V1(node)["kty"] = "RSA"), jws, SignatureBreak.MalformedKey);
        Add("v1 with a member d (a private key in the set; not the one of v1)", "full", Jwks(node => V1(node)["d"] = B64(SHA256.HashData(Bytes("not a private key")))), jws, SignatureBreak.MalformedKey);
        Add("v1 with alg ES384", "full", Jwks(node => V1(node)["alg"] = "ES384"), jws, SignatureBreak.MalformedKey);
        Add("v1 with use enc", "full", Jwks(node => V1(node)["use"] = "enc"), jws, SignatureBreak.MalformedKey);
        Add("v1 with key_ops", "full", Jwks(node => V1(node)["key_ops"] = new JsonArray("verify")), jws, SignatureBreak.MalformedKey);
        Add("v1 with x padded (=)", "full", Jwks(node => V1(node)["x"] = V1(node)["x"]!.GetValue<string>() + "="), jws, SignatureBreak.MalformedKey);
        Add("v1 with bits beyond the bytes in x", "full", Jwks(node => V1(node)["x"] = ExtraBits(V1(node)["x"]!.GetValue<string>())), jws, SignatureBreak.MalformedKey);
        Add("v1 with x as a number", "full", Jwks(node => V1(node)["x"] = 1), jws, SignatureBreak.MalformedKey);
        Add("v1 without y", "full", Jwks(node => V1(node).AsObject().Remove("y")), jws, SignatureBreak.MalformedKey);

        // 6. ECDSA over the signing input.
        Add("full with one byte changed", Changed, published, jws, SignatureBreak.BadSignature);
        Add("full with a final line feed", LineFeed, published, jws, SignatureBreak.BadSignature);
        Add("minimal with the signature of full", "minimal", published, jws, SignatureBreak.BadSignature);
        Add("signed by v2 with the kid of v1", "full", published, With(Sign(Key2, Kid1, full)), SignatureBreak.BadSignature);
        Add("signed by v3 with the kid of v1", "full", published, With(Sign(Key3, Kid1, full)), SignatureBreak.BadSignature);
        Add("signed by an attacker with the kid of v1", "full", published, With(Sign(Attacker, Kid1, full)), SignatureBreak.BadSignature);
        Add(
            "the kid of v2 on a signature of v1 over the input of v2",
            "full",
            published,
            B64(ManifestSignatureV1.ProtectedHeader(Kid2)) + ".." + B64(DeterministicEcdsa.Sign(Key1, ManifestSignatureV1.SigningInput(Kid2, Bytes(full)))),
            SignatureBreak.BadSignature,
            Kid2);
        Add("r and s swapped", "full", published, With(Rs(s, r)), SignatureBreak.BadSignature);
        Add("r of full with the s of minimal", "full", published, With([.. signature[..32], .. Sign(Key1, Kid1, payloads["minimal"])[32..]]), SignatureBreak.BadSignature);
        Add("signed over the manifest alone, not the signing input", "full", published, With(DeterministicEcdsa.Sign(Key1, Bytes(full))), SignatureBreak.BadSignature);
        Add("signed over the unencoded payload (RFC 7797) with the header of the profile", "full", published, With(DeterministicEcdsa.Sign(Key1, [.. Encoding.ASCII.GetBytes(header + "."), .. Bytes(full)])), SignatureBreak.BadSignature);
        Add("the digest signed as a message (SHA-256 twice)", "full", published, With(DeterministicEcdsa.Sign(Key1, SHA256.HashData(signingInput))), SignatureBreak.BadSignature);
        Add("v1 published as its opposite point (x, p - y)", "full", Jwks(node => V1(node)["y"] = B64(DeterministicEcdsa.Bytes(DeterministicEcdsa.P - DeterministicEcdsa.Unsigned(Base64Url.DecodeFromChars(V1(node)["y"]!.GetValue<string>()))))), jws, SignatureBreak.BadSignature);
        Add("v1 published with the key of v2", "full", Jwks(node => { V1(node)["x"] = node["keys"]![1]!["x"]!.GetValue<string>(); V1(node)["y"] = node["keys"]![1]!["y"]!.GetValue<string>(); }), jws, SignatureBreak.BadSignature);

        // Two faults at once: the first check that fails is the verdict.
        Add("a final line feed and alg none", "full", published, B64(Bytes(noneHeader)) + "..\n", SignatureBreak.MalformedJws);
        Add("a header with whitespace and alg none", "full", published, B64(Bytes("{\"alg\": \"none\", \"kid\": \"export-signing-v1\"}")) + "..", SignatureBreak.NotCanonicalHeader);
        Add("typ JOSE and a kid that is not published", "full", published, SignedRaw(Header(node => { node["kid"] = Kid3; node["typ"] = "JOSE"; }), Key3, full), SignatureBreak.UnsupportedHeader);
        Add("r = 0 and a kid that is not published", "full", published, B64(ManifestSignatureV1.ProtectedHeader(Kid3)) + ".." + B64(Rs(0, s)), SignatureBreak.MalformedSignature, Kid3);
        Add("s = n and v1 off the curve", "full", offCurve, With(Rs(r, n)), SignatureBreak.MalformedSignature);
        Add("a kid that is not published and a changed manifest", Changed, published, Signed(Kid3, Key3, full), SignatureBreak.UnknownKid, Kid3);
        Add("v1 off the curve and a changed manifest", Changed, offCurve, jws, SignatureBreak.MalformedKey);

        Require(lowAndHigh.Count == 2, "the valid signatures have both a low and a high s");
        var manifests = new JsonObject();
        foreach (var (name, text) in payloads)
        {
            manifests[name] = text;
        }

        return new JsonObject
        {
            ["spec"] = ManifestSignatureV1.Specification,
            ["description"] =
                "Firmas manifest.jws (BLK-F1-030, ADR-IMP-011): JWS compacto con la carga separada (RFC 7515 apéndice F), ES256 con r || s de 64 "
                + "bytes, sobre ASCII(BASE64URL(header) '.' BASE64URL(manifest.json)). 'jwks': el JWK Set publicado de los vectores (export-signing-v1 "
                + "y export-signing-v2, llaves de prueba derivadas de etiquetas públicas; los archivos nunca llevan un escalar privado). 'manifests': los "
                + "bytes que se firman, por nombre: los manifiestos válidos de package-v1/manifest.json y algunas alteraciones. 'cases': un manifest.jws "
                + "('jws'), el manifiesto por nombre ('manifest') y el JWK Set ('jwks') contra el que se verifica, con su primera ruptura ('break' null "
                + "si verifica) y el kid del encabezado ('kid', null mientras el encabezado no es del perfil), en el orden de ManifestSignatureV1.Verify: "
                + "MalformedJws, NotCanonicalHeader, UnsupportedHeader, MalformedSignature, UnknownKid, MalformedKey y BadSignature. Las firmas son "
                + "deterministas (RFC 6979) y los encabezados alterados llevan una firma verdadera sobre su propia entrada.",
            ["jwks"] = published,
            ["manifests"] = manifests,
            ["cases"] = cases,
        };
    }

    private static JsonObject SignatureCase(string name, string manifestName, string manifest, string jwks, string jws, SignatureBreak? expected, string? kid)
    {
        var verdict = ManifestSignatureV1.Verify(Bytes(jws), Bytes(manifest), JwksV1.Parse(Bytes(jwks)));
        if (verdict.Break != expected || verdict.Kid != kid)
        {
            throw new InvalidOperationException(
                $"The signature case '{name}' gives {verdict.Break?.ToString() ?? "a valid signature"} with kid {verdict.Kid ?? "null"}, not "
                + $"{expected?.ToString() ?? "a valid signature"} with kid {kid ?? "null"}.");
        }

        return new JsonObject
        {
            ["name"] = name,
            ["manifest"] = manifestName,
            ["jwks"] = jwks,
            ["jws"] = jws,
            ["expected"] = new JsonObject { ["break"] = expected?.ToString(), ["kid"] = kid },
        };
    }

    // --- The JWK Set ---------------------------------------------------------------------------------------------------------------------------------

    private static JsonObject KeySets(string published)
    {
        var cases = new JsonArray();
        void Add(string name, string jwks, JwksError? expected, string[]? keys = null, string[]? kids = null) =>
            cases.Add(KeySetCase(name, jwks, expected, keys, kids));
        void Read(string name, string jwks, string[] keys, string[] kids) => Add(name, jwks, null, keys, kids);
        string Jwks(Action<JsonObject> change) => Mutate(published, change);
        static JsonNode V1(JsonObject jwks) => jwks["keys"]![0]!;
        string[] both = [Kid1, Kid2];
        string[] second = [Kid2];
        var small = DeterministicEcdsa.PointFrom(1);
        var v3 = new JsonObject { ["alg"] = "ES256", ["crv"] = "P-256", ["kid"] = Kid3, ["kty"] = "EC", ["use"] = "sig", ["x"] = B64(small.X), ["y"] = B64(small.Y) };
        var smallX = DeterministicEcdsa.Unsigned(small.X);
        Require(smallX + DeterministicEcdsa.P < BigInteger.One << 256, "the x of the small point plus p fits in 32 bytes");

        // Sets the reader accepts, and the keys of the profile among their entries.
        Read("published: v1 and v2", published, both, both);
        Read("with whitespace and the members in another order", Reordered(published), both, both);
        Read("v2 before v1", Jwks(node => Reverse(node["keys"]!)), both, both);
        Read("with members of the set the reader ignores", Jwks(node => { node["issuer"] = "https://verify.jornada.mx"; node["cacheSeconds"] = 3600; }), both, both);
        Read("with an RSA key of another kid", Jwks(node => node["keys"]!.AsArray().Add(new JsonObject { ["kty"] = "RSA", ["kid"] = "legacy-rsa-1", ["n"] = "sXch", ["e"] = "AQAB" })), both, [Kid1, Kid2, "legacy-rsa-1"]);
        Read("with a P-384 key of another kid", Jwks(node => node["keys"]!.AsArray().Add(new JsonObject { ["kty"] = "EC", ["crv"] = "P-384", ["kid"] = "export-signing-p384", ["x"] = "AA", ["y"] = "AA" })), both, ["export-signing-p384", Kid1, Kid2]);
        Read("with an entry without kid", Jwks(node => node["keys"]!.AsArray().Add(new JsonObject { ["kty"] = "oct", ["k"] = "c2VjcmV0" })), both, both);
        Read("with an entry whose kid is a number", Jwks(node => node["keys"]!.AsArray().Add(new JsonObject { ["kty"] = "EC", ["kid"] = 3 })), both, both);
        Read("with an entry whose kid is null", Jwks(node => node["keys"]!.AsArray().Add(new JsonObject { ["kty"] = "EC", ["kid"] = null })), both, both);
        Read("an empty set", "{\"keys\":[]}", [], []);
        Read("v1 without alg and use", Jwks(node => { V1(node).AsObject().Remove("alg"); V1(node).AsObject().Remove("use"); }), both, both);
        Read("v1 with its kid escaped in the JSON", Replace(published, "\"kid\":\"export-signing-v1\"", "\"kid\":\"export-signing-v\\u0031\""), both, both);
        Read("v3 with an x below 2^224", Jwks(node => node["keys"]!.AsArray().Add(v3.DeepClone())), [Kid1, Kid2, Kid3], [Kid1, Kid2, Kid3]);
        Read("v1 as its opposite point (x, p - y): another key of the curve", Jwks(node => V1(node)["y"] = B64(DeterministicEcdsa.Bytes(DeterministicEcdsa.P - DeterministicEcdsa.Unsigned(Base64Url.DecodeFromChars(V1(node)["y"]!.GetValue<string>()))))), both, both);

        // Entries that are listed but are not keys of the profile: a signature that names them is MalformedKey.
        void NotKey(string name, Action<JsonObject> change) => Read(name, Jwks(change), second, both);
        NotKey("v1 with alg ES384", node => V1(node)["alg"] = "ES384");
        NotKey("v1 with alg none", node => V1(node)["alg"] = "none");
        NotKey("v1 with use enc", node => V1(node)["use"] = "enc");
        NotKey("v1 with key_ops", node => V1(node)["key_ops"] = new JsonArray("verify"));
        NotKey("v1 with a member d (not the one of v1)", node => V1(node)["d"] = B64(SHA256.HashData(Bytes("not a private key"))));
        NotKey("v1 with x5c", node => V1(node)["x5c"] = new JsonArray("bm90IGEgY2VydGlmaWNhdGU="));
        NotKey("v1 with kty RSA", node => V1(node)["kty"] = "RSA");
        NotKey("v1 with kty null", node => V1(node)["kty"] = null);
        NotKey("v1 with crv P-384", node => V1(node)["crv"] = "P-384");
        NotKey("v1 with crv p-256 in lowercase", node => V1(node)["crv"] = "p-256");
        NotKey("v1 with alg as a number", node => V1(node)["alg"] = 7);
        NotKey("v1 without crv", node => V1(node).AsObject().Remove("crv"));
        NotKey("v1 without x", node => V1(node).AsObject().Remove("x"));
        NotKey("v1 with x as a number", node => V1(node)["x"] = 1);
        NotKey("v1 with an x of 31 bytes", node => V1(node)["x"] = B64(Base64Url.DecodeFromChars(V1(node)["x"]!.GetValue<string>()).AsSpan(1)));
        NotKey("v1 with an x of 33 bytes (a leading zero)", node => V1(node)["x"] = B64([0, .. Base64Url.DecodeFromChars(V1(node)["x"]!.GetValue<string>())]));
        NotKey("v1 with x padded (=)", node => V1(node)["x"] = V1(node)["x"]!.GetValue<string>() + "=");
        NotKey("v1 with bits beyond the bytes in x", node => V1(node)["x"] = ExtraBits(V1(node)["x"]!.GetValue<string>()));
        NotKey("v1 with bits beyond the bytes in y", node => V1(node)["y"] = ExtraBits(V1(node)["y"]!.GetValue<string>()));
        NotKey("v1 with a + in x (standard base64)", node => V1(node)["x"] = "+" + V1(node)["x"]!.GetValue<string>()[1..]);
        NotKey("v1 with a space in x", node => V1(node)["x"] = " " + V1(node)["x"]!.GetValue<string>()[1..]);
        NotKey("v1 off the curve (y + 1)", node => V1(node)["y"] = B64(DeterministicEcdsa.Bytes(DeterministicEcdsa.Unsigned(Base64Url.DecodeFromChars(V1(node)["y"]!.GetValue<string>())) + 1)));
        NotKey("v1 with x and y swapped", node =>
        {
            var x = V1(node)["x"]!.GetValue<string>();
            V1(node)["x"] = V1(node)["y"]!.GetValue<string>();
            V1(node)["y"] = x;
        });
        NotKey("v1 with x and y zero", node => { V1(node)["x"] = B64(new byte[32]); V1(node)["y"] = B64(new byte[32]); });
        NotKey("v1 with x = p", node => V1(node)["x"] = B64(DeterministicEcdsa.Bytes(DeterministicEcdsa.P)));
        Read("v1 with a kid in uppercase", Jwks(node => V1(node)["kid"] = "EXPORT-SIGNING-V1"), second, ["EXPORT-SIGNING-V1", Kid2]);
        Read(
            "v3 with its x written as x + p (the same point if the coordinate were reduced)",
            Jwks(node =>
            {
                var entry = v3.DeepClone();
                entry["x"] = B64(DeterministicEcdsa.Bytes(smallX + DeterministicEcdsa.P));
                node["keys"]!.AsArray().Add(entry);
            }),
            both,
            [Kid1, Kid2, Kid3]);

        // Bytes that are not JSON under the restrictions of the canonical form.
        Add("not JSON", "not a key set", JwksError.InvalidJson);
        Add("an empty file", "", JwksError.InvalidJson);
        Add("a BOM before the set", "\uFEFF" + published, JwksError.InvalidJson);
        Add("x twice in v1", Replace(published, "\"use\":\"sig\",\"x\":", "\"use\":\"sig\",\"x\":\"AA\",\"x\":", first: true), JwksError.InvalidJson);
        Add("keys twice", Replace(published, "{\"keys\":", "{\"keys\":[],\"keys\":"), JwksError.InvalidJson);
        Add("a fraction in a member the reader ignores", Replace(published, "{\"keys\":", "{\"cacheSeconds\":1.5,\"keys\":"), JwksError.InvalidJson);
        Add("an integer above 2^53-1 in a member the reader ignores", Replace(published, "{\"keys\":", "{\"cacheSeconds\":9007199254740992,\"keys\":"), JwksError.InvalidJson);
        Add("a member name outside ASCII", Replace(published, "{\"keys\":", "{\"a\u00f1o\":1,\"keys\":"), JwksError.InvalidJson);
        Add("a lone surrogate in a member the reader ignores", Replace(published, "{\"keys\":", "{\"note\":\"\\ud800\",\"keys\":"), JwksError.InvalidJson);
        Add("65 levels in a member the reader ignores", Replace(published, "{\"keys\":", "{\"deep\":" + new string('[', 64) + new string(']', 64) + ",\"keys\":"), JwksError.InvalidJson);
        Add("two JSON values", published + "{}", JwksError.InvalidJson);

        // JSON that is not an object with an array of objects in keys.
        Add("an array of keys, not a set", Canonical(JsonNode.Parse(published)!["keys"]!.DeepClone()), JwksError.Malformed);
        Add("a string", "\"export-signing-v1\"", JwksError.Malformed);
        Add("null", "null", JwksError.Malformed);
        Add("without keys", "{\"key\":[]}", JwksError.Malformed);
        Add("keys as an object", Jwks(node => node["keys"] = node["keys"]![0]!.DeepClone()), JwksError.Malformed);
        Add("keys null", "{\"keys\":null}", JwksError.Malformed);
        Add("an entry that is a string", Jwks(node => node["keys"]!.AsArray().Add("export-signing-v3")), JwksError.Malformed);
        Add("an entry that is null", Jwks(node => node["keys"]!.AsArray().Add(null)), JwksError.Malformed);
        Add("an entry that is an array", Jwks(node => node["keys"]!.AsArray().Add(new JsonArray())), JwksError.Malformed);

        // Two entries with the same kid.
        Add("v1 twice", Jwks(node => node["keys"]!.AsArray().Add(V1(node).DeepClone())), JwksError.DuplicateKid);
        Add("v1 as an EC key and as an RSA key", Jwks(node => node["keys"]!.AsArray().Add(new JsonObject { ["kty"] = "RSA", ["kid"] = Kid1, ["n"] = "sXch", ["e"] = "AQAB" })), JwksError.DuplicateKid);
        Add("v1 twice, the second one off the curve", Jwks(node => { var copy = V1(node).DeepClone(); copy["y"] = copy["x"]!.GetValue<string>(); node["keys"]!.AsArray().Add(copy); }), JwksError.DuplicateKid);
        Add("two entries that are not keys with the same kid", Jwks(node => { node["keys"]!.AsArray().Add(new JsonObject { ["kty"] = "oct", ["kid"] = "a" }); node["keys"]!.AsArray().Add(new JsonObject { ["kty"] = "oct", ["kid"] = "a" }); }), JwksError.DuplicateKid);
        Add("v1 twice, once with its kid escaped", Replace(Jwks(node => node["keys"]!.AsArray().Add(V1(node).DeepClone())), "\"kid\":\"export-signing-v1\"", "\"kid\":\"export-signing-v\\u0031\"", first: true), JwksError.DuplicateKid);

        // Two faults at once.
        Add("a fraction and v1 twice", Replace(Jwks(node => node["keys"]!.AsArray().Add(V1(node).DeepClone())), "{\"keys\":", "{\"cacheSeconds\":1.5,\"keys\":"), JwksError.InvalidJson);
        Add("an entry that is a string and v1 twice", Jwks(node => { node["keys"]!.AsArray().Add(V1(node).DeepClone()); node["keys"]!.AsArray().Add("x"); }), JwksError.Malformed);

        return new JsonObject
        {
            ["spec"] = ManifestSignatureV1.Specification + " jwks",
            ["description"] =
                "JWK Sets (BLK-F1-030, ADR-IMP-011) con su lectura: 'error' (null si el lector lo acepta; si no, InvalidJson: no es JSON con las "
                + "restricciones de la forma canónica; Malformed: no es un objeto con 'keys' arreglo de objetos; DuplicateKid: dos entradas con el mismo "
                + "kid), 'kids' (el kid de cada entrada que lo tiene como texto, en orden ordinal) y 'keys' (los kid de las entradas que son exactamente "
                + "una llave del perfil: EC P-256 para ES256 con kid export-signing-v{n}, solo kty, crv, kid, x, y y opcionalmente alg ES256 y use sig, "
                + "x e y de 32 bytes en base64url estricto, menores que p y en la curva). Una firma que nombra un kid listado que no es llave da "
                + "MalformedKey. Cada caso cambia el JWK Set publicado de signature.json.",
            ["cases"] = cases,
        };
    }

    private static JsonObject KeySetCase(string name, string jwks, JwksError? expected, string[]? keys, string[]? kids)
    {
        var reading = JwksV1.Read(Bytes(jwks));
        var readKeys = reading.Jwks?.Keys.Select(static key => key.Kid).ToArray();
        var readKids = reading.Jwks?.Kids.ToArray();
        if (reading.Error != expected || !Same(readKeys, keys) || !Same(readKids, kids))
        {
            throw new InvalidOperationException(
                $"The JWK Set case '{name}' gives {reading.Error?.ToString() ?? "a set"} with keys [{string.Join(", ", readKeys ?? [])}] and kids "
                + $"[{string.Join(", ", readKids ?? [])}], not {expected?.ToString() ?? "a set"} with keys [{string.Join(", ", keys ?? [])}] and kids "
                + $"[{string.Join(", ", kids ?? [])}].");
        }

        return new JsonObject
        {
            ["name"] = name,
            ["jwks"] = jwks,
            ["expected"] = new JsonObject
            {
                ["error"] = expected?.ToString(),
                ["keys"] = keys is null ? null : new JsonArray([.. keys.Select(static kid => (JsonNode)kid)]),
                ["kids"] = kids is null ? null : new JsonArray([.. kids.Select(static kid => (JsonNode)kid)]),
            },
        };

        static bool Same(string[]? left, string[]? right) => left is null ? right is null : right is not null && left.SequenceEqual(right, StringComparer.Ordinal);
    }

    // --- Helpers -------------------------------------------------------------------------------------------------------------------------------------

    private static JwkV1 Jwk(string kid, BigInteger privateKey)
    {
        var (x, y) = DeterministicEcdsa.PublicKey(privateKey);
        return new JwkV1(kid, x, y);
    }

    private static byte[] Sign(BigInteger privateKey, string kid, string manifest) =>
        DeterministicEcdsa.Sign(privateKey, ManifestSignatureV1.SigningInput(kid, Bytes(manifest)));

    private static string Signed(string kid, BigInteger privateKey, string manifest) =>
        Text(new ManifestSignatureV1(kid, Sign(privateKey, kid, manifest)).Canonicalize());

    // A JWS whose header is the text given, with a true ES256 signature of the key over its own signing input.
    private static string SignedRaw(string header, BigInteger privateKey, string manifest)
    {
        var encoded = B64(Bytes(header));
        return encoded + ".." + B64(DeterministicEcdsa.Sign(privateKey, Encoding.ASCII.GetBytes(encoded + "." + B64(Bytes(manifest)))));
    }

    // The same r and s as SEQUENCE { INTEGER r, INTEGER s } (RFC 3279 §2.2.3), checked against the platform so that the case is truly that signature.
    private static byte[] Der(byte[] signature, BigInteger privateKey, byte[] signingInput)
    {
        static byte[] Integer(ReadOnlySpan<byte> value)
        {
            var start = 0;
            while (start < value.Length - 1 && value[start] == 0)
            {
                start++;
            }

            byte[] digits = (value[start] & 0x80) != 0 ? [0, .. value[start..]] : value[start..].ToArray();
            return [0x02, (byte)digits.Length, .. digits];
        }

        byte[] body = [.. Integer(signature.AsSpan(0, 32)), .. Integer(signature.AsSpan(32))];
        byte[] der = [0x30, (byte)body.Length, .. body];
        var (x, y) = DeterministicEcdsa.PublicKey(privateKey);
        using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = x, Y = y } });
        Require(key.VerifyData(signingInput, der, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence), "the DER form verifies with the platform");
        return der;
    }

    // The last character of a strict base64url text with one of the bits beyond the bytes set: the same bytes to a lenient decoder.
    private static string ExtraBits(string text)
    {
        const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        Require(text.Length % 4 is 2 or 3, "the text has bits beyond its bytes");
        return text[..^1] + Alphabet[Alphabet.IndexOf(text[^1], StringComparison.Ordinal) | 1];
    }

    private static bool IsHighS(byte[] signature) => DeterministicEcdsa.Unsigned(signature.AsSpan(32)) > DeterministicEcdsa.N / 2;

    // The text with every object written with its members in reverse order, indented: the same JSON in other bytes.
    private static string Reordered(string text)
    {
        static JsonNode? Reverse(JsonNode? node) => node switch
        {
            JsonObject members => new JsonObject(members.Reverse().Select(static member => KeyValuePair.Create(member.Key, Reverse(member.Value)))),
            JsonArray items => new JsonArray([.. items.Select(Reverse)]),
            _ => node?.DeepClone(),
        };

        return Reverse(JsonNode.Parse(text))!.ToJsonString(PackageVectors.Format);
    }

    private static void Reverse(JsonNode list)
    {
        var items = list.AsArray().Select(static item => item?.DeepClone()).Reverse().ToList();
        list.AsArray().Clear();
        foreach (var item in items)
        {
            list.AsArray().Add(item);
        }
    }

    private static string Replace(string text, string old, string replacement, bool first = false)
    {
        var index = text.IndexOf(old, StringComparison.Ordinal);
        Require(index >= 0 && (first || text.IndexOf(old, index + 1, StringComparison.Ordinal) < 0), $"the text has {old} {(first ? "at least" : "exactly")} once");
        return text[..index] + replacement + text[(index + old.Length)..];
    }

    private static void Require(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"The vectors of the signature need that {what}.");
        }
    }

    private static string Mutate(string text, Action<JsonObject> change)
    {
        var node = JsonNode.Parse(text)!.AsObject();
        change(node);
        return Canonical(node);
    }

    private static string Canonical(JsonNode node) => Text(Jcs.Canonicalize(node));

    private static string B64(ReadOnlySpan<byte> bytes) => Base64Url.EncodeToString(bytes);

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);
}
