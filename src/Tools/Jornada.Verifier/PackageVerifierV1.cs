using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jornada.Verifier;

/// <summary>
/// The verification of an evidence package by <c>jornada-verify</c> (05 §5.7, RF-AUT-003, RF-AUT-004, TST-041, TST-045; BLK-F1-031; ADR-IMP-012): the
/// six steps of 05 §5.7 over a <see cref="PackageSource"/>, written as a <see cref="VerifyReportV1"/>. It runs steps 1 (the files against the
/// manifest), 2 (the signature), 3 (the chains), 4 (the proofs) and 5 (the anchors); step 6 (the files of <c>datos/</c> against the entries) is in the
/// report, not evaluated (<see cref="VerifyReason.NotImplemented"/>), until 31c-2. Until then no package is <see cref="VerifyVerdict.Intact"/>: an
/// intact one is <see cref="VerifyVerdict.Incomplete"/> (exit code 3).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Verify"/> never throws an exception for what the package holds: a missing, repeated, unreadable or altered entry, bytes that are not a
/// manifest, a signature, an entry, a proof or an anchor, a manifest whose files do not agree with it. Each one is a finding. Every step runs that has
/// its input, and only a step without its input is not evaluated: without a manifest that can be used there is nothing to compare the files with and
/// no chain, proof or anchor to look for; without keys the signature is checked only in its form; without a range of anchors there is no chain of
/// anchors.
/// </para>
/// <para>
/// Step 1, in this order of work (the findings are then sorted, so the order of work does not show): the entries alone (<see cref="VerifyFindingCode.DuplicateEntry"/>,
/// <see cref="VerifyFindingCode.CaseCollision"/>); <c>manifest.json</c> with <see cref="ManifestV1.Read"/>; each file against the manifest, the walk
/// of <see cref="ManifestV1.VerifyFiles"/> (a repeated path is <see cref="VerifyFindingCode.DuplicateEntry"/> instead of
/// <see cref="FileBreak.ExtraFile"/>), and the lines of each <c>.jsonl</c> that matches against its <c>rows</c>; and the references of the manifest to
/// files it must list (ADR-IMP-010 §10): its template, the file of each chain, the proof of each <c>baseDate</c> and the anchor of each day of its
/// range. The rows of a <c>.csv</c> are of step 6 (31c-2), which needs a reader of RFC 4180.
/// </para>
/// <para>
/// Step 2: <c>manifest.jws</c> with <see cref="ManifestSignatureV1.Verify(ReadOnlyMemory{byte}, ReadOnlyMemory{byte}, JwksV1)"/>. Its form is checked
/// even without keys or without a manifest (a malformed token fails); then, without a usable <c>manifest.json</c> it is not evaluated
/// (<see cref="VerifyReason.NoManifest"/>), and without keys either (<see cref="VerifyReason.NoKeys"/>). The keys never come from the package.
/// </para>
/// <para>
/// Steps 3 to 5 read what the package holds, whether its bytes match the manifest or not (step 1 says whether they do): so a chain whose file was
/// changed is still walked, and the report names its worker and its <c>seq</c> (<see cref="VerifyReportV1.ChainBreak"/>, TST-041). Each entry they
/// use (the file of each chain, each proof, each anchor of the range) is read whole, up to <see cref="PackageVerifierOptions.MaxEntryBytes"/>.
/// </para>
/// <para>
/// Step 3 walks each chain of <c>manifest.ledger</c>, by employee, segment by segment: from the genesis, or from the leaf of the proof of its
/// <c>baseDate</c>, which must be the entry <c>fromSeq − 1</c>. Each line is an entry of the tenant and of the chain, with the <c>seq</c> of its place;
/// its hash is recomputed (<see cref="LedgerV1.EntryHash"/>), since a line carries none. The checkpoints are the leaf of every proof of the employee
/// and, at the <c>seq</c> of the cutoff, the <c>entryHash</c> of <c>cutoff.chains</c>. Each chain gives at most its first break,
/// <c>{employee, seq, fromSeq, cause}</c> (<see cref="VerifyFindingV1"/>).
/// </para>
/// <para>
/// Step 4 checks every proof the manifest lists under <c>pruebas/</c> and the proof of every <c>baseDate</c>, by day: of the tenant of the manifest,
/// of the day and the employee of its path, and verified with <see cref="ProofV1.Verify(ReadOnlyMemory{byte}, ReadOnlyMemory{byte})"/> against the
/// anchor of its day, which must be in the range of the manifest. Step 5 verifies the chain of the anchors of that range with
/// <see cref="AnchorVerifier"/>, from the <c>prevAnchorSha256</c> of its first document, which it accepts as it is and writes in the report
/// (<see cref="VerifyReportV1.AnchorStart"/>; SUPUESTO 6 of the plan). Each proof gives at most its first break, and the chain of anchors too.
/// </para>
/// </remarks>
public static partial class PackageVerifierV1
{
    /// <summary>The most findings a step lists; <see cref="VerifyStepReportV1.Omitted"/> counts the rest.</summary>
    public const int MaxFindings = 1000;

    /// <summary>The default of <see cref="PackageVerifierOptions.MaxEntryBytes"/>: 256 MiB.</summary>
    public const long DefaultMaxEntryBytes = 256L * 1024 * 1024;

