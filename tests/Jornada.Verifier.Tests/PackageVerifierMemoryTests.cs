using System.Security.Cryptography;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The collection of <see cref="PackageVerifierMemoryTests"/>: it runs alone, after the others, since it measures the managed heap of the whole process.
/// </summary>
[CollectionDefinition(nameof(MeasuresTheHeap), DisableParallelization = true)]
public sealed class MeasuresTheHeap;

/// <summary>
/// SEC-009 and TST-045 for the memory of <see cref="PackageVerifierV1"/> (BLK-F1-031 part 31a-2, ADR-IMP-012 §12): it does not keep the bytes of an
/// entry once it has used them, so what it holds does not grow with the entries of the package. A package of large chains, proofs and anchors, whose
/// bytes the source makes as they are read (no copy of them lives outside the verifier), is verified while the source measures, each time the verifier
/// opens an entry, the managed heap that is still reachable: before a chain or an anchor it holds the bytes of no entry, and before a proof only those of
/// the anchor of its day.
/// </summary>
[Collection(nameof(MeasuresTheHeap))]
public sealed class PackageVerifierMemoryTests
{
    // Each chain, proof and anchor: lines of 64 bytes, a canonical JSON string each, so a chain has the lines it lists and none is an entry.
    private const int Size = 4 << 20;
    private const int LineBytes = 64;
    private const int Chains = 6;
    private const int Days = 3;
    private const int ProofsPerDay = 2;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SEC_009_the_verifier_holds_the_bytes_of_no_entry_before_a_chain_or_an_anchor_and_only_those_of_its_anchor_before_a_proof(bool tooLarge)
    {
        var employees = Enumerable.Range(1, Chains).Select(static number => Guid.Parse($"0193c1d0-{number:x4}-7000-8000-{number:x12}")).ToList();
        var days = Enumerable.Range(0, Days).Select(VerifyPackage.Day0.AddDays).ToList();
        List<string> large =
        [
            .. employees.Select(PackageV1.LedgerPath),
            .. days.Select(PackageV1.AnchorPath),
            .. days.SelectMany(day => employees.Take(ProofsPerDay).Select(employee => PackageV1.ProofPath(day, employee))),
        ];
        large.Sort(StringComparer.Ordinal);
        var sha256 = SHA256.HashData(new LinesStream(Size));
        var manifest = new ManifestV1(
            Guid.Parse("0193f300-0000-7000-8000-000000000009"),
            "K9M4-XP3D-V7Q2",
            VerifyPackage.Tenant,
            new ManifestEmployerV1(VerifyPackage.Employer, "Comercializadora del Bajío, S.A. de C.V.", "CBA0101015T3", ["Y1234567101"]),
            new ManifestScopeV1(days[0], days[^1], [], null),
            new ManifestReasonV1("Lawsuit", "Expediente 1234/2027"),
            new ManifestSensitiveV1(false, false),
            new ManifestTemplateV1("JORNADA-PROPIA", 1, "plantilla/jornada-propia-v1.json"),
            ["3f1c9a0b7d2e4f6a8b0c1d2e3f4a5b6c"],
            "2027-07-01T15:30:00.250Z",
            Guid.Parse("0193c1e0-0001-7000-8000-000000000001"),
            VerifyPackage.Generator,
            new ManifestCutoffV1("2027-07-01T15:29:58.001Z", [.. employees.Select(static employee => new ManifestChainV1(employee, 1, new byte[32]))]),
            [.. employees.Select(static employee => new ManifestLedgerV1(employee, [new ManifestSegmentV1(1, 1, null)]))],
            new ManifestAnchorsV1(days[0], days[^1]),
            [.. large.Select(path => new ManifestFileV1(path, sha256, Size, path.EndsWith(".jsonl", StringComparison.Ordinal) ? Size / LineBytes : null))]);
        var manifestBytes = manifest.Canonicalize();
        List<string> paths = [PackageV1.ManifestPath, .. large];
        var options = new PackageVerifierOptions { MaxEntryBytes = tooLarge ? Size - 1 : PackageVerifierV1.DefaultMaxEntryBytes };
        var opened = new Dictionary<string, int>(StringComparer.Ordinal);
        Dictionary<string, long>? held = null;
        long baseline = 0;
        var source = new PackageSource(paths, index =>
        {
            var path = paths[index];
            opened[path] = opened.GetValueOrDefault(path) + 1;
            if (held is not null && index > 0)
            {
                held[path] = GC.GetTotalMemory(forceFullCollection: true) - baseline;
            }

            return index == 0 ? new MemoryStream(manifestBytes, writable: false) : new LinesStream(Size);
        });

        // A first verification leaves in the shared array pool of the runtime the buffers that parsing JSON of this size rents, which the second one
        // reuses (they do not grow with the entries); the second one is measured.
        PackageVerifierV1.Verify(source, null, options);
        opened.Clear();
        held = new Dictionary<string, long>(StringComparer.Ordinal);
        baseline = GC.GetTotalMemory(forceFullCollection: true);
        var report = PackageVerifierV1.Verify(source, null, options);

        // What was verified: every chain, proof and anchor, each one opened once.
        opened.Count.ShouldBe(paths.Count);
        opened.Values.ShouldAllBe(static count => count == 1);
        VerifyFindingCode Code(VerifyFindingCode code) => tooLarge ? VerifyFindingCode.TooLarge : code;
        report.Steps[2].Findings.Select(static finding => (finding.Code, finding.Employee, finding.Seq))
            .ShouldBe(employees.Select(employee => (Code(VerifyFindingCode.MalformedEntry), (Guid?)employee, (long?)1)));
        report.Steps[3].Findings.Select(static finding => finding.Code).ShouldBe(Enumerable.Repeat(Code(VerifyFindingCode.ProofNotCanonical), Days * ProofsPerDay));
        report.Steps[4].Findings.Select(static finding => (finding.Code, finding.Path)).ShouldBe([(Code(VerifyFindingCode.AnchorNotCanonical), PackageV1.AnchorPath(days[0]))]);

        // What was held each time an entry was opened: a quarter of an entry is far more than the findings, the leaves and the manifest, and far less
        // than the bytes of one entry, so it tells an entry held from none. Before a proof, the anchor of its day is held (unless it was too large).
        const long Slack = Size / 4;
        foreach (var path in large)
        {
            if (path.StartsWith("pruebas/", StringComparison.Ordinal) && !tooLarge)
            {
                held[path].ShouldBeInRange(Size - Slack, Size + Slack, path);
            }
            else
            {
                held[path].ShouldBeLessThan(Slack, path);
            }
        }
    }

    // The bytes of an entry of the given length, made as they are read: lines of LineBytes bytes, each one a JSON string of "a".
    private sealed class LinesStream(long length) : Stream
    {
        private long position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var count = (int)Math.Min(buffer.Length, length - position);
            for (var index = 0; index < count; index++)
            {
                buffer[index] = ((position + index) % LineBytes) switch
                {
                    0 or LineBytes - 2 => (byte)'"',
                    LineBytes - 1 => (byte)'\n',
                    _ => (byte)'a',
                };
            }

            position += count;
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
