using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jornada.DeviceKeys.Interop.Tests.Reference;
using Jornada.Repo.Tests;

namespace Jornada.DeviceKeys.Interop.Tests.Vectors;

/// <summary>Device description of a vector file (see tests/vectors/envelope-v1/README.md).</summary>
public sealed record VectorDevice(string Platform, string Model, string OsVersion, string KeyStorageLevel, string AppVersion);

/// <summary>A signature that must verify: the envelope, its expected canonical form and hash, and the DER signature.</summary>
public sealed record PositiveVector(string Id, JsonElement Envelope, string Jcs, string JcsSha256, string Signature);

/// <summary>A signature (or envelope) that must NOT verify. <see cref="PublicKeyJwk"/> overrides the file key when present.</summary>
public sealed record NegativeVector(string Id, string Kind, JsonElement Envelope, string Signature, JsonElement? PublicKeyJwk, string Expect);

/// <summary>One <c>tests/vectors/envelope-v1/*.json</c> file, parsed and schema-checked.</summary>
public sealed record VectorFile(
    string FileName,
    string Format,
    string Source,
    string Generator,
    string CreatedAt,
    VectorDevice Device,
    JsonElement PublicKeyJwk,
    string SignatureFormat,
    IReadOnlyList<PositiveVector> Vectors,
    IReadOnlyList<NegativeVector> Negative)
{
    /// <summary>The <c>format</c> value every file must carry.</summary>
    public const string ExpectedFormat = "jornada-envelope-signature-vectors/v1";

    /// <summary>Marker of vectors exported from a real phone; only these count for the go/no-go verdict.</summary>
    public const string DeviceSource = "device";

    /// <summary>Marker of vectors signed by an ephemeral key generated in .NET.</summary>
    public const string SyntheticSource = "synthetic";

    /// <summary>Minimum number of valid signatures per real device (BLK-F0-002, "100 signatures").</summary>
    public const int MinimumValidVectorsPerDevice = 100;

    /// <summary>
    /// Minimum number of negative vectors per real device. Same threshold as the TypeScript test
    /// (<c>packages/device-keys/src/__tests__/vectors.test.ts</c>), so both sides gate the same evidence.
    /// </summary>
    public const int MinimumNegativeVectorsPerDevice = 5;

    /// <summary>Folder (relative to the repository root) that holds the vector files.</summary>
    public static string[] RelativeDirectory { get; } = ["tests", "vectors", "envelope-v1"];

    /// <summary>Absolute path of the vector folder.</summary>
    public static string Directory => RepoRoot.PathOf(RelativeDirectory);

    /// <summary>Absolute paths of every <c>*.json</c> file in the vector folder, sorted (discovery by glob, not by a fixed list).</summary>
    public static IReadOnlyList<string> DiscoverPaths()
    {
        var directory = Directory;
        if (!System.IO.Directory.Exists(directory))
        {
            return [];
        }

        var paths = System.IO.Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly);
        Array.Sort(paths, StringComparer.Ordinal);
        return paths;
    }

    /// <summary>Loads and schema-checks a file; throws <see cref="InvalidDataException"/> listing every problem found.</summary>
    public static VectorFile Load(string path)
    {
        var fileName = Path.GetFileName(path);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement.Clone();

        var problems = VectorFileSchema.Validate(fileName, root);
        if (problems.Count > 0)
        {
            throw new InvalidDataException(
                $"{fileName} does not follow the vector schema:{Environment.NewLine}  - {string.Join($"{Environment.NewLine}  - ", problems)}");
        }

        var device = root.GetProperty("device");
        var vectors = root.GetProperty("vectors").EnumerateArray()
            .Select(v => new PositiveVector(
                v.GetProperty("id").GetString()!,
                v.GetProperty("envelope"),
                v.GetProperty("jcs").GetString()!,
                v.GetProperty("jcsSha256").GetString()!,
                v.GetProperty("signature").GetString()!))
            .ToList();
        var negatives = root.GetProperty("negative").EnumerateArray()
            .Select(n => new NegativeVector(
                n.GetProperty("id").GetString()!,
                n.GetProperty("kind").GetString()!,
                n.GetProperty("envelope"),
                n.GetProperty("signature").GetString()!,
                n.TryGetProperty("publicKeyJwk", out var key) ? key : null,
                n.GetProperty("expect").GetString()!))
            .ToList();

        return new VectorFile(
            fileName,
            root.GetProperty("format").GetString()!,
            root.GetProperty("source").GetString()!,
            root.GetProperty("generator").GetString()!,
            root.GetProperty("createdAt").GetString()!,
            new VectorDevice(
                device.GetProperty("platform").GetString()!,
                device.GetProperty("model").GetString()!,
                device.GetProperty("osVersion").GetString()!,
                device.GetProperty("keyStorageLevel").GetString()!,
                device.GetProperty("appVersion").GetString()!),
            root.GetProperty("publicKeyJwk"),
            root.GetProperty("signatureFormat").GetString()!,
            vectors,
            negatives);
    }

    /// <summary>True if this file holds vectors exported from a real device.</summary>
    public bool IsDeviceSource => string.Equals(Source, DeviceSource, StringComparison.Ordinal);

    /// <summary>
    /// Identity of the file's public key, independent of how the JWK is spelled: the hexadecimal of the 32-byte X and Y coordinates.
    /// Null when the JWK is not a valid P-256 public key (the signature tests report that case on their own).
    /// </summary>
    public string? PublicKeyIdentity =>
        EcP256PublicKey.TryParseJwk(PublicKeyJwk, out var key, out _)
            ? string.Concat(Convert.ToHexStringLower(key.X), ".", Convert.ToHexStringLower(key.Y))
            : null;
}