    private static readonly JwksV1 NoKeys = JwksV1.Create([]);

    /// <summary>Verifies a package. Never an exception for what the package holds: see the remarks of <see cref="PackageVerifierV1"/>.</summary>
    /// <param name="source">The entries of the package.</param>
    /// <param name="jwks">The keys that verify <c>manifest.jws</c> (embedded in the CLI or given to it, never read from the package), or null.</param>
    /// <param name="options">The tool that writes the report and the limit of what is read into memory; the defaults when null.</param>
    /// <exception cref="ArgumentException">The source names an entry with null, or the options are out of their form (a tool that
    /// <see cref="VerifyReportV1.IsTool"/> refuses, a negative limit): faults of the caller, not of the package.</exception>
    public static VerifyReportV1 Verify(PackageSource source, JwksV1? jwks, PackageVerifierOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Paths.Any(static path => path is null))
        {
            throw new ArgumentException("A source names each entry with a path.", nameof(source));
        }

        options ??= PackageVerifierOptions.Default;
        if (!VerifyReportV1.IsTool(options.Tool))
        {
            throw new ArgumentException($"The tool of a report is printable ASCII without spaces, of 1 to {VerifyReportV1.MaxToolLength} characters.", nameof(options));
        }

        if (options.MaxEntryBytes is < 0 or > Jcs.MaxSafeInteger)
        {
            throw new ArgumentException("The limit of what is read into memory is 0 or more bytes.", nameof(options));
        }

