using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The package of <c>vectors/verify-v1</c> (BLK-F1-031 part 31a-2): a coherent evidence package of one tenant, built here with the formats of the verifier
/// (<see cref="LedgerEntryV1"/>, <see cref="AnchorDocumentV1"/>, <see cref="ProofV1"/>, <see cref="ManifestV1"/>), so that steps 3 to 5 pass on it and
/// each case breaks one thing. Its chains:
/// <list type="bullet">
/// <item>A (<see cref="WorkerA"/>): seq 1 to 12 from its genesis, in one segment; proofs of 2027-01-14 (leaf 2), 2027-01-15 (leaf 6) and 2027-01-17
/// (leaf 10); seq 11 and 12 are of 2027-01-18, after the last anchored day, so only the cutoff (seq 12) proves them.</item>
/// <item>B (<see cref="WorkerB"/>): seq 3 to 5, from the leaf (seq 2) of the proof of its base day 2027-01-14; proofs of 2027-01-15 (leaf 4) and
/// 2027-01-16 (leaf 5); its cutoff is seq 6, of a later day, so the package does not carry it.</item>
/// <item>C (<see cref="WorkerC"/>): only a cutoff, without entries in the package.</item>
/// </list>
/// The anchors go from 2027-01-14 to 2027-01-17, with leaves of other workers and of a second employer, and the first one follows a document of
/// 2027-01-13 that the package does not carry (its <c>prevAnchorSha256</c> is not the genesis).
/// </summary>
internal sealed class VerifyPackage
{
    internal static readonly Guid Tenant = Guid.Parse("0193c1c4-1111-7000-8000-000000000001");
    internal static readonly Guid OtherTenant = Guid.Parse("0193c1c4-2222-7000-8000-000000000002");
    internal static readonly Guid Employer = Guid.Parse("0193c1c5-aaaa-7000-8000-ffffffffffff");
    internal static readonly Guid Employer2 = Guid.Parse("0193c1c5-0000-7000-8000-000000000001");
    internal static readonly Guid WorkerA = Guid.Parse("0193c1d0-0003-7000-8000-000000000003");
    internal static readonly Guid WorkerB = Guid.Parse("0193c1d0-0005-7000-8000-000000000001");
    internal static readonly Guid WorkerC = Guid.Parse("0193c1d0-0004-7000-8000-000000000005");
    internal static readonly DateOnly Day0 = new(2027, 1, 14);
    internal static readonly DateOnly Day1 = new(2027, 1, 15);
    internal static readonly DateOnly Day2 = new(2027, 1, 16);
    internal static readonly DateOnly Day3 = new(2027, 1, 17);
    internal const string Generator = "Jornada.Worker/1.5.0";

    private static readonly Guid WorkerX1 = Guid.Parse("0193c1d0-0001-7000-8000-000000000001");
    private static readonly Guid WorkerX2 = Guid.Parse("0193c1d0-0002-7000-8000-000000000002");
    private static readonly Guid WorkerY1 = Guid.Parse("0193c1d0-0006-7000-8000-000000000001");
    private static readonly Guid WorkerY2 = Guid.Parse("0193c1d0-0007-7000-8000-000000000002");

    // The day of each seq of A and of B (05 §5.6: the leaf of a day is the last entry of that day).
    private static readonly Dictionary<Guid, DateOnly[]> Days = new()
    {
        [WorkerA] = [Day0, Day0, Day1, Day1, Day1, Day1, Day3, Day3, Day3, Day3, new(2027, 1, 18), new(2027, 1, 18)],
        [WorkerB] = [Day0, Day0, Day1, Day1, Day2, new(2027, 1, 25)],
    };

    private readonly Dictionary<(Guid Employee, long Seq), byte[]> lines = [];
    private readonly Dictionary<(Guid Employee, long Seq), byte[]> hashes = [];

    internal VerifyPackage()
    {
        foreach (var (employee, days) in Days)
        {
            var previous = LedgerV1.Genesis(Tenant, employee);
            for (var seq = 1L; seq <= days.Length; seq++)
            {
                var line = Entry(Tenant, employee, seq);
                previous = LedgerV1.EntryHash(previous, line);
                lines[(employee, seq)] = line;
                hashes[(employee, seq)] = previous;
            }
        }
    }

    /// <summary>The canonical bytes of the entry <paramref name="seq"/> of an employee; another <paramref name="variant"/> changes one hex digit of its
    /// body, so it has the same length and another hash.</summary>
    internal static byte[] Entry(Guid tenant, Guid employee, long seq, int variant = 0)
    {
        var day = Days.TryGetValue(employee, out var days) && seq <= days.Length ? days[seq - 1] : new DateOnly(2027, 1, 26);
        var recordedAt = new DateTimeOffset(day.ToDateTime(new TimeOnly(14, 0)).AddMinutes(37 * seq), TimeSpan.Zero);
        var commitment = Hex(Hash($"verify-v1 entry {employee} {seq}"));
        var body = new JsonObject
        {
            ["kind"] = seq % 2 == 1 ? "In" : "Out",
            ["commitment"] = variant == 0 ? commitment : (commitment[0] == '0' ? "1" : "0") + commitment[1..],
            ["deviceSignature"] = Hex(Hash($"verify-v1 signature {employee} {seq}")) + Hex(Hash($"verify-v1 signature 2 {employee} {seq}")),
        };
        var source = new Guid(Hash($"verify-v1 source {employee} {seq}").AsSpan(0, 16), bigEndian: true);
        return LedgerEntryV1.Canonicalize(tenant, Employer, employee, seq, LedgerEntryTypes.PunchRecorded, source, recordedAt, body);
    }

