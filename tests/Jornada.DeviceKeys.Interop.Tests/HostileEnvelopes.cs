using Jornada.DeviceKeys.Interop.Tests.Reference;

namespace Jornada.DeviceKeys.Interop.Tests;

/// <summary>
/// One envelope outside the restricted JCS profile that carries values recognizable in any message (coordinates, long integers,
/// names used as keys). Used to prove that no error repeats a value of the envelope, as the TypeScript side proves in
/// <c>packages/device-keys/src/__tests__/jcs.test.ts</c> ("reports the path of the problem and never the value").
/// </summary>
/// <param name="Name">Short label that names the case in a failure message.</param>
/// <param name="Json">The hostile JSON text.</param>
/// <param name="Kind">The error kind the canonicalizer must report.</param>
/// <param name="Path">The path the error must carry (never a value, never an unexpected key name).</param>
/// <param name="Secrets">Fragments that must NOT appear in any message, in <c>ToString()</c> or in <c>Detail</c>.</param>
internal sealed record HostileEnvelope(string Name, string Json, JcsErrorKind Kind, string Path, params string[] Secrets)
{
    /// <summary>Every hostile envelope; the same list feeds the canonicalizer test and the verifier test.</summary>
    public static IReadOnlyList<HostileEnvelope> All { get; } =
    [
        new(
            "float coordinates",
            "{\"evidence\":{\"location\":{\"lat\":19.432608,\"lon\":-99.133209}}}",
            JcsErrorKind.FloatingPointNumber,
            "$.evidence.location.lat",
            "19.432608",
            "432608",
            "99.133209"),
        new(
            "float with exponent",
            "{\"evidence\":{\"location\":{\"accuracyM\":1.2345e2}}}",
            JcsErrorKind.FloatingPointNumber,
            "$.evidence.location.accuracyM",
            "1.2345",
            "2345e2"),
        new(
            "integer outside the safe range",
            "{\"employeeNumber\":123456789012345678901234567890}",
            JcsErrorKind.IntegerOutOfSafeRange,
            "$.employeeNumber",
            "123456789012345678901234567890",
            "1234567890"),
        new(
            "non-ASCII key written as an escape",
            "{\"Juan P\\u00e9rez\":1}",
            JcsErrorKind.NonAsciiKey,
            "$",
            "Juan",
            "rez"),
        new(
            "non-ASCII key written literally",
            "{\"José García\":{\"lat\":1}}",
            JcsErrorKind.NonAsciiKey,
            "$",
            "Jos",
            "Garc"),
        new(
            "ASCII key with a space above an offending value",
            "{\"Juan Perez\":{\"lat\":19.432608}}",
            JcsErrorKind.FloatingPointNumber,
            "$.<key>.lat",
            "Juan Perez",
            "Juan",
            "Perez",
            "19.432608"),
        new(
            "key longer than 64 characters above an offending value",
            "{\"" + new string('k', 80) + "\":{\"a\":1.5}}",
            JcsErrorKind.FloatingPointNumber,
            "$.<key>.a",
            new string('k', 20),
            "1.5"),
        new(
            "key with a line break above an offending value (log forging)",
            "{\"a\\nb\":{\"x\":1.5}}",
            JcsErrorKind.FloatingPointNumber,
            "$.<key>.x",
            "1.5"),
        new(
            "duplicate member name",
            "{\"employee\":{\"JuanPerez\":1,\"JuanPerez\":2}}",
            JcsErrorKind.DuplicateKey,
            "$.employee",
            "JuanPerez"),
        new(
            "duplicate member name that differs only in its spelling",
            "{\"Juan Perez\":1,\"Juan\\u0020Perez\":2}",
            JcsErrorKind.DuplicateKey,
            "$",
            "Juan Perez",
            "Juan",
            "Perez"),
        new(
            "unpaired surrogate in a value",
            "{\"comment\":\"SECRETCOMMENT\\ud800\"}",
            JcsErrorKind.LoneSurrogate,
            "$.comment",
            "SECRETCOMMENT"),
        new(
            "unpaired surrogate in a key",
            "{\"JuanPerez\\ud800\":1}",
            JcsErrorKind.LoneSurrogate,
            "$",
            "JuanPerez"),
        new(
            "malformed JSON after a recognizable key",
            "{\"JuanPerez\":\"x\" Zq}",
            JcsErrorKind.InvalidJson,
            "$",
            "JuanPerez",
            "Zq"),
        new(
            "malformed JSON inside a value",
            "{\"comment\":\"SECRETCOMMENT\\x41\"}",
            JcsErrorKind.InvalidJson,
            "$",
            "SECRETCOMMENT",
            "comment"),
    ];
}