        return new Run(source, options.MaxEntryBytes).Verify(jwks, options.Tool);
    }

    /// <summary>A path as a report writes it: each lone surrogate (which no text can hold) written as U+FFFD, the rest as it is.</summary>
    internal static string Printable(string path)
    {
        if (ManifestV1.IsText(path, int.MaxValue) || path.Length == 0)
        {
            return path;
        }

        return string.Create(path.Length, path, static (span, text) =>
        {
            for (var index = 0; index < text.Length; index++)
            {
                if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
                {
                    span[index] = text[index];
                    span[index + 1] = text[index + 1];
                    index++;
                }
                else
                {
                    span[index] = char.IsSurrogate(text[index]) ? '�' : text[index];
                }
            }
        });
    }

    // The order of the findings of a step: by path, ordinal over UTF-16 code units, then by the order of VerifyFindingCode.
    private static int Compare(VerifyFindingV1 left, VerifyFindingV1 right)
    {
        var byPath = string.CompareOrdinal(left.Path, right.Path);
        return byPath != 0 ? byPath : left.Code.CompareTo(right.Code);
    }

    private static VerifyStepReportV1 Step(VerifyStep step, IEnumerable<VerifyFindingV1> findings, long uncounted = 0, VerifyReason? reason = null)
    {
        var distinct = findings.Distinct().ToList();
        distinct.Sort(Compare);
        var listed = distinct.Take(MaxFindings).ToList();
        var omitted = distinct.Count - listed.Count + uncounted;
        return new VerifyStepReportV1(step, listed, omitted, listed.Count > 0 ? null : reason);
    }

    private static VerifyFindingCode CodeOf(ManifestError error) => error switch
    {
        ManifestError.NotCanonical => VerifyFindingCode.ManifestNotCanonical,
        ManifestError.Malformed => VerifyFindingCode.ManifestMalformed,
        ManifestError.NotSorted => VerifyFindingCode.ManifestNotSorted,
        _ => VerifyFindingCode.ManifestInconsistent,
    };

    private static VerifyFindingCode CodeOf(FileBreak @break) => @break switch
    {
        FileBreak.MissingFile => VerifyFindingCode.MissingFile,
        FileBreak.ExtraFile => VerifyFindingCode.ExtraFile,
        FileBreak.SizeMismatch => VerifyFindingCode.SizeMismatch,
        _ => VerifyFindingCode.Sha256Mismatch,
    };

    private static VerifyFindingCode CodeOf(SignatureBreak @break) => @break switch
    {
        SignatureBreak.MalformedJws => VerifyFindingCode.MalformedJws,
        SignatureBreak.NotCanonicalHeader => VerifyFindingCode.NotCanonicalHeader,
        SignatureBreak.UnsupportedHeader => VerifyFindingCode.UnsupportedHeader,
        SignatureBreak.MalformedSignature => VerifyFindingCode.MalformedSignature,
        SignatureBreak.UnknownKid => VerifyFindingCode.UnknownKid,
        SignatureBreak.MalformedKey => VerifyFindingCode.MalformedKey,
        _ => VerifyFindingCode.BadSignature,
    };

    private static VerifyFindingCode CodeOf(ProofBreak @break) => @break switch
    {
        ProofBreak.NotCanonical => VerifyFindingCode.ProofNotCanonical,
        ProofBreak.MalformedProof => VerifyFindingCode.MalformedProof,
        ProofBreak.AnchorSha256Mismatch => VerifyFindingCode.AnchorSha256Mismatch,
        ProofBreak.AnchorNotCanonical => VerifyFindingCode.AnchorNotCanonical,
        ProofBreak.MalformedAnchor => VerifyFindingCode.MalformedAnchor,
        ProofBreak.WrongTenant => VerifyFindingCode.WrongTenant,
        ProofBreak.WrongDate => VerifyFindingCode.WrongDate,
        ProofBreak.WrongEmployer => VerifyFindingCode.WrongEmployer,
        ProofBreak.LeafCountMismatch => VerifyFindingCode.LeafCountMismatch,
        ProofBreak.TenantLeafCountMismatch => VerifyFindingCode.TenantLeafCountMismatch,
        ProofBreak.LeafPathMismatch => VerifyFindingCode.LeafPathMismatch,
        _ => VerifyFindingCode.TenantPathMismatch,
    };

    // The chain of anchors of the package is verified without leaves files, so MalformedLeaves and EmployerRootMismatch never come.
    private static VerifyFindingCode CodeOf(AnchorBreak @break) => @break switch
    {
        AnchorBreak.NotCanonical => VerifyFindingCode.AnchorNotCanonical,
        AnchorBreak.MalformedAnchor => VerifyFindingCode.MalformedAnchor,
        AnchorBreak.WrongTenant => VerifyFindingCode.WrongTenant,
        AnchorBreak.DayGap => VerifyFindingCode.DayGap,
        AnchorBreak.PrevAnchorMismatch => VerifyFindingCode.PrevAnchorMismatch,
        _ => VerifyFindingCode.TenantRootMismatch,
    };

    // Canonical JSON whose root is an object with an integer v other than 1: a manifest of a version this verifier does not know (exit code 3, not 1).
    private static bool IsOtherVersion(ReadOnlyMemory<byte> bytes)
    {
        using var document = JsonDocument.Parse(bytes);
        return document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty("v", out var version)
            && version.ValueKind == JsonValueKind.Number && version.TryGetInt64(out var number) && number != ManifestV1.Version;
    }

    // What an exception of a source means for an entry: the errors of reading an archive or a folder. Any other exception is a fault of the source, not
    // of the package, and propagates.
    private static bool IsUnreadable(Exception exception) =>
        exception is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException;

    // The day and the employee of pruebas/{yyyy-MM-dd}/{employeeId}.json, written as PackageV1.ProofPath writes them; null for any other path.
    private static (DateOnly Date, Guid Employee)? ProofOfPath(string path)
    {
        var match = ProofPathText().Match(path);
        return match.Success && Day(match.Groups[1].Value) is { } date ? (date, Guid.ParseExact(match.Groups[2].Value, "D")) : null;
    }

    // The day of anclajes/{yyyy-MM-dd}.json, written as PackageV1.AnchorPath writes it; null for any other path.
    private static DateOnly? AnchorOfPath(string path)
    {
        var match = AnchorPathText().Match(path);
        return match.Success ? Day(match.Groups[1].Value) : null;
    }

    private static DateOnly? Day(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static bool InRange(ManifestAnchorsV1? range, DateOnly day) => range is not null && range.From <= day && day <= range.To;

    [GeneratedRegex(@"^pruebas/([0-9]{4}-[0-9]{2}-[0-9]{2})/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\.json\z", RegexOptions.CultureInvariant)]
    private static partial Regex ProofPathText();

    [GeneratedRegex(@"^anclajes/([0-9]{4}-[0-9]{2}-[0-9]{2})\.json\z", RegexOptions.CultureInvariant)]
    private static partial Regex AnchorPathText();

    // An entry of the package as steps 3 to 5 read it: its whole bytes, or why they are not at hand (MissingFile, DuplicateEntry, UnreadableEntry or
    // TooLarge).
    private sealed record Content(byte[]? Bytes, VerifyFindingCode? Problem);

    // A proof of step 4: its path, the day and the employee of its path.
    private sealed record ProofFile(string Path, DateOnly Date, Guid Employee);

    private sealed class Run(PackageSource source, long maxEntryBytes)
    {
        private readonly Dictionary<string, int> copies = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> indexes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Content> contents = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ProofV1?> proofs = new(StringComparer.Ordinal);

        internal VerifyReportV1 Verify(JwksV1? jwks, string tool)
        {
            for (var index = 0; index < source.Paths.Count; index++)
            {
                var path = source.Paths[index];
                copies[path] = copies.GetValueOrDefault(path) + 1;
                indexes.TryAdd(path, index);
            }

            var files = new List<VerifyFindingV1>();
            foreach (var (path, count) in copies)
            {
                if (count > 1)
                {
                    files.Add(Finding(VerifyFindingCode.DuplicateEntry, path));
                }
            }

            foreach (var group in copies.Keys.GroupBy(PackageV1.FoldCase, StringComparer.Ordinal).Where(static group => group.Count() > 1))
            {
                files.AddRange(group.Select(static path => Finding(VerifyFindingCode.CaseCollision, path)));
            }

            var (manifestBytes, manifest, otherVersion) = ReadManifest(files);
            long uncounted = 0;
            List<ProofFile> proofFiles = [];
            if (manifest is not null)
            {
                proofFiles = ProofFiles(manifest);
                CompareFiles(manifest, files, Wanted(manifest, proofFiles));
                uncounted = CheckReferences(manifest, files);
            }

            var (signature, kid) = CheckSignature(manifestBytes, jwks);
            VerifyAnchorStartV1? anchorStart = null;
            List<VerifyStepReportV1> steps = [Step(VerifyStep.Files, files, uncounted, otherVersion ? VerifyReason.UnsupportedVersion : null), signature];
            if (manifest is not null)
            {
                steps.Add(Step(VerifyStep.Chains, Chains(manifest, proofFiles)));
                steps.Add(Step(VerifyStep.Proofs, Proofs(manifest, proofFiles)));
                var (anchors, start) = Anchors(manifest);
                anchorStart = start;
                steps.Add(Step(VerifyStep.Anchors, anchors, reason: manifest.Anchors is null ? VerifyReason.NoAnchors : null));
            }
            else
            {
                var reason = otherVersion ? VerifyReason.UnsupportedVersion : VerifyReason.NoManifest;
                steps.AddRange(new[] { VerifyStep.Chains, VerifyStep.Proofs, VerifyStep.Anchors }.Select(step => Step(step, [], reason: reason)));
            }

            steps.Add(Step(VerifyStep.Data, [], reason: VerifyReason.NotImplemented));

            // Typed as nullable: a bare null would become an empty ReadOnlyMemory through the implicit conversion of a null byte[].
            ReadOnlyMemory<byte>? manifestSha256 = manifestBytes is null ? null : (ReadOnlyMemory<byte>?)SHA256.HashData(manifestBytes);
            var package = new VerifyPackageV1(manifest?.Folio, manifest?.VerificationCode, manifestSha256, kid);
            return new VerifyReportV1(tool, package, steps) { AnchorStart = anchorStart };
        }

        private static VerifyFindingV1 Finding(VerifyFindingCode code, string path) => new(code, Printable(path));

        private static VerifyFindingV1 Break(VerifyFindingCode code, Guid employee, long seq, long fromSeq) =>
            new(code, PackageV1.LedgerPath(employee), Employee: employee, Seq: seq, FromSeq: fromSeq);

        // The proofs of step 4, by path: each one the manifest lists under pruebas/ with the path of a day and an employee, and the proof of each
        // baseDate, listed or not.
        private static List<ProofFile> ProofFiles(ManifestV1 manifest)
        {
            var found = new Dictionary<string, ProofFile>(StringComparer.Ordinal);
            foreach (var file in manifest.Files)
            {
                if (ProofOfPath(file.Path) is { } parsed)
                {
                    found.TryAdd(file.Path, new ProofFile(file.Path, parsed.Date, parsed.Employee));
                }
            }

            foreach (var chain in manifest.Ledger)
            {
                foreach (var segment in chain.Segments)
                {
                    if (segment.BaseDate is { } baseDate)
                    {
                        var path = PackageV1.ProofPath(baseDate, chain.Employee);
                        found.TryAdd(path, new ProofFile(path, baseDate, chain.Employee));
                    }
                }
            }

            var ordered = found.Values.ToList();
            ordered.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));
            return ordered;
        }

        // The listed files whose whole bytes steps 3 to 5 read: the file of each chain, each proof and each anchor of the range.
        private static HashSet<string> Wanted(ManifestV1 manifest, List<ProofFile> proofFiles)
        {
            var wanted = manifest.Ledger.Select(static chain => PackageV1.LedgerPath(chain.Employee)).ToHashSet(StringComparer.Ordinal);
            wanted.UnionWith(proofFiles.Select(static proof => proof.Path));
            wanted.UnionWith(manifest.Files.Select(static file => file.Path).Where(path => AnchorOfPath(path) is { } day && InRange(manifest.Anchors, day)));
            return wanted;
        }

        // manifest.json: its bytes when the package has exactly one that can be read, and the manifest when they are one of version 1.
        private (byte[]? Bytes, ManifestV1? Manifest, bool OtherVersion) ReadManifest(List<VerifyFindingV1> files)
        {
            if (!copies.TryGetValue(PackageV1.ManifestPath, out var count))
            {
                files.Add(Finding(VerifyFindingCode.MissingManifest, PackageV1.ManifestPath));
                return (null, null, false);
            }

            if (count > 1)
            {
                // Already a DuplicateEntry: which of them would be the manifest?
                return (null, null, false);
            }

            var (bytes, problem) = ReadAll(indexes[PackageV1.ManifestPath]);
            if (bytes is null)
            {
                files.Add(Finding(problem!.Value, PackageV1.ManifestPath));
                return (null, null, false);
            }

            var reading = ManifestV1.Read(bytes);
            if (reading.Manifest is { } manifest)
            {
                return (bytes, manifest, false);
            }

            if (reading.Error == ManifestError.Malformed && IsOtherVersion(bytes))
            {
                return (bytes, null, true);
            }

            files.Add(Finding(CodeOf(reading.Error!.Value), PackageV1.ManifestPath));
            return (bytes, null, false);
        }

        // Each file against the manifest, as ManifestV1.VerifyFiles walks them but to the end, and the lines of each .jsonl that matches. A file steps 3
        // to 5 read (wanted) is read whole once, up to maxEntryBytes, and compared from memory; any other one, and one longer than that limit, is read
        // up to one byte past its size, as 31a-1 did.
        private void CompareFiles(ManifestV1 manifest, List<VerifyFindingV1> files, HashSet<string> wanted)
        {
            foreach (var (path, file, count) in ManifestV1.FileUnion(manifest, source.Paths))
            {
                if (count > 1)
                {
                    continue;
                }

                if (ManifestV1.Presence(path, file, count) is { } absent)
                {
                    files.Add(Finding(CodeOf(absent), path));
                    continue;
                }

                if (file is null)
                {
                    continue;
                }

                var lines = file.Rows is not null && path.EndsWith(".jsonl", StringComparison.Ordinal);
                var entry = wanted.Contains(path) ? Read(path) : null;
                FileBreak? mismatch;
                byte[]? content;
                if (entry?.Problem is VerifyFindingCode.UnreadableEntry)
                {
                    files.Add(Finding(VerifyFindingCode.UnreadableEntry, path));
                    continue;
                }

                if (entry?.Bytes is { } whole)
                {
                    content = whole;
                    mismatch = content.Length != file.Bytes ? FileBreak.SizeMismatch
                        : !SHA256.HashData(content).AsSpan().SequenceEqual(file.Sha256.Span) ? FileBreak.Sha256Mismatch
                        : null;
                }
                else
                {
                    var (compared, unreadable, kept) = Compare(indexes[path], file, lines && file.Bytes <= maxEntryBytes);
                    if (unreadable)
                    {
                        files.Add(Finding(VerifyFindingCode.UnreadableEntry, path));
                        continue;
                    }

                    (mismatch, content) = (compared, kept);
                }

                if (mismatch is { } @break)
                {
                    files.Add(Finding(CodeOf(@break), path));
                }
                else if (lines)
                {
                    files.AddRange(CheckRows(path, file, content));
                }
            }
        }

        private static IEnumerable<VerifyFindingV1> CheckRows(string path, ManifestFileV1 file, byte[]? content)
        {
            if (content is null)
            {
                yield return Finding(VerifyFindingCode.TooLarge, path);
                yield break;
            }

            var lines = Lines(content)?.Count ?? -1;
            if (lines < 0)
            {
                yield return Finding(VerifyFindingCode.MalformedLines, path);
            }
            else if (lines != file.Rows)
            {
                yield return new VerifyFindingV1(VerifyFindingCode.RowsMismatch, Printable(path), file.Rows, lines);
            }
        }

        private static IReadOnlyList<ReadOnlyMemory<byte>>? Lines(byte[] content)
        {
            try
            {
                return PackageV1.ParseLedgerLines(content);
            }
            catch (LedgerFormatException)
            {
                return null;
            }
        }

        // The files the manifest refers to and must list (ADR-IMP-010 §10). Gives how many AnchorNotListed it found beyond the MaxFindings it lists.
        private static long CheckReferences(ManifestV1 manifest, List<VerifyFindingV1> files)
        {
            var listed = manifest.Files.Select(static file => file.Path).ToHashSet(StringComparer.Ordinal);
            if (!listed.Contains(manifest.Template.Path))
            {
                files.Add(Finding(VerifyFindingCode.TemplateNotListed, manifest.Template.Path));
            }

            foreach (var chain in manifest.Ledger)
            {
                var ledger = PackageV1.LedgerPath(chain.Employee);
                if (!listed.Contains(ledger))
                {
                    files.Add(Finding(VerifyFindingCode.LedgerNotListed, ledger));
                }

                foreach (var segment in chain.Segments)
                {
                    if (segment.BaseDate is { } baseDate && PackageV1.ProofPath(baseDate, chain.Employee) is var proof && !listed.Contains(proof))
                    {
                        files.Add(Finding(VerifyFindingCode.BaseProofNotListed, proof));
                    }
                }
            }

            // A range can span thousands of years: only the first MaxFindings days without their anchor are kept (no later one can be among the first
            // MaxFindings findings of the step, since they sort by path and the paths of the days sort as the days), and the rest are counted.
            long uncounted = 0;
            var kept = 0;
            if (manifest.Anchors is { } anchors)
            {
                for (var day = anchors.From; ; day = day.AddDays(1))
                {
                    var anchor = PackageV1.AnchorPath(day);
                    if (!listed.Contains(anchor))
                    {
                        if (kept < MaxFindings)
                        {
                            files.Add(Finding(VerifyFindingCode.AnchorNotListed, anchor));
                            kept++;
                        }
                        else
                        {
                            uncounted++;
                        }
                    }

                    if (day == anchors.To)
                    {
                        break;
                    }
                }
            }

            return uncounted;
        }

        // Step 3: each chain of the ledger, by employee, to its first break; and the files under ledger/ of no chain.
        private List<VerifyFindingV1> Chains(ManifestV1 manifest, List<ProofFile> proofFiles)
        {
            var paths = manifest.Ledger.Select(static chain => PackageV1.LedgerPath(chain.Employee)).ToHashSet(StringComparer.Ordinal);
            var findings = manifest.Files
                .Where(file => file.Path.StartsWith("ledger/", StringComparison.Ordinal) && !paths.Contains(file.Path))
                .Select(static file => Finding(VerifyFindingCode.UnexpectedFile, file.Path))
                .ToList();
            var cut = manifest.Cutoff.Chains.ToDictionary(static chain => chain.Employee);
            foreach (var chain in manifest.Ledger)
            {
                // The leaf of every proof of the employee is a checkpoint, by seq.
                var leaves = new Dictionary<long, List<ReadOnlyMemory<byte>>>();
                foreach (var file in proofFiles.Where(file => file.Employee == chain.Employee))
                {
                    if (Proof(file.Path) is { } proof && proof.Leaf.Employee == chain.Employee)
                    {
                        if (!leaves.TryGetValue(proof.Leaf.Seq, out var hashes))
                        {
                            leaves[proof.Leaf.Seq] = hashes = [];
                        }

                        hashes.Add(proof.Leaf.EntryHash);
                    }
                }

                if (Walk(manifest.Tenant, chain, cut[chain.Employee], leaves) is { } found)
                {
                    findings.Add(found);
                }
            }

            return findings;
        }

        // The first break of a chain: its file, then segment by segment its start, each line in its place and each checkpoint.
        private VerifyFindingV1? Walk(Guid tenant, ManifestLedgerV1 chain, ManifestChainV1 cut, Dictionary<long, List<ReadOnlyMemory<byte>>> leaves)
        {
            var employee = chain.Employee;
            var first = chain.Segments[0].FromSeq;
            var entry = Read(PackageV1.LedgerPath(employee));
            if (entry.Bytes is null)
            {
                return Break(entry.Problem!.Value, employee, first, first);
            }

            if (Lines(entry.Bytes) is not { } lines)
            {
                return Break(VerifyFindingCode.MalformedLines, employee, first, first);
            }

            var index = 0;
            foreach (var segment in chain.Segments)
            {
                ReadOnlyMemory<byte> previous;
                if (segment.BaseDate is { } baseDate)
                {
                    if (Proof(PackageV1.ProofPath(baseDate, employee)) is not { } proof)
                    {
                        return Break(VerifyFindingCode.MissingBase, employee, segment.FromSeq, segment.FromSeq);
                    }

                    if (proof.Leaf.Employee != employee || proof.Leaf.Seq != segment.FromSeq - 1)
                    {
                        return Break(VerifyFindingCode.BaseNotLeaf, employee, segment.FromSeq, segment.FromSeq);
                    }

                    previous = proof.Leaf.EntryHash;
                }
                else
                {
                    previous = LedgerV1.Genesis(tenant, employee);
                }

                // The last seq a checkpoint proved: the entry before the segment, at first.
                var proven = segment.FromSeq - 1;
                for (var seq = segment.FromSeq; seq <= segment.ToSeq; seq++)
                {
                    if (index == lines.Count)
                    {
                        return Break(VerifyFindingCode.MissingEntries, employee, seq, seq);
                    }

                    var line = lines[index++];
                    LedgerEntryV1 envelope;
                    try
                    {
                        envelope = LedgerEntryV1.Parse(line);
                    }
                    catch (LedgerFormatException)
                    {
                        return Break(VerifyFindingCode.MalformedEntry, employee, seq, seq);
                    }

                    if (envelope.Tenant != tenant || envelope.Employee != employee)
                    {
                        return Break(VerifyFindingCode.WrongChain, employee, seq, seq);
                    }

                    if (envelope.Seq != seq)
                    {
                        return Break(VerifyFindingCode.SeqMismatch, employee, seq, seq);
                    }

                    previous = LedgerV1.EntryHash(previous.Span, line.Span);
                    var checkpoint = false;
                    if (leaves.TryGetValue(seq, out var hashes))
                    {
                        foreach (var hash in hashes)
                        {
                            if (!hash.Span.SequenceEqual(previous.Span))
                            {
                                return Break(VerifyFindingCode.LeafMismatch, employee, seq, proven + 1);
                            }
                        }

                        checkpoint = true;
                    }

                    if (seq == cut.Seq)
                    {
                        if (!cut.EntryHash.Span.SequenceEqual(previous.Span))
                        {
                            return Break(VerifyFindingCode.CutoffMismatch, employee, seq, proven + 1);
                        }

                        checkpoint = true;
                    }

                    if (checkpoint)
                    {
                        proven = seq;
                    }
                }
            }

            var last = chain.Segments[^1].ToSeq;
            return index < lines.Count ? Break(VerifyFindingCode.ExtraEntries, employee, last, last) : null;
        }

        // Step 4: each proof, by day, to its first break; and the files under pruebas/ that are not the proof of a day and an employee.
        private List<VerifyFindingV1> Proofs(ManifestV1 manifest, List<ProofFile> proofFiles)
        {
            var findings = manifest.Files
                .Where(static file => file.Path.StartsWith("pruebas/", StringComparison.Ordinal) && ProofOfPath(file.Path) is null)
                .Select(static file => Finding(VerifyFindingCode.UnexpectedFile, file.Path))
                .ToList();
            foreach (var file in proofFiles)
            {
                if (CheckProof(manifest, file) is { } code)
                {
                    findings.Add(Finding(code, file.Path));
                }
            }

            return findings;
        }

        private VerifyFindingCode? CheckProof(ManifestV1 manifest, ProofFile file)
        {
            var entry = Read(file.Path);
            if (entry.Bytes is null)
            {
                return entry.Problem;
            }

            if (!Jcs.IsCanonical(entry.Bytes))
            {
                return VerifyFindingCode.ProofNotCanonical;
            }

            if (Proof(file.Path) is not { } proof)
            {
                return VerifyFindingCode.MalformedProof;
            }

            if (proof.Tenant != manifest.Tenant)
            {
                return VerifyFindingCode.WrongTenant;
            }

            if (proof.Date != file.Date)
            {
                return VerifyFindingCode.WrongDate;
            }

            if (proof.Leaf.Employee != file.Employee)
            {
                return VerifyFindingCode.WrongEmployee;
            }

            if (!InRange(manifest.Anchors, file.Date) || Read(PackageV1.AnchorPath(file.Date)).Bytes is not { } anchor)
            {
                return VerifyFindingCode.MissingAnchor;
            }

            return ProofV1.Verify(entry.Bytes, anchor).Break is { } @break ? CodeOf(@break) : null;
        }

        // Step 5: the chain of the anchors of the range from the prevAnchorSha256 of its first document, to its first break; and the files under
        // anclajes/ outside the range. Also the start it accepted, when that document can be read.
        private (List<VerifyFindingV1> Findings, VerifyAnchorStartV1? Start) Anchors(ManifestV1 manifest)
        {
            var range = manifest.Anchors;
            var findings = manifest.Files
                .Where(file => file.Path.StartsWith("anclajes/", StringComparison.Ordinal) && (AnchorOfPath(file.Path) is not { } day || !InRange(range, day)))
                .Select(static file => Finding(VerifyFindingCode.UnexpectedFile, file.Path))
                .ToList();
            if (range is null)
            {
                return (findings, null);
            }

            VerifyAnchorStartV1? start = null;
            ReadOnlyMemory<byte> previous = new byte[LedgerV1.HashLength];
            if (Read(PackageV1.AnchorPath(range.From)).Bytes is { } first && Jcs.IsCanonical(first))
            {
                try
                {
                    previous = AnchorDocumentV1.Parse(first).PrevAnchorSha256;
                    start = new VerifyAnchorStartV1(range.From, previous);
                }
                catch (AnchorFormatException)
                {
                    // The chain breaks at its first document (MalformedAnchor), before any link is compared.
                }
            }

            // The documents of the range in order, up to the first day the package does not hold once and readable: one missing is a DayGap there (the
            // chain ends before the range), one repeated, unreadable or too large is its own finding there.
            (DateOnly Day, VerifyFindingCode Code)? stop = null;
            IEnumerable<StoredAnchor> Documents()
            {
                for (var day = range.From; ; day = day.AddDays(1))
                {
                    var entry = Read(PackageV1.AnchorPath(day));
                    if (entry.Bytes is null)
                    {
                        stop = entry.Problem is VerifyFindingCode.MissingFile ? null : (day, entry.Problem!.Value);
                        yield break;
                    }

                    yield return new StoredAnchor(entry.Bytes);
                    if (day == range.To)
                    {
                        yield break;
                    }
                }
            }

            var verdict = AnchorVerifier.Verify(manifest.Tenant, Documents(), range.From, previous, range.To);
            if (stop is { } halt && verdict.Break is AnchorBreak.DayGap && verdict.BrokenAt == halt.Day)
            {
                findings.Add(Finding(halt.Code, PackageV1.AnchorPath(halt.Day)));
            }
            else if (verdict.Break is { } @break)
            {
                findings.Add(Finding(CodeOf(@break), PackageV1.AnchorPath(verdict.BrokenAt ?? range.From)));
            }

            return (findings, start);
        }

        // The proof of a path when the package holds it once and readable and its bytes are a proof of version 1, or null.
        private ProofV1? Proof(string path)
        {
            if (proofs.TryGetValue(path, out var known))
            {
                return known;
            }

            ProofV1? proof = null;
            if (Read(path).Bytes is { } bytes && Jcs.IsCanonical(bytes))
            {
                try
                {
                    proof = ProofV1.Parse(bytes);
                }
                catch (ProofFormatException)
                {
                    proof = null;
                }
            }

            proofs[path] = proof;
            return proof;
        }

        // The whole bytes of the entry of a path, read once: MissingFile when the package does not have it, DuplicateEntry when it has it more than once.
        private Content Read(string path)
        {
            if (contents.TryGetValue(path, out var known))
            {
                return known;
            }

            Content content;
            switch (copies.GetValueOrDefault(path))
            {
                case 0:
                    content = new Content(null, VerifyFindingCode.MissingFile);
                    break;
                case > 1:
                    content = new Content(null, VerifyFindingCode.DuplicateEntry);
                    break;
                default:
                    var (bytes, problem) = ReadAll(indexes[path]);
                    content = new Content(bytes, problem);
                    break;
            }

            contents[path] = content;
            return content;
        }

        // manifest.jws: its form first (even without keys or without a manifest), then the manifest, then the keys, then the signature.
        private (VerifyStepReportV1 Step, string? Kid) CheckSignature(byte[]? manifest, JwksV1? jwks)
        {
            VerifyStepReportV1 Failed(VerifyFindingCode code) => Step(VerifyStep.Signature, [Finding(code, PackageV1.SignaturePath)]);
            VerifyStepReportV1 NotEvaluated(VerifyReason reason) => Step(VerifyStep.Signature, [], reason: reason);

            if (!copies.TryGetValue(PackageV1.SignaturePath, out var count))
            {
                return (Failed(VerifyFindingCode.MissingSignature), null);
            }

            if (count > 1)
            {
                return (Failed(VerifyFindingCode.DuplicateEntry), null);
            }

            var (jws, problem) = ReadAll(indexes[PackageV1.SignaturePath]);
            if (jws is null)
            {
                return (Failed(problem!.Value), null);
            }

            var form = ManifestSignatureV1.Verify(jws, ReadOnlyMemory<byte>.Empty, NoKeys);
            if (form.Break is not SignatureBreak.UnknownKid)
            {
                return (Failed(CodeOf(form.Break!.Value)), form.Kid);
            }

            if (manifest is null)
            {
                return (NotEvaluated(VerifyReason.NoManifest), form.Kid);
            }

            if (jwks is null || jwks.Kids.Count == 0)
            {
                return (NotEvaluated(VerifyReason.NoKeys), form.Kid);
            }

            var verdict = ManifestSignatureV1.Verify(jws, manifest, jwks);
            return (verdict.Break is { } @break ? Failed(CodeOf(@break)) : Step(VerifyStep.Signature, []), verdict.Kid);
        }

        // The whole entry, up to maxEntryBytes: its bytes, or UnreadableEntry or TooLarge.
        private (byte[]? Bytes, VerifyFindingCode? Problem) ReadAll(int index)
        {
            try
            {
                using var stream = source.Open(index);
                if (stream is null)
                {
                    return (null, VerifyFindingCode.UnreadableEntry);
                }

                using var buffer = new MemoryStream();
                var chunk = new byte[81_920];
                int read;
                while ((read = stream.Read(chunk, 0, (int)Math.Min(chunk.Length, maxEntryBytes + 1 - buffer.Length))) > 0)
                {
                    buffer.Write(chunk, 0, read);
                }

                return buffer.Length > maxEntryBytes ? (null, VerifyFindingCode.TooLarge) : (buffer.ToArray(), null);
            }
            catch (Exception exception) when (IsUnreadable(exception))
            {
                return (null, VerifyFindingCode.UnreadableEntry);
            }
        }

        // A listed file present once against its entry: the break, whether it could not be read, and its bytes when asked for and it matches.
        private (FileBreak? Break, bool Unreadable, byte[]? Content) Compare(int index, ManifestFileV1 file, bool keep)
        {
            try
            {
                using var stream = source.Open(index);
                if (stream is null)
                {
                    return (null, true, null);
                }

                using var copy = keep ? new MemoryStream() : null;
                var mismatch = ManifestV1.CompareBytes(file, stream, copy);
                return (mismatch, false, mismatch is null ? copy?.ToArray() : null);
            }
            catch (Exception exception) when (IsUnreadable(exception))
            {
                return (null, true, null);
            }
        }
    }
}