/// <summary>Structural validation of a vector file. Collects every problem instead of stopping at the first.</summary>
public static partial class VectorFileSchema
{
    private static readonly string[] Platforms = ["synthetic", "android", "ios"];
    private static readonly string[] StorageLevels = ["StrongBox", "TEE", "SecureEnclave", "Software", "Synthetic"];
    private static readonly string[] Sources = [VectorFile.SyntheticSource, VectorFile.DeviceSource];

    /// <summary>Returns the list of schema problems; empty means the file is well formed.</summary>
    public static List<string> Validate(string fileName, JsonElement root)
    {
        var problems = new List<string>();
        if (root.ValueKind != JsonValueKind.Object)
        {
            problems.Add("the document root must be a JSON object");
            return problems;
        }

        var format = RequireString(root, "format", problems, "$");
        if (format is not null && format != VectorFile.ExpectedFormat)
        {
            problems.Add($"format must be \"{VectorFile.ExpectedFormat}\" but is \"{format}\"");
        }

        var source = RequireString(root, "source", problems, "$");
        if (source is not null && !Sources.Contains(source))
        {
            problems.Add($"source must be one of [{string.Join(", ", Sources)}] but is \"{source}\"");
        }

        RequireString(root, "generator", problems, "$");
        var createdAt = RequireString(root, "createdAt", problems, "$");
        if (createdAt is not null && !UtcTimestamp().IsMatch(createdAt))
        {
            problems.Add($"createdAt must be an RFC 3339 UTC timestamp (yyyy-MM-ddTHH:mm:ss[.fff]Z) but is \"{createdAt}\"");
        }

        var signatureFormat = RequireString(root, "signatureFormat", problems, "$");
        if (signatureFormat is not null && signatureFormat != "DER")
        {
            problems.Add($"signatureFormat must be \"DER\" (P1363 was rejected, 07 section 4.3) but is \"{signatureFormat}\"");
        }

        var platform = ValidateDevice(root, source, problems);
        ValidateFileName(fileName, source, platform, problems);

        if (!root.TryGetProperty("publicKeyJwk", out var jwk) || jwk.ValueKind != JsonValueKind.Object)
        {
            problems.Add("publicKeyJwk must be a JSON object");
        }

        ValidatePositives(root, problems);
        ValidateNegatives(root, problems);
        return problems;
    }

    private static string? ValidateDevice(JsonElement root, string? source, List<string> problems)
    {
        if (!root.TryGetProperty("device", out var device) || device.ValueKind != JsonValueKind.Object)
        {
            problems.Add("device must be a JSON object");
            return null;
        }

        var platform = RequireString(device, "platform", problems, "device");
        RequireString(device, "model", problems, "device");
        RequireString(device, "osVersion", problems, "device");
        RequireString(device, "appVersion", problems, "device");
        var level = RequireString(device, "keyStorageLevel", problems, "device");

        if (platform is not null && !Platforms.Contains(platform))
        {
            problems.Add($"device.platform must be one of [{string.Join(", ", Platforms)}] but is \"{platform}\"");
        }

        if (level is not null && !StorageLevels.Contains(level))
        {
            problems.Add($"device.keyStorageLevel must be one of [{string.Join(", ", StorageLevels)}] but is \"{level}\"");
        }

        if (source == VectorFile.SyntheticSource)
        {
            if (platform is not null && platform != "synthetic")
            {
                problems.Add("a synthetic file must declare device.platform = \"synthetic\"");
            }

            if (level is not null && level != "Synthetic")
            {
                problems.Add("a synthetic file must declare device.keyStorageLevel = \"Synthetic\"");
            }
        }
        else if (source == VectorFile.DeviceSource)
        {
            if (platform is not null && platform != "android" && platform != "ios")
            {
                problems.Add("a device file must declare device.platform = \"android\" or \"ios\"");
            }

            if (level is not null && level == "Synthetic")
            {
                problems.Add("a device file cannot declare device.keyStorageLevel = \"Synthetic\"");
            }

            if (platform == "android" && level == "SecureEnclave")
            {
                problems.Add("an android device cannot report SecureEnclave");
            }

            if (platform == "ios" && (level == "StrongBox" || level == "TEE"))
            {
                problems.Add("an ios device cannot report StrongBox or TEE");
            }
        }

        return platform;
    }

