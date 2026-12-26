using System.Text.Json;
using Jornada.DeviceKeys.Interop.Tests.Reference;
using Jornada.DeviceKeys.Interop.Tests.Vectors;
using Shouldly;

namespace Jornada.DeviceKeys.Interop.Tests;

/// <summary>
/// Verifies every <c>tests/vectors/envelope-v1/*.json</c> (found by glob). A file with <c>source = "synthetic"</c> proves the
/// .NET side; a file with <c>source = "device"</c> is exported by the spike harness from a real phone and is what proves
/// BLK-F0-002's "100 signatures verified and a tampered one rejected". A device file is not accepted on its own word: it
/// needs at least 100 valid signatures, at least 5 negatives, a tampered copy of every vector rejected in memory (so
/// "rejects a tampered one" is proven with the phone's own signature) and a public key that no other file uses.
/// </summary>
[Trait("Block", "BLK-F0-002")]
public class GoldenVectorTests
{
    private const string NoDeviceVectorsReason =
        "There are no real-device vectors yet (source = \"device\"). The \"100 signatures\" criterion of BLK-F0-002 is only met by "
        + "signatures produced by a phone: export the JSON from the harness, copy it to tests/vectors/envelope-v1/ as "
        + "device-<platform>-<model-slug>-<yyyymmdd>.json and run dotnet test again (see the README of that folder).";

    /// <summary>One row per vector file, so a failure names the file.</summary>
    public static TheoryData<string> VectorFileNames()
    {
        var data = new TheoryData<string>();
        foreach (var path in VectorFile.DiscoverPaths())
        {
            data.Add(Path.GetFileName(path));
        }

        return data;
    }

    [Fact]
    public void The_synthetic_golden_file_exists_with_100_valid_vectors_and_at_least_12_distinct_negative_kinds()
    {
        var path = Path.Combine(VectorFile.Directory, "synthetic.json");
        File.Exists(path).ShouldBeTrue($"the golden file {path} is missing: generate it once with JORNADA_REGENERATE_VECTORS=1 (see the README)");

        var file = VectorFile.Load(path);

        file.Source.ShouldBe(VectorFile.SyntheticSource);
        file.Vectors.Count.ShouldBe(SyntheticVectorBuilder.PositiveCount);
        file.Negative.Select(n => n.Kind).Distinct(StringComparer.Ordinal).Count().ShouldBeGreaterThanOrEqualTo(12);
    }

    [Theory]
    [MemberData(nameof(VectorFileNames))]
    public void Vector_file_follows_the_documented_schema(string fileName)
    {
        var path = Path.Combine(VectorFile.Directory, fileName);

        var file = VectorFile.Load(path);

        file.Format.ShouldBe(VectorFile.ExpectedFormat);
        file.SignatureFormat.ShouldBe("DER");
    }