/// <summary>
/// The entries of a package for <see cref="PackageVerifierV1"/>: the path of each entry, in the order of the entries (a repeated path is repeated), and
/// a function that opens the bytes of an entry by its index. Whoever lists the entries leaves out the entries of directories of a ZIP: they are not
/// files. The verifier opens an entry at most once and reads each stream at most to its end.
/// </summary>
/// <remarks>
/// An <see cref="IOException"/>, <see cref="InvalidDataException"/>, <see cref="NotSupportedException"/> or <see cref="UnauthorizedAccessException"/>
/// thrown when opening or reading an entry (a damaged or encrypted entry of a ZIP, a file of a folder that cannot be read), or a null stream, is the
/// finding <see cref="VerifyFindingCode.UnreadableEntry"/>. Any other exception is a fault of the source and propagates.
/// </remarks>
public sealed class PackageSource
{
    private readonly Func<int, Stream?> open;

    /// <summary>Creates the source.</summary>
    /// <param name="paths">The path of each entry, in the order of the entries.</param>
    /// <param name="open">Opens the entry of an index of <paramref name="paths"/>.</param>
    public PackageSource(IReadOnlyList<string> paths, Func<int, Stream?> open)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(open);
        Paths = paths;
        this.open = open;
    }

    /// <summary>The path of each entry, in the order of the entries.</summary>
    public IReadOnlyList<string> Paths { get; }

    /// <summary>Opens the entry of an index of <see cref="Paths"/>.</summary>
    public Stream? Open(int index) => open(index);
}