    private static void ValidateFileName(string fileName, string? source, string? platform, List<string> problems)
    {
        if (source == VectorFile.DeviceSource)
        {
            var match = DeviceFileName().Match(fileName);
            if (!match.Success)
            {
                problems.Add($"a device file must be named device-<platform>-<model-slug>-<yyyymmdd>.json but is \"{fileName}\"");
            }
            else if (platform is not null && match.Groups["platform"].Value != platform)
            {
                problems.Add($"the platform in the file name (\"{match.Groups["platform"].Value}\") differs from device.platform (\"{platform}\")");
            }
        }
        else if (source == VectorFile.SyntheticSource && !SyntheticFileName().IsMatch(fileName))
        {
            problems.Add($"a synthetic file must be named synthetic.json or synthetic-<slug>.json but is \"{fileName}\"");
        }
    }

    private static void ValidatePositives(JsonElement root, List<string> problems)
    {
        if (!root.TryGetProperty("vectors", out var vectors) || vectors.ValueKind != JsonValueKind.Array || vectors.GetArrayLength() == 0)
        {
            problems.Add("vectors must be a non-empty array");
            return;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var vector in vectors.EnumerateArray())
        {
            var where = $"vectors[{index.ToString(CultureInfo.InvariantCulture)}]";
            index++;
            if (vector.ValueKind != JsonValueKind.Object)
            {
                problems.Add($"{where} must be an object");
                continue;
            }

            var id = RequireString(vector, "id", problems, where);
            if (id is not null && !ids.Add(id))
            {
                problems.Add($"{where}.id \"{id}\" is duplicated");
            }

            RequireObject(vector, "envelope", problems, where);
            RequireString(vector, "jcs", problems, where);
            var sha = RequireString(vector, "jcsSha256", problems, where);
            if (sha is not null && !LowerHexSha256().IsMatch(sha))
            {
                problems.Add($"{where}.jcsSha256 must be 64 lowercase hex characters");
            }

            RequireString(vector, "signature", problems, where);
        }
    }

    private static void ValidateNegatives(JsonElement root, List<string> problems)
    {
        if (!root.TryGetProperty("negative", out var negatives) || negatives.ValueKind != JsonValueKind.Array)
        {
            problems.Add("negative must be an array (it may be empty)");
            return;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var negative in negatives.EnumerateArray())
        {
            var where = $"negative[{index.ToString(CultureInfo.InvariantCulture)}]";
            index++;
            if (negative.ValueKind != JsonValueKind.Object)
            {
                problems.Add($"{where} must be an object");
                continue;
            }

            var id = RequireString(negative, "id", problems, where);
            if (id is not null && !ids.Add(id))
            {
                problems.Add($"{where}.id \"{id}\" is duplicated");
            }

            RequireString(negative, "kind", problems, where);
            RequireObject(negative, "envelope", problems, where);
            RequireString(negative, "signature", problems, where, allowEmpty: true);
            if (negative.TryGetProperty("publicKeyJwk", out var jwk) && jwk.ValueKind != JsonValueKind.Object)
            {
                problems.Add($"{where}.publicKeyJwk, when present, must be an object");
            }

            var expect = RequireString(negative, "expect", problems, where);
            if (expect is not null && expect != "invalid")
            {
                problems.Add($"{where}.expect must be \"invalid\" but is \"{expect}\"");
            }
        }
    }

    private static string? RequireString(JsonElement element, string name, List<string> problems, string where, bool allowEmpty = false)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            problems.Add($"{where}.{name} must be a string");
            return null;
        }

        var text = value.GetString();
        if (!allowEmpty && string.IsNullOrEmpty(text))
        {
            problems.Add($"{where}.{name} must not be empty");
            return null;
        }

        return text;
    }

    private static void RequireObject(JsonElement element, string name, List<string> problems, string where)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Object)
        {
            problems.Add($"{where}.{name} must be an object");
        }
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,9})?Z$", RegexOptions.CultureInvariant)]
    private static partial Regex UtcTimestamp();

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex LowerHexSha256();

    [GeneratedRegex(@"^device-(?<platform>android|ios)-[a-z0-9]+(?:-[a-z0-9]+)*-\d{8}\.json$", RegexOptions.CultureInvariant)]
    private static partial Regex DeviceFileName();

    [GeneratedRegex(@"^synthetic(?:-[a-z0-9]+(?:-[a-z0-9]+)*)?\.json$", RegexOptions.CultureInvariant)]
    private static partial Regex SyntheticFileName();
}