    /// <summary>The line of the entry <paramref name="seq"/> of A or B.</summary>
    internal byte[] Line(Guid employee, long seq) => lines[(employee, seq)];

    /// <summary>The <c>entryHash</c> of the entry <paramref name="seq"/> of A or B.</summary>
    internal byte[] EntryHash(Guid employee, long seq) => hashes[(employee, seq)];

    /// <summary>The file <c>ledger/{employeeId}.jsonl</c> of these lines.</summary>
    internal static byte[] Ledger(IEnumerable<byte[]> entries) => PackageV1.LedgerLines(entries.Select(static entry => (ReadOnlyMemory<byte>)entry));

    /// <summary>The file of the lines <paramref name="from"/> to <paramref name="to"/> of A or B.</summary>
    internal byte[] Ledger(Guid employee, long from, long to) => Ledger(Seqs(from, to).Select(seq => Line(employee, seq)));

    internal static IEnumerable<long> Seqs(long from, long to)
    {
        for (var seq = from; seq <= to; seq++)
        {
            yield return seq;
        }
    }

    /// <summary>The leaves of a day by employer: those of A and B with their real hashes, and those of other workers.</summary>
    internal IReadOnlyDictionary<Guid, AnchorLeafV1[]> Leaves(DateOnly day)
    {
        AnchorLeafV1 Own(Guid employee, long seq) => new(employee, seq, EntryHash(employee, seq));
        static AnchorLeafV1 Other(Guid employee, long seq) => new(employee, seq, Hash($"verify-v1 leaf {employee} {seq}"));
        return day switch
        {
            _ when day == Day0 => new Dictionary<Guid, AnchorLeafV1[]> { [Employer] = [Own(WorkerA, 2), Own(WorkerB, 2), Other(WorkerX1, 4)], [Employer2] = [Other(WorkerY1, 1)] },
            _ when day == Day1 => new Dictionary<Guid, AnchorLeafV1[]> { [Employer] = [Other(WorkerX2, 1), Own(WorkerA, 6), Own(WorkerB, 4)], [Employer2] = [Other(WorkerY1, 3), Other(WorkerY2, 1)] },
            _ when day == Day2 => new Dictionary<Guid, AnchorLeafV1[]> { [Employer] = [Own(WorkerB, 5), Other(WorkerX1, 6)] },
            _ => new Dictionary<Guid, AnchorLeafV1[]> { [Employer] = [Own(WorkerA, 10)], [Employer2] = [Other(WorkerY2, 2)] },
        };
    }

    /// <summary>The <c>prevAnchorSha256</c> of the first anchor: the SHA-256 of a document of 2027-01-13 the package does not carry.</summary>
    internal static byte[] StartAnchorSha256 => Hash("verify-v1 anchor 2027-01-13");

    /// <summary>The audit head of a day; another <paramref name="variant"/> is another head (a rewritten document).</summary>
    internal static AnchorAuditHeadV1 Audit(DateOnly day, int variant = 0) =>
        new(10 + (3 * (day.DayNumber - Day0.DayNumber)) + variant, Hash($"verify-v1 audit {AnchorDocumentV1.FormatDate(day)} {variant}"));

    /// <summary>The document of a day after the one whose SHA-256 is <paramref name="previous"/>.</summary>
    internal AnchorDocumentV1 Anchor(DateOnly day, byte[] previous, AnchorAuditHeadV1? audit = null) => AnchorDocumentV1.Create(
        Tenant,
        day,
        previous,
        Leaves(day).Select(static employer => AnchorV1.Employer(employer.Key, employer.Value)),
        audit ?? Audit(day),
        new DateTimeOffset(day.AddDays(1).ToDateTime(new TimeOnly(6, 0, 0, 123)), TimeSpan.Zero),
        Generator);

    /// <summary>The documents of the four days, chained.</summary>
    internal List<AnchorDocumentV1> Anchors()
    {
        List<AnchorDocumentV1> anchors = [];
        var previous = StartAnchorSha256;
        foreach (var day in new[] { Day0, Day1, Day2, Day3 })
        {
            var anchor = Anchor(day, previous);
            anchors.Add(anchor);
            previous = AnchorDocumentV1.Sha256(anchor.Canonicalize());
        }

        return anchors;
    }

    /// <summary>The canonical proof of the leaf of an employee in a document, under the employer of that leaf.</summary>
    internal byte[] Proof(AnchorDocumentV1 anchor, Guid employee)
    {
        var (employer, leaves) = Leaves(anchor.Date).Single(element => element.Value.Any(leaf => leaf.Employee == employee));
        return ProofV1.Create(anchor, employer, leaves, employee).Canonicalize();
    }

    internal static byte[] Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);
}