/// <summary>The options of <see cref="PackageVerifierV1.Verify"/>.</summary>
public sealed record PackageVerifierOptions
{
    // Before Default: static initializers run in the order of the text, and Default reads it.

    /// <summary>The <c>tool</c> of the report written by this library: <c>Jornada.Verifier/{major.minor.build}</c>.</summary>
    public static string DefaultTool { get; } =
        "Jornada.Verifier/" + (typeof(PackageVerifierV1).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

    /// <summary>The defaults.</summary>
    public static PackageVerifierOptions Default { get; } = new();

    /// <summary>The <c>tool</c> of the report: the implementation that writes it (the CLI names itself). <see cref="DefaultTool"/> by default.</summary>
    public string Tool { get; init; } = DefaultTool;

    /// <summary>
    /// The most bytes the verifier reads into memory from one entry: <c>manifest.json</c>, <c>manifest.jws</c> and each <c>.jsonl</c> whose lines it
    /// counts (<see cref="PackageVerifierV1.DefaultMaxEntryBytes"/> by default). A larger one is <see cref="VerifyFindingCode.TooLarge"/>. Every other file
    /// is hashed as it is read, up to one byte past the size the manifest lists.
    /// </summary>
    public long MaxEntryBytes { get; init; } = PackageVerifierV1.DefaultMaxEntryBytes;
}