    [Theory]
    [MemberData(nameof(VectorFileNames))]
    public void Every_positive_vector_has_the_expected_JCS_and_hash_and_a_valid_signature(string fileName)
    {
        var file = VectorFile.Load(Path.Combine(VectorFile.Directory, fileName));
        var failures = new List<string>();

        foreach (var vector in file.Vectors)
        {
            var result = EnvelopeSignatureVerifier.Verify(vector.Envelope, vector.Signature, file.PublicKeyJwk);
            if (result.Status != VerificationStatus.Valid)
            {
                failures.Add($"{vector.Id}: the signature does not verify ({result.Status}: {result.Detail})");
            }

            if (!string.Equals(result.Jcs, vector.Jcs, StringComparison.Ordinal))
            {
                failures.Add($"{vector.Id}: the recomputed JCS differs from the file.{Environment.NewLine}      recomputed: {result.Jcs}{Environment.NewLine}      file:       {vector.Jcs}");
            }

            if (result.Jcs is not null && !string.Equals(RestrictedJcs.Sha256Hex(vector.Jcs), vector.JcsSha256, StringComparison.Ordinal))
            {
                failures.Add($"{vector.Id}: jcsSha256 is not the SHA-256 of UTF-8(jcs)");
            }
        }

        failures.ShouldBeEmpty($"{fileName} has positive vectors that fail:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [Theory]
    [MemberData(nameof(VectorFileNames))]
    public void Every_negative_vector_is_rejected_and_known_kinds_fail_in_the_expected_way(string fileName)
    {
        var file = VectorFile.Load(Path.Combine(VectorFile.Directory, fileName));
        var failures = new List<string>();

        foreach (var negative in file.Negative)
        {
            var key = negative.PublicKeyJwk ?? file.PublicKeyJwk;
            var result = EnvelopeSignatureVerifier.Verify(negative.Envelope, negative.Signature, key);

            if (result.Status == VerificationStatus.Valid)
            {
                failures.Add($"{negative.Id} ({negative.Kind}): a vector that must be invalid was ACCEPTED");
            }
            else if (VectorExpectations.StatusByKind.TryGetValue(negative.Kind, out var expected) && result.Status != expected)
            {
                failures.Add($"{negative.Id} ({negative.Kind}): expected {expected} but the verifier returned {result.Status} ({result.Detail})");
            }
        }

        failures.ShouldBeEmpty($"{fileName} has negative vectors that are not rejected as expected:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [Theory]
    [MemberData(nameof(VectorFileNames))]
    public void Positive_vectors_are_distinct_so_a_file_cannot_pad_the_count_with_one_repeated_signature(string fileName)
    {
        var file = VectorFile.Load(Path.Combine(VectorFile.Directory, fileName));

        file.Vectors.Select(v => v.Signature).Distinct(StringComparer.Ordinal).Count().ShouldBe(file.Vectors.Count, "repeated signatures");
        file.Vectors.Select(v => v.JcsSha256).Distinct(StringComparer.Ordinal).Count().ShouldBe(file.Vectors.Count, "repeated envelopes");
    }

    [Fact]
    public void Real_device_vector_files_provide_at_least_100_valid_signatures_each()
    {
        var deviceFiles = LoadDeviceFilesOrSkip();

        var shortfalls = new List<string>();
        foreach (var file in deviceFiles)
        {
            var valid = file.Vectors.Count(vector =>
                EnvelopeSignatureVerifier.Verify(vector.Envelope, vector.Signature, file.PublicKeyJwk).IsValid);
            if (valid < VectorFile.MinimumValidVectorsPerDevice)
            {
                shortfalls.Add($"{file.FileName} ({file.Device.Platform} {file.Device.Model}): {valid} valid signatures, {VectorFile.MinimumValidVectorsPerDevice} are required");
            }
        }

        shortfalls.ShouldBeEmpty($"BLK-F0-002 requires >= {VectorFile.MinimumValidVectorsPerDevice} valid signatures per device:{Environment.NewLine}{string.Join(Environment.NewLine, shortfalls)}");
    }

    [Fact]
    public void Real_device_vector_files_carry_at_least_5_negative_vectors_each()
    {
        // A file that declares no negatives could not show that anything is rejected. Same threshold as the TypeScript test.
        var deviceFiles = LoadDeviceFilesOrSkip();

        var shortfalls = deviceFiles
            .Where(file => file.Negative.Count < VectorFile.MinimumNegativeVectorsPerDevice)
            .Select(file => $"{file.FileName}: {file.Negative.Count} negative vectors, {VectorFile.MinimumNegativeVectorsPerDevice} are required")
            .ToList();

        shortfalls.ShouldBeEmpty($"every device file must prove rejections:{Environment.NewLine}{string.Join(Environment.NewLine, shortfalls)}");
    }

    [Fact]
    public void Real_device_vector_files_reject_a_tampered_copy_of_every_vector_signed_by_the_phone()
    {
        // BLK-F0-002 "a tampered one is rejected" must hold for the signatures the PHONE produced, not only for the negatives
        // that the same file declares about itself: every vector is altered in memory (one character of the envelope, then
        // one bit of r) and must come back InvalidSignature.
        var deviceFiles = LoadDeviceFilesOrSkip();

        var failures = deviceFiles.SelectMany(TamperedCopyFailures).ToList();

        failures.ShouldBeEmpty($"a tampered copy of a phone signature was not rejected as InvalidSignature:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [Fact]
    public void Real_device_vector_files_use_a_distinct_public_key_each()
    {
        // One file per physical device: two files with the same key are one device counted twice (or a synthetic file
        // relabeled as a device), and would inflate the device mix that ADR-021 relies on.
        var deviceFiles = LoadDeviceFilesOrSkip();

        var failures = new List<string>();
        var identities = VectorFile.DiscoverPaths().Select(VectorFile.Load).Select(file => (File: file, Identity: file.PublicKeyIdentity)).ToList();
        foreach (var file in deviceFiles)
        {
            var identity = file.PublicKeyIdentity;
            if (identity is null)
            {
                failures.Add($"{file.FileName}: publicKeyJwk is not a valid P-256 public key");
                continue;
            }

            var sameKey = identities
                .Where(other => string.Equals(other.Identity, identity, StringComparison.Ordinal) && !string.Equals(other.File.FileName, file.FileName, StringComparison.Ordinal))
                .Select(other => other.File.FileName)
                .ToList();
            if (sameKey.Count > 0)
            {
                failures.Add($"{file.FileName}: shares its public key with {string.Join(", ", sameKey)}");
            }
        }

        failures.ShouldBeEmpty($"each device file must come from its own key:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [Fact]
    public void Tampering_a_synthetic_vector_in_memory_is_rejected_so_the_device_check_is_exercised_on_every_run()
    {
        // The same code the device gate runs, over the synthetic file that is always present: it can never be skipped.
        var file = VectorFile.Load(Path.Combine(VectorFile.Directory, "synthetic.json"));

        var failures = TamperedCopyFailures(file).ToList();

        failures.ShouldBeEmpty($"a tampered synthetic vector was not rejected as InvalidSignature:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [Fact]
    public void The_in_memory_tampering_really_changes_the_envelope_and_the_signature()
    {
        var file = VectorFile.Load(Path.Combine(VectorFile.Directory, "synthetic.json"));
        var vector = file.Vectors[0];

        var alteredEnvelope = VectorTamper.AlterOneCharacterOfTheEnvelope(vector.Envelope);
        var flippedSignature = VectorTamper.FlipOneBitOfR(vector.Signature);

        RestrictedJcs.Canonicalize(alteredEnvelope).ShouldNotBe(vector.Jcs, "one character of the envelope must change");
        flippedSignature.ShouldNotBe(vector.Signature, "one bit of r must change");
        // Controls: untampered halves stay valid, so each tampered half is what breaks the pair.
        EnvelopeSignatureVerifier.Verify(vector.Envelope, vector.Signature, file.PublicKeyJwk).IsValid.ShouldBeTrue();
        EnvelopeSignatureVerifier.Verify(alteredEnvelope, vector.Signature, file.PublicKeyJwk).Status.ShouldBe(VerificationStatus.InvalidSignature);
        EnvelopeSignatureVerifier.Verify(vector.Envelope, flippedSignature, file.PublicKeyJwk).Status.ShouldBe(VerificationStatus.InvalidSignature);
    }

    [Fact]
    public void Vector_files_never_contain_private_key_material()
    {
        var offenders = new List<string>();
        foreach (var path in VectorFile.DiscoverPaths())
        {
            var text = File.ReadAllText(path);
            if (text.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase) || text.Contains("-----BEGIN", StringComparison.Ordinal))
            {
                offenders.Add($"{Path.GetFileName(path)}: contains a PEM block or the phrase PRIVATE KEY");
            }

            using var document = JsonDocument.Parse(text);
            foreach (var location in FindMembersNamed(document.RootElement, "d", "$"))
            {
                offenders.Add($"{Path.GetFileName(path)}: member 'd' (the private scalar of a JWK) at {location}");
            }
        }

        offenders.ShouldBeEmpty("vector files carry PUBLIC keys only; the synthetic private key is ephemeral and the phone key is not exportable");
    }

    [Fact]
    public void Every_vector_file_is_discovered_by_the_glob_and_the_only_source_values_are_synthetic_and_device()
    {
        var files = VectorFile.DiscoverPaths();

        files.ShouldNotBeEmpty("tests/vectors/envelope-v1/ must contain at least synthetic.json");
        files.ShouldAllBe(path => path.EndsWith(".json", StringComparison.Ordinal));
        foreach (var path in files)
        {
            VectorFile.Load(path).Source.ShouldBeOneOf(VectorFile.SyntheticSource, VectorFile.DeviceSource);
        }
    }

    /// <summary>
    /// The real-device files, or a visible skip. Never passes in silence: with no real-device evidence the criterion is NOT met,
    /// and the report says so with the reason.
    /// </summary>
    private static List<VectorFile> LoadDeviceFilesOrSkip()
    {
        var deviceFiles = VectorFile.DiscoverPaths()
            .Select(VectorFile.Load)
            .Where(file => file.IsDeviceSource)
            .ToList();

        if (deviceFiles.Count == 0)
        {
            Assert.Skip(NoDeviceVectorsReason);
        }

        return deviceFiles;
    }

    /// <summary>One line per positive vector whose tampered copy (envelope character or bit of r) is not <c>InvalidSignature</c>.</summary>
    private static IEnumerable<string> TamperedCopyFailures(VectorFile file)
    {
        foreach (var vector in file.Vectors)
        {
            var alteredEnvelope = VectorTamper.AlterOneCharacterOfTheEnvelope(vector.Envelope);
            var withAlteredEnvelope = EnvelopeSignatureVerifier.Verify(alteredEnvelope, vector.Signature, file.PublicKeyJwk);
            if (withAlteredEnvelope.Status != VerificationStatus.InvalidSignature)
            {
                yield return $"{file.FileName} {vector.Id}: altered envelope gave {withAlteredEnvelope.Status}";
            }

            var withFlippedSignature = EnvelopeSignatureVerifier.Verify(vector.Envelope, VectorTamper.FlipOneBitOfR(vector.Signature), file.PublicKeyJwk);
            if (withFlippedSignature.Status != VerificationStatus.InvalidSignature)
            {
                yield return $"{file.FileName} {vector.Id}: signature with one bit of r flipped gave {withFlippedSignature.Status}";
            }
        }
    }

    private static IEnumerable<string> FindMembersNamed(JsonElement element, string name, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (string.Equals(property.Name, name, StringComparison.Ordinal))
                    {
                        yield return $"{path}.{property.Name}";
                    }

                    foreach (var nested in FindMembersNamed(property.Value, name, $"{path}.{property.Name}"))
                    {
                        yield return nested;
                    }
                }

                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    foreach (var nested in FindMembersNamed(item, name, $"{path}[{index}]"))
                    {
                        yield return nested;
                    }

                    index++;
                }

                break;
            default:
                break;
        }
    }
}
