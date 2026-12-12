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
/// Step 1 (its findings are sorted, so the order of work does not show): the entries alone (<see cref="VerifyFindingCode.DuplicateEntry"/>,
/// <see cref="VerifyFindingCode.CaseCollision"/>); <c>manifest.json</c> with <see cref="ManifestV1.Read"/>; each file against the manifest, the walk
/// of <see cref="ManifestV1.VerifyFiles"/> (a repeated path is <see cref="VerifyFindingCode.DuplicateEntry"/> instead of
/// <see cref="FileBreak.ExtraFile"/>), and the lines of each <c>.jsonl</c> that matches against its <c>rows</c>; and the references of the manifest to
/// files it must list (ADR-IMP-010 §10): its template, the file of each chain, the proof of each <c>baseDate</c> and the anchor of each day of its
/// range. The rows of a <c>.csv</c> are of step 6 (31c-2), which needs a reader of RFC 4180.
/// </para>
/// <para>
/// Memory (SEC-009): the bytes of an entry are dropped as soon as they have been used, never kept for a later step, so the memory of a verification
/// does not grow with the entries of the package: one with thousands of chains of up to <see cref="PackageVerifierOptions.MaxEntryBytes"/> that
/// compress to a few KB each needs what two of them need. Each entry is opened once, in this order: <c>manifest.json</c> and <c>manifest.jws</c>; the
/// anchors of the range by day, each one with the proofs of its day, which are checked against it while it is at hand (of a proof only its leaf, for
/// step 3, and its finding are kept); the file of each chain, which step 1 compares and step 3 walks in the same reading; and every other file, which
/// step 1 hashes as it reads it (a <c>.jsonl</c> with <c>rows</c> is kept, up to the limit, only while its lines are counted). At any time the verifier
/// holds the bytes of at most two entries (<c>manifest.json</c> and <c>manifest.jws</c>, or an anchor and one proof of its day), the buffers of reading
/// and parsing the entry it is using (a few times its size), the manifest it read, and a few values for each path of the manifest and of the package.
/// The lines of a chain are counted and walked without a list of them.
/// </para>
/// <para>
/// Step 2: <c>manifest.jws</c> with <see cref="ManifestSignatureV1.Verify(ReadOnlyMemory{byte}, ReadOnlyMemory{byte}, JwksV1)"/>. Its form is checked
/// even without keys or without a manifest (a malformed token fails); then, without a usable <c>manifest.json</c> it is not evaluated
/// (<see cref="VerifyReason.NoManifest"/>), and without keys either (<see cref="VerifyReason.NoKeys"/>). The keys never come from the package.
/// </para>
/// <para>
/// Steps 3 to 5 read what the package holds, whether its bytes match the manifest or not (step 1 says whether they do): so a chain whose file was
/// changed is still walked, and the report names its worker and its <c>seq</c> (<see cref="VerifyReportV1.ChainBreak"/>, TST-041). Each entry they
/// use (the file of each chain, each proof, each anchor of the range) is read whole, up to <see cref="PackageVerifierOptions.MaxEntryBytes"/>, and
/// step 1 compares it in that same reading, up to one byte past the size the manifest lists: no entry is read twice, so steps 1 and 3 to 5 judge the
/// same bytes.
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

    private static VerifyFindingV1 Finding(VerifyFindingCode code, string path) => new(code, Printable(path));

    private static void AddFinding(List<VerifyFindingV1> findings, VerifyFindingCode? code, string path)
    {
        if (code is { } found)
        {
            findings.Add(Finding(found, path));
        }
    }

    // The number of lines of a ledger file as PackageV1.ParseLedgerLines reads them, or -1 when it refuses them; without a list of them.
    private static long CountLines(byte[] content)
    {
        try
        {
            return PackageV1.ReadLedgerLines(content).LongCount();
        }
        catch (LedgerFormatException)
        {
            return -1;
        }
    }

    // An entry of the package as steps 3 to 5 read it: its whole bytes, or why they are not at hand (MissingFile, DuplicateEntry, UnreadableEntry or
    // TooLarge); and, for a listed .jsonl whose lines step 1 counted in the same reading, how many it has (-1 when the strict reader refuses them).
    private sealed record Content(byte[]? Bytes, VerifyFindingCode? Problem, long? Lines = null);

    // A proof of step 4: its path, the day and the employee of its path.
    private sealed record ProofFile(string Path, DateOnly Date, Guid Employee);

    // Step 5, one document at a time: the chain of the anchors of the range from the prevAnchorSha256 of its first document (the start, accepted as it
    // is), to its first break. Each document is checked as AnchorVerifier checks the chain of a range, against the SHA-256 of the one before, and only
    // its own SHA-256 is kept.
    private sealed class AnchorChain(Guid tenant, ManifestAnchorsV1 range)
    {
        private ReadOnlyMemory<byte> previous = new byte[LedgerV1.HashLength];

        internal VerifyAnchorStartV1? Start { get; private set; }

        internal VerifyFindingV1? Break { get; private set; }

        // Whether the chain broke or reached the last day of the range: no later day is linked.
        internal bool Done { get; private set; }

        internal void Link(DateOnly day, Content anchor)
        {
            if (anchor.Bytes is not { } bytes)
            {
                // The chain ends before the range: a document missing is a DayGap there, one repeated, unreadable or too large is its own finding there.
                Stop(anchor.Problem is VerifyFindingCode.MissingFile ? VerifyFindingCode.DayGap : anchor.Problem!.Value, day);
                return;
            }

            if (day == range.From && Jcs.IsCanonical(bytes))
            {
                try
                {
                    previous = AnchorDocumentV1.Parse(bytes).PrevAnchorSha256;
                    Start = new VerifyAnchorStartV1(day, previous);
                }
                catch (AnchorFormatException)
                {
                    // The chain breaks at its first document (MalformedAnchor), before any link is compared.
                }
            }

            var verdict = AnchorVerifier.Verify(tenant, [new StoredAnchor(bytes)], day, previous);
            if (verdict.Break is { } @break)
            {
                Stop(CodeOf(@break), verdict.BrokenAt ?? day);
                return;
            }

            previous = verdict.LastAnchorSha256;
            Done = day == range.To;
        }

        private void Stop(VerifyFindingCode code, DateOnly day)
        {
            Break = Finding(code, PackageV1.AnchorPath(day));
            Done = true;
        }
    }

    private sealed class Run(PackageSource source, long maxEntryBytes)
    {
        private readonly Dictionary<string, int> copies = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> indexes = new(StringComparer.Ordinal);

        // The findings of step 1, to which the reading of each entry of steps 3 to 5 adds its own.
        private readonly List<VerifyFindingV1> files = [];

        // The files the manifest lists, by path, and those step 1 compared while steps 3 to 5 read them.
        private readonly Dictionary<string, ManifestFileV1> listed = new(StringComparer.Ordinal);
        private readonly HashSet<string> compared = new(StringComparer.Ordinal);

        // What step 3 keeps of each proof once step 4 has read it: its leaf when its bytes are a canonical proof of version 1, else null. Never its bytes.
        private readonly Dictionary<string, AnchorLeafV1?> leaves = new(StringComparer.Ordinal);

        internal VerifyReportV1 Verify(JwksV1? jwks, string tool)
        {
            for (var index = 0; index < source.Paths.Count; index++)
            {
                var path = source.Paths[index];
                copies[path] = copies.GetValueOrDefault(path) + 1;
                indexes.TryAdd(path, index);
            }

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

            var (manifest, otherVersion, manifestSha256, signature, kid) = ReadHead(jwks);
            long uncounted = 0;
            VerifyAnchorStartV1? anchorStart = null;
            List<VerifyStepReportV1> checks;
            if (manifest is not null)
            {
                foreach (var file in manifest.Files)
                {
                    listed.TryAdd(file.Path, file);
                }

                // Each entry steps 3 to 5 use is read once, and step 1 compares it in that reading: the anchors by day with the proofs of each day,
                // then the chains. Then every other file.
                var proofFiles = ProofFiles(manifest);
                var (proofs, anchors, start) = ProofsAndAnchors(manifest, proofFiles);
                var chains = Chains(manifest, proofFiles);
                CompareFiles(manifest);
                uncounted = CheckReferences(manifest, files);
                anchorStart = start;
                checks =
                [
                    Step(VerifyStep.Chains, chains),
                    Step(VerifyStep.Proofs, proofs),
                    Step(VerifyStep.Anchors, anchors, reason: manifest.Anchors is null ? VerifyReason.NoAnchors : null),
                ];
            }
            else
            {
                var reason = otherVersion ? VerifyReason.UnsupportedVersion : VerifyReason.NoManifest;
                checks = [.. new[] { VerifyStep.Chains, VerifyStep.Proofs, VerifyStep.Anchors }.Select(step => Step(step, [], reason: reason))];
            }

            List<VerifyStepReportV1> steps =
            [
                Step(VerifyStep.Files, files, uncounted, otherVersion ? VerifyReason.UnsupportedVersion : null),
                signature,
                .. checks,
                Step(VerifyStep.Data, [], reason: VerifyReason.NotImplemented),
            ];
            var package = new VerifyPackageV1(manifest?.Folio, manifest?.VerificationCode, manifestSha256, kid);
            return new VerifyReportV1(tool, package, steps) { AnchorStart = anchorStart };
        }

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

        // manifest.json and step 2: the manifest when it is one of version 1, whether it is of another version, the SHA-256 of its bytes and the
        // signature. Its bytes are not kept past here.
        private (ManifestV1? Manifest, bool OtherVersion, ReadOnlyMemory<byte>? Sha256, VerifyStepReportV1 Signature, string? Kid) ReadHead(JwksV1? jwks)
        {
            var (bytes, manifest, otherVersion) = ReadManifest();
            var (signature, kid) = CheckSignature(bytes, jwks);

            // Typed as nullable: a bare null would become an empty ReadOnlyMemory through the implicit conversion of a null byte[].
            ReadOnlyMemory<byte>? sha256 = bytes is null ? null : (ReadOnlyMemory<byte>?)SHA256.HashData(bytes);
            return (manifest, otherVersion, sha256, signature, kid);
        }

        // manifest.json: its bytes when the package has exactly one that can be read, and the manifest when they are one of version 1.
        private (byte[]? Bytes, ManifestV1? Manifest, bool OtherVersion) ReadManifest()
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

        // Each listed file that steps 3 to 5 did not read against the manifest, as ManifestV1.VerifyFiles walks them but to the end, and the lines of
        // each .jsonl that matches: read up to one byte past its size, and kept up to maxEntryBytes while its lines are counted. A file that steps 3 to
        // 5 read was compared in that reading.
        private void CompareFiles(ManifestV1 manifest)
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

                if (file is null || compared.Contains(path))
                {
                    continue;
                }

                var lines = file.Rows is not null && path.EndsWith(".jsonl", StringComparison.Ordinal);
                var (mismatch, unreadable, content) = Compare(indexes[path], file, lines && file.Bytes <= maxEntryBytes);
                if (unreadable)
                {
                    files.Add(Finding(VerifyFindingCode.UnreadableEntry, path));
                }
                else if (mismatch is { } @break)
                {
                    files.Add(Finding(CodeOf(@break), path));
                }
                else if (lines)
                {
                    files.AddRange(CheckRows(path, file, content is null ? null : CountLines(content)));
                }
            }
        }

        // The lines of a .jsonl that matches against its rows: TooLarge when its bytes are not at hand (null), MalformedLines when the strict reader
        // refuses them (-1), RowsMismatch when they are another number.
        private static IEnumerable<VerifyFindingV1> CheckRows(string path, ManifestFileV1 file, long? lines)
        {
            if (lines is null)
            {
                yield return Finding(VerifyFindingCode.TooLarge, path);
            }
            else if (lines < 0)
            {
                yield return Finding(VerifyFindingCode.MalformedLines, path);
            }
            else if (lines != file.Rows)
            {
                yield return new VerifyFindingV1(VerifyFindingCode.RowsMismatch, Printable(path), file.Rows, lines);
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

        // Steps 4 and 5, and the leaf of each proof for step 3: the anchors of the range by day, each one read once with the proofs of its day, which
        // are checked against it before it is dropped. Step 5 links the days from the first one of the range to its first break; then the days it did
        // not reach that have a proof or a listed anchor are read; a proof of a day outside the range has no anchor. Also the files under pruebas/ that
        // are not the proof of a day and an employee, and those under anclajes/ outside the range.
        private (List<VerifyFindingV1> Proofs, List<VerifyFindingV1> Anchors, VerifyAnchorStartV1? Start) ProofsAndAnchors(ManifestV1 manifest, List<ProofFile> proofFiles)
        {
            var range = manifest.Anchors;
            var proofs = manifest.Files
                .Where(static file => file.Path.StartsWith("pruebas/", StringComparison.Ordinal) && ProofOfPath(file.Path) is null)
                .Select(static file => Finding(VerifyFindingCode.UnexpectedFile, file.Path))
                .ToList();
            var anchors = manifest.Files
                .Where(file => file.Path.StartsWith("anclajes/", StringComparison.Ordinal) && (AnchorOfPath(file.Path) is not { } day || !InRange(range, day)))
                .Select(static file => Finding(VerifyFindingCode.UnexpectedFile, file.Path))
                .ToList();

            // The days of the range whose anchor is read, each one with the proofs of that day in the order of their paths.
            var days = new SortedDictionary<DateOnly, List<ProofFile>>();
            foreach (var file in proofFiles)
            {
                if (!InRange(range, file.Date))
                {
                    AddFinding(proofs, CheckProof(manifest, file, anchor: null), file.Path);
                }
                else if (days.TryGetValue(file.Date, out var ofDay))
                {
                    ofDay.Add(file);
                }
                else
                {
                    days[file.Date] = [file];
                }
            }

            if (range is null)
            {
                return (proofs, anchors, null);
            }

            foreach (var file in manifest.Files)
            {
                if (AnchorOfPath(file.Path) is { } day && InRange(range, day))
                {
                    days.TryAdd(day, []);
                }
            }

            var chain = new AnchorChain(manifest.Tenant, range);
            for (var day = range.From; ; day = day.AddDays(1))
            {
                if (days.TryGetValue(day, out var ofDay))
                {
                    days.Remove(day);
                }

                ReadAnchor(manifest, day, ofDay ?? [], proofs, chain);
                if (chain.Done)
                {
                    break;
                }
            }

            if (chain.Break is { } broken)
            {
                anchors.Add(broken);
            }

            foreach (var (day, ofDay) in days)
            {
                ReadAnchor(manifest, day, ofDay, proofs, chain: null);
            }

            return (proofs, anchors, chain.Start);
        }

        // The anchor of a day, read once: step 1 compares it when the manifest lists it, the proofs of its day are checked against it, and step 5 links it
        // when it walks that day. Its bytes are dropped when this returns.
        private void ReadAnchor(ManifestV1 manifest, DateOnly day, List<ProofFile> ofDay, List<VerifyFindingV1> proofs, AnchorChain? chain)
        {
            var anchor = Load(PackageV1.AnchorPath(day));
            foreach (var file in ofDay)
            {
                AddFinding(proofs, CheckProof(manifest, file, anchor.Bytes), file.Path);
            }

            chain?.Link(day, anchor);
        }

        // A proof, read once: its first break against the bytes of the anchor of its day (null when that day is outside the range or the package does not
        // hold its anchor once and readable), and its leaf, kept for step 3.
        private VerifyFindingCode? CheckProof(ManifestV1 manifest, ProofFile file, byte[]? anchor)
        {
            var entry = Load(file.Path);
            var canonical = entry.Bytes is { } bytes && Jcs.IsCanonical(bytes);
            ProofV1? proof = null;
            if (canonical)
            {
                try
                {
                    proof = ProofV1.Parse(entry.Bytes!);
                }
                catch (ProofFormatException)
                {
                    proof = null;
                }
            }

            leaves[file.Path] = proof?.Leaf;
            if (entry.Bytes is null)
            {
                return entry.Problem;
            }

            if (!canonical)
            {
                return VerifyFindingCode.ProofNotCanonical;
            }

            if (proof is null)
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

            if (anchor is null)
            {
                return VerifyFindingCode.MissingAnchor;
            }

            return ProofV1.Verify(proof, anchor).Break is { } @break ? CodeOf(@break) : null;
        }

        // Step 3: each chain of the ledger, by employee, to its first break, each one read once after the proofs; and the files under ledger/ of no chain.
        private List<VerifyFindingV1> Chains(ManifestV1 manifest, List<ProofFile> proofFiles)
        {
            var paths = manifest.Ledger.Select(static chain => PackageV1.LedgerPath(chain.Employee)).ToHashSet(StringComparer.Ordinal);
            var findings = manifest.Files
                .Where(file => file.Path.StartsWith("ledger/", StringComparison.Ordinal) && !paths.Contains(file.Path))
                .Select(static file => Finding(VerifyFindingCode.UnexpectedFile, file.Path))
                .ToList();

            // The leaf of every proof of an employee is a checkpoint of his chain, by seq.
            var checkpoints = new Dictionary<Guid, Dictionary<long, List<ReadOnlyMemory<byte>>>>();
            foreach (var file in proofFiles)
            {
                if (leaves.GetValueOrDefault(file.Path) is { } leaf && leaf.Employee == file.Employee)
                {
                    if (!checkpoints.TryGetValue(file.Employee, out var bySeq))
                    {
                        checkpoints[file.Employee] = bySeq = [];
                    }

                    if (!bySeq.TryGetValue(leaf.Seq, out var hashes))
                    {
                        bySeq[leaf.Seq] = hashes = [];
                    }

                    hashes.Add(leaf.EntryHash);
                }
            }

            var cut = manifest.Cutoff.Chains.ToDictionary(static chain => chain.Employee);
            foreach (var chain in manifest.Ledger)
            {
                var ofEmployee = checkpoints.GetValueOrDefault(chain.Employee) ?? new Dictionary<long, List<ReadOnlyMemory<byte>>>();
                if (Walk(manifest.Tenant, chain, cut[chain.Employee], ofEmployee) is { } found)
                {
                    findings.Add(found);
                }
            }

            return findings;
        }

        // The first break of a chain: its file, then segment by segment its start, each line in its place and each checkpoint. Its bytes are dropped
        // when this returns.
        private VerifyFindingV1? Walk(Guid tenant, ManifestLedgerV1 chain, ManifestChainV1 cut, Dictionary<long, List<ReadOnlyMemory<byte>>> checkpoints)
        {
            var employee = chain.Employee;
            var first = chain.Segments[0].FromSeq;
            var entry = Load(PackageV1.LedgerPath(employee));
            if (entry.Bytes is not { } bytes)
            {
                return Break(entry.Problem!.Value, employee, first, first);
            }

            if ((entry.Lines ?? CountLines(bytes)) < 0)
            {
                return Break(VerifyFindingCode.MalformedLines, employee, first, first);
            }

            using var lines = PackageV1.ReadLedgerLines(bytes).GetEnumerator();
            foreach (var segment in chain.Segments)
            {
                ReadOnlyMemory<byte> previous;
                if (segment.BaseDate is { } baseDate)
                {
                    if (leaves.GetValueOrDefault(PackageV1.ProofPath(baseDate, employee)) is not { } leaf)
                    {
                        return Break(VerifyFindingCode.MissingBase, employee, segment.FromSeq, segment.FromSeq);
                    }

                    if (leaf.Employee != employee || leaf.Seq != segment.FromSeq - 1)
                    {
                        return Break(VerifyFindingCode.BaseNotLeaf, employee, segment.FromSeq, segment.FromSeq);
                    }

                    previous = leaf.EntryHash;
                }
                else
                {
                    previous = LedgerV1.Genesis(tenant, employee);
                }

                // The last seq a checkpoint proved: the entry before the segment, at first.
                var proven = segment.FromSeq - 1;
                for (var seq = segment.FromSeq; seq <= segment.ToSeq; seq++)
                {
                    if (!lines.MoveNext())
                    {
                        return Break(VerifyFindingCode.MissingEntries, employee, seq, seq);
                    }

                    var line = lines.Current;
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
                    if (checkpoints.TryGetValue(seq, out var hashes))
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
            return lines.MoveNext() ? Break(VerifyFindingCode.ExtraEntries, employee, last, last) : null;
        }

        // The whole bytes of the entry of a path, read once and kept by the caller only while it uses them: MissingFile when the package does not have
        // it, DuplicateEntry when it has it more than once. When the manifest lists it, step 1 compares it in the same reading and, for a .jsonl with
        // rows, counts its lines.
        private Content Load(string path)
        {
            switch (copies.GetValueOrDefault(path))
            {
                case 0:
                    return new Content(null, VerifyFindingCode.MissingFile);
                case > 1:
                    return new Content(null, VerifyFindingCode.DuplicateEntry);
            }

            var file = listed.GetValueOrDefault(path);
            var (bytes, problem, mismatch, unreadable) = ReadWhole(indexes[path], file);
            var content = new Content(bytes, problem);
            if (file is null)
            {
                return content;
            }

            // Step 1, as CompareFiles judges any other file: an entry that cannot be read up to its listed size plus one byte is not compared either.
            // A failure after that (the entry is longer than listed) is the SizeMismatch of the comparison, and the entry is unreadable only for the
            // step that reads it whole.
            compared.Add(path);
            if (unreadable)
            {
                files.Add(Finding(VerifyFindingCode.UnreadableEntry, path));
                return content;
            }

            if (mismatch is { } @break)
            {
                files.Add(Finding(CodeOf(@break), path));
                return content;
            }

            if (file.Rows is null || !path.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                return content;
            }

            long? lines = bytes is null ? null : CountLines(bytes);
            files.AddRange(CheckRows(path, file, lines));
            return content with { Lines = lines };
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
            var (bytes, problem, _, _) = ReadWhole(index, file: null);
            return (bytes, problem);
        }

        // The whole entry up to maxEntryBytes (its bytes, or UnreadableEntry or TooLarge) and, when the manifest lists it, its comparison of step 1, in one
        // reading of the stream as far as the farther of the two needs: one byte past the limit, one byte past the listed size, or its end. A failure of
        // the stream spoils only the readings that had not ended, so each one gives what reading the entry on its own would give.
        private (byte[]? Bytes, VerifyFindingCode? Problem, FileBreak? Mismatch, bool Unreadable) ReadWhole(int index, ManifestFileV1? file)
        {
            var whole = maxEntryBytes + 1;
            var compare = file is null ? 0 : file.Bytes + 1;
            var end = Math.Max(whole, compare);
            using var buffer = new MemoryStream();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long position = 0;
            var tooLarge = false;
            try
            {
                using var stream = source.Open(index);
                if (stream is null)
                {
                    return (null, VerifyFindingCode.UnreadableEntry, null, file is not null);
                }

                var chunk = new byte[81_920];
                int read;
                while (position < end && (read = stream.Read(chunk, 0, (int)Math.Min(chunk.Length, end - position))) > 0)
                {
                    if (!tooLarge && position + read >= whole)
                    {
                        // Larger than the limit: its bytes are not kept, while step 1 may still read on.
                        tooLarge = true;
                        buffer.SetLength(0);
                        buffer.Capacity = 0;
                    }
                    else if (!tooLarge)
                    {
                        buffer.Write(chunk, 0, read);
                    }

                    if (position < compare)
                    {
                        hash.AppendData(chunk, 0, (int)Math.Min(read, compare - position));
                    }

                    position += read;
                }
            }
            catch (Exception exception) when (IsUnreadable(exception))
            {
                // The whole reading failed. Step 1 had ended when the stream failed past the listed size plus one byte: its comparison stands (the
                // entry is longer than listed, SizeMismatch), as Compare, which stops there, would judge the same file outside ledger/ (31b-1, from the
                // review of #360). Only a failure inside that window makes step 1 unreadable too.
                var problem = tooLarge ? VerifyFindingCode.TooLarge : VerifyFindingCode.UnreadableEntry;
                return file is not null && position >= compare
                    ? (null, problem, Mismatch(file, position, compare, hash), false)
                    : (null, problem, null, file is not null);
            }

            var mismatch = file is null ? null : Mismatch(file, position, compare, hash);
            return tooLarge ? (null, VerifyFindingCode.TooLarge, mismatch, false) : (buffer.ToArray(), null, mismatch, false);
        }

        // The comparison of step 1 of a listed file read up to `position`, of which the first `compare` bytes (its listed size plus one) were hashed.
        private static FileBreak? Mismatch(ManifestFileV1 file, long position, long compare, IncrementalHash hash) =>
            Math.Min(position, compare) != file.Bytes ? FileBreak.SizeMismatch
            : !hash.GetHashAndReset().AsSpan().SequenceEqual(file.Sha256.Span) ? FileBreak.Sha256Mismatch
            : null;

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
/// files. The verifier opens an entry at most once, also one larger than <see cref="PackageVerifierOptions.MaxEntryBytes"/>, and reads each stream at
/// most to its end; it does not keep the bytes of an entry once it has used them (see the remarks of <see cref="PackageVerifierV1"/>).
/// <see cref="FromZip"/> and <see cref="FromDirectory"/> give the source of a ZIP and of a folder as the CLI <c>jornada-verify</c> and the reference
/// verifier read them.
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

    /// <summary>
    /// The entries of a ZIP (BLK-F1-031 part 31b-1): each entry that is not a directory, by its name, in the order of the central directory, read under
    /// the strict rules of the reading of the reference verifier (ADR-IMP-012 point 14), without extracting anything to disk. A damaged, encrypted or
    /// otherwise unreadable entry is <see cref="VerifyFindingCode.UnreadableEntry"/> when the verifier reads it.
    /// </summary>
    /// <param name="archive">The bytes of the ZIP, a stream that can read and seek. It belongs to the caller, who keeps it open while the source is used
    /// and disposes of it afterwards; the source moves its position.</param>
    /// <exception cref="ArgumentException">The stream cannot read or cannot seek.</exception>
    /// <exception cref="InvalidDataException">The bytes are not a ZIP that can be read: there is no package to verify (the CLI exits with code 1).</exception>
    /// <exception cref="IOException">The stream failed.</exception>
    public static PackageSource FromZip(Stream archive) => PackageZip.Read(archive);

    /// <summary>
    /// The files under a folder (BLK-F1-031 part 31b-1), as the <c>directory_source</c> of the reference verifier lists them: every entry that is not a
    /// folder, hidden ones too, with its path relative to the folder joined by <c>/</c>, in ordinal order of UTF-16 code units. A symbolic link (or
    /// junction), to a file or to a folder, is never followed: it is an entry that cannot be read (<see cref="VerifyFindingCode.UnreadableEntry"/>).
    /// Whatever else the system lists that is not a folder (a pipe, a socket, a device) is opened as a file. The folder itself may be a link.
    /// </summary>
    /// <param name="root">The folder.</param>
    /// <exception cref="IOException">The folder, or a folder under it, cannot be listed (<see cref="DirectoryNotFoundException"/> among them).</exception>
    /// <exception cref="UnauthorizedAccessException">The folder, or a folder under it, cannot be listed.</exception>
    public static PackageSource FromDirectory(string root) => PackageFolder.Read(root);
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
    /// The most bytes the verifier reads into memory from one entry (<see cref="PackageVerifierV1.DefaultMaxEntryBytes"/> by default):
    /// <c>manifest.json</c>, <c>manifest.jws</c>, each <c>.jsonl</c> whose lines it counts, and the file of each chain, each proof and each anchor of the
    /// range. A larger one is <see cref="VerifyFindingCode.TooLarge"/>. Every other file is hashed as it is read, up to one byte past the size the
    /// manifest lists. It bounds each entry; their sum needs no bound of its own, since the verifier holds the bytes of at most two entries at a time
    /// (see the remarks of <see cref="PackageVerifierV1"/>).
    /// </summary>
    public long MaxEntryBytes { get; init; } = PackageVerifierV1.DefaultMaxEntryBytes;
}
