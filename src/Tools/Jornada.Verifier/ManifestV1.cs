using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jornada.Verifier;

/// <summary>
/// <c>jornada-manifest/v1</c>: the manifest <c>manifest.json</c> of the evidence package for the authority (05 §5.7, 04 REP-028, RF-AUT-003;
/// ADR-IMP-010):
/// <c>{"v":1,"kind":"AuthorityExport","folio","verificationCode","tenant","employer":{"id","legalName","rfc","registrations":[…]},"scope":{"from","to","workSites":[…],"employees":[…]|null},"reason":{"code","reference"},"sensitive":{"coordinates","selfies"},"template":{"code","version","path"},"ruleSetVersions":[…],"generatedAt","generatedBy","generator","cutoff":{"basis":"ChainHeadSeq","takenAt","chains":[{"employee","seq","entryHash"}]},"ledger":[{"employee","segments":[{"fromSeq","toSeq","baseDate"}]}],"anchors":{"from","to"}|null,"files":[{"path","sha256","bytes","rows"}]}</c>.
/// The file holds exactly its canonical bytes, which <c>manifest.jws</c> signs (BLK-F1-030 part 30a-2).
/// </summary>
/// <remarks>
/// <para>
/// The bytes follow the rules of <c>jornada-anchor/v1</c>: the canonical form (JCS) without whitespace or a final line feed, ids as lowercase UUIDs,
/// hashes as 64 lowercase hex digits, days as <c>yyyy-MM-dd</c>, instants in RFC 3339 UTC with milliseconds. The reader is strict, and its rules run
/// in three phases over the whole manifest, so that two verifiers that walk it in a different order still name the same first
/// <see cref="ManifestError"/>: every value in its form (<see cref="ManifestError.Malformed"/>), then every list in its order
/// (<see cref="ManifestError.NotSorted"/>), then the values that must agree with each other (<see cref="ManifestError.Inconsistent"/>).
/// </para>
/// <para>
/// The lengths of free text (<c>legalName</c>, <c>reference</c>) count UTF-16 code units, as the <c>nvarchar</c> columns they come from do; every other
/// text is ASCII, or the <c>Ñ</c> of an RFC, where code points and code units count the same.
/// </para>
/// </remarks>
/// <param name="Folio">The folio of the package: the <c>exportId</c> (06 ENT-ExportJob).</param>
/// <param name="VerificationCode">
/// The code of verification (07 <c>V7Q2-K9M4-XP3D</c>): 12 characters of Crockford's base32, in three groups of 4 joined by hyphens,
/// <c>^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){2}$</c>. <c>SUPUESTO:</c> drawn at random, not derived from the content: it is the key of
/// <c>/verify</c> (BLK-F1-031), and the manifest that declares it cannot contain its own hash.
/// </param>
/// <param name="Tenant">The tenant.</param>
/// <param name="Employer">The employer (razón social) of the package.</param>
/// <param name="Scope">The period and the filters of the request.</param>
/// <param name="Reason">The reason and the reference of the request (RF-AUT-005).</param>
/// <param name="Sensitive">Whether the package includes exact coordinates or selfies (RF-AUT-002 CA2).</param>
/// <param name="Template">The template the files of <c>datos/</c> follow (RF-AUT-006).</param>
/// <param name="RuleSetVersions">The <c>RuleSetVersion</c> of the workdays exported (RN-222): printable ASCII without spaces, 1 to 32 characters
/// (06 vc(32)), sorted by ordinal text without repeating any.</param>
/// <param name="GeneratedAt">When the package was generated, as the canonical form writes an instant (<see cref="LedgerV1.FormatInstant"/>).</param>
/// <param name="GeneratedBy">The user who asked for it.</param>
/// <param name="Generator">The version of the system that generated it, as the <c>generator</c> of <c>anchor.json</c>: printable ASCII without
/// spaces, 1 to 48 characters.</param>
/// <param name="Cutoff">The <c>seq</c> of the chain of each employee fixed when the generation started (REP-028).</param>
/// <param name="Ledger">The segments of each chain in <c>ledger/</c>, sorted by employee (<see cref="AnchorV1.CompareIds"/>) without repeating any.</param>
/// <param name="Anchors">The contiguous range of days with <c>anclajes/{date}.json</c> in the package, or null when no day is anchored yet.</param>
/// <param name="Files">Each file of the package but <c>manifest.json</c> and <c>manifest.jws</c>, sorted by ordinal path without repeating any, not even
/// under ASCII case folding (<see cref="PackageV1.FoldCase"/>).</param>
public sealed partial record ManifestV1(
    Guid Folio,
    string VerificationCode,
    Guid Tenant,
    ManifestEmployerV1 Employer,
    ManifestScopeV1 Scope,
    ManifestReasonV1 Reason,
    ManifestSensitiveV1 Sensitive,
    ManifestTemplateV1 Template,
    IReadOnlyList<string> RuleSetVersions,
    string GeneratedAt,
    Guid GeneratedBy,
    string Generator,
    ManifestCutoffV1 Cutoff,
    IReadOnlyList<ManifestLedgerV1> Ledger,
    ManifestAnchorsV1? Anchors,
    IReadOnlyList<ManifestFileV1> Files)
{
    /// <summary>The name of the specification.</summary>
    public const string Specification = "jornada-manifest/v1";

    /// <summary>The value of <c>v</c> in every manifest of this version.</summary>
    public const int Version = 1;

    /// <summary>The value of <c>kind</c>: the package for the authority (REP-028).</summary>
    public const string AuthorityExport = "AuthorityExport";

    /// <summary>The value of <c>cutoff.basis</c> (07 API-Exports): the cut is the <c>seq</c> of the head of each chain.</summary>
    public const string ChainHeadSeq = "ChainHeadSeq";

    /// <summary>The longest <c>employer.legalName</c>, in UTF-16 code units (06 ENT-Employer <c>LegalName</c> nvc(254)).</summary>
    public const int MaxLegalNameLength = 254;

    /// <summary>
    /// The longest <c>reason.reference</c>, in UTF-16 code units. The column of the request holds 120 today (06 ENT-ExportJob <c>Reference</c>
    /// nvc(120)); the manifest admits more so that a longer column does not need <c>v:2</c>.
    /// </summary>
    public const int MaxReferenceLength = 500;

    /// <summary>The longest <c>RuleSetVersion</c> (06 vc(32)).</summary>
    public const int MaxRuleSetVersionLength = 32;

    /// <summary>The longest <c>template.code</c> (06 ENT-AuthorityExportTemplate <c>Code</c> vc(64)).</summary>
    public const int MaxTemplateCodeLength = 64;

    private static readonly string[] Keys =
    [
        "anchors", "cutoff", "employer", "files", "folio", "generatedAt", "generatedBy", "generator", "kind", "ledger", "reason", "ruleSetVersions",
        "scope", "sensitive", "template", "tenant", "v", "verificationCode",
    ];

    /// <summary>The canonical bytes of the manifest: what <c>manifest.json</c> holds and <c>manifest.jws</c> signs.</summary>
    /// <exception cref="ArgumentException">A value is out of its form, a list is not in its order or repeats an item, or two values disagree: whatever
    /// <see cref="Parse"/> would refuse (the message says which).</exception>
    public byte[] Canonicalize()
    {
        if (Problem() is { } problem)
        {
            throw new ArgumentException(problem.Message, problem.Parameter);
        }

        return Jcs.Canonicalize(ToJson());
    }

    /// <summary>A manifest read from its bytes. It does not check that they are canonical: <see cref="Read"/> does.</summary>
    /// <exception cref="ManifestFormatException">The bytes are not a manifest of version 1; <see cref="ManifestFormatException.Error"/> says in which
    /// phase it was refused (<see cref="ManifestError.Malformed"/>, <see cref="ManifestError.NotSorted"/> or <see cref="ManifestError.Inconsistent"/>).</exception>
    public static ManifestV1 Parse(ReadOnlyMemory<byte> canonicalBytes)
    {
        ManifestV1 manifest;
        try
        {
            using var document = AnchorV1.ParseJson(canonicalBytes, "manifest");
            manifest = FromJson(document.RootElement);
        }
        catch (AnchorFormatException exception)
        {
            throw new ManifestFormatException(ManifestError.Malformed, exception.Message, exception);
        }
        catch (InvalidOperationException exception)
        {
            // A string with a lone surrogate (only in bytes that are not canonical): the reader cannot give it as text.
            throw new ManifestFormatException(ManifestError.Malformed, "A string of the manifest is not text.", exception);
        }

        if (manifest.Problem() is { } problem)
        {
            throw new ManifestFormatException(problem.Error, problem.Message);
        }

        return manifest;
    }

    /// <summary>
    /// The manifest of the bytes of <c>manifest.json</c>, or why they are not one: not their own canonical form (<see cref="ManifestError.NotCanonical"/>),
    /// then the phases of <see cref="Parse"/>. Never an exception.
    /// </summary>
    public static ManifestReading Read(ReadOnlyMemory<byte> bytes)
    {
        if (!Jcs.IsCanonical(bytes))
        {
            return new ManifestReading(null, ManifestError.NotCanonical);
        }

        try
        {
            return new ManifestReading(Parse(bytes), null);
        }
        catch (ManifestFormatException exception)
        {
            return new ManifestReading(null, exception.Error);
        }
    }

    /// <summary>
    /// Compares the files of a package with its manifest (RF-AUT-003 CA1, TST-045): the first path, in ordinal order over the paths of the manifest and
    /// of the package together, that is missing from the package (<see cref="FileBreak.MissingFile"/>), is in the package but not in the manifest or more
    /// than once (<see cref="FileBreak.ExtraFile"/>), or whose bytes have another length (<see cref="FileBreak.SizeMismatch"/>) or another SHA-256
    /// (<see cref="FileBreak.Sha256Mismatch"/>). The verdict names the file.
    /// </summary>
    /// <remarks>
    /// <c>manifest.json</c> and <c>manifest.jws</c> are not compared (the manifest does not list them), but twice in the package they are extra, like any
    /// other path: a ZIP with two entries of the same name could show a person one and the verifier the other. A directory entry of a ZIP is not a
    /// file: whoever lists the paths leaves it out. The row counts are not checked here.
    /// </remarks>
    /// <param name="manifest">The manifest, as <see cref="Parse"/> gives it.</param>
    /// <param name="packagePaths">The path of each file of the package, once per entry (a repeated entry is repeated here).</param>
    /// <param name="open">Opens the bytes of a path of the package, or gives null when it cannot be found. Each stream is read to its end, or to one byte
    /// past the size the manifest lists (a longer file is <see cref="FileBreak.SizeMismatch"/> whatever follows), and disposed. An exception it throws
    /// (an I/O error) is not a verdict and propagates: <see cref="PackageVerifierV1"/> turns it into a finding.</param>
    /// <exception cref="ArgumentException">The manifest lists a path twice (a manifest built by hand; <see cref="Parse"/> refuses it).</exception>
    public static FileVerification VerifyFiles(ManifestV1 manifest, IReadOnlyCollection<string> packagePaths, Func<string, Stream?> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        var count = 0;
        foreach (var (path, file, copies) in FileUnion(manifest, packagePaths))
        {
            if (Presence(path, file, copies) is { } absent)
            {
                return new FileVerification(count, path, absent);
            }

            if (file is null)
            {
                // manifest.json or manifest.jws, once: not compared.
                continue;
            }

            using var stream = open(path);
            if (stream is null)
            {
                return new FileVerification(count, path, FileBreak.MissingFile);
            }

            if (CompareBytes(file, stream, copy: null) is { } mismatch)
            {
                return new FileVerification(count, path, mismatch);
            }

            count++;
        }

        return new FileVerification(count, null, null);
    }

    /// <summary>
    /// The walk of <see cref="VerifyFiles"/>, shared with <see cref="PackageVerifierV1"/>: the paths of the manifest and of the package together, in
    /// ordinal order of UTF-16 code units, each one with its entry in the manifest (or null) and how many entries of the package have it.
    /// </summary>
    /// <exception cref="ArgumentException">The manifest lists a path twice.</exception>
    internal static List<(string Path, ManifestFileV1? File, int Copies)> FileUnion(ManifestV1 manifest, IEnumerable<string> packagePaths)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(manifest.Files);
        ArgumentNullException.ThrowIfNull(packagePaths);
        var listed = new Dictionary<string, ManifestFileV1>(StringComparer.Ordinal);
        foreach (var file in manifest.Files)
        {
            ArgumentNullException.ThrowIfNull(file);
            listed.Add(file.Path, file);
        }

        var copies = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var path in packagePaths)
        {
            ArgumentNullException.ThrowIfNull(path);
            copies[path] = copies.GetValueOrDefault(path) + 1;
        }

        var paths = listed.Keys.Union(copies.Keys, StringComparer.Ordinal).ToList();
        paths.Sort(string.CompareOrdinal);
        return [.. paths.Select(path => (path, listed.GetValueOrDefault(path), copies.GetValueOrDefault(path)))];
    }

    /// <summary>
    /// What the presence of a path says before its bytes are read: <see cref="FileBreak.ExtraFile"/> when the package has it but the manifest does not
    /// list it (<c>manifest.json</c> and <c>manifest.jws</c> are not listed, and only twice are they extra) or when the package has it more than once;
    /// <see cref="FileBreak.MissingFile"/> when the manifest lists it and the package does not have it; null when its bytes are compared (listed and
    /// present once, <paramref name="file"/> not null) or when it is <c>manifest.json</c> or <c>manifest.jws</c> once (<paramref name="file"/> null).
    /// </summary>
    internal static FileBreak? Presence(string path, ManifestFileV1? file, int copies) =>
        file is null ? (copies > 1 || path is not (PackageV1.ManifestPath or PackageV1.SignaturePath) ? FileBreak.ExtraFile : null)
        : copies == 0 ? FileBreak.MissingFile
        : copies > 1 ? FileBreak.ExtraFile
        : null;

    /// <summary>
    /// Compares the bytes of a file with its entry in the manifest: <see cref="FileBreak.SizeMismatch"/>, <see cref="FileBreak.Sha256Mismatch"/> or null.
    /// The stream is read with incremental SHA-256 up to one byte past the size the manifest lists, never further: a longer file is another size whatever
    /// follows. <paramref name="copy"/>, when given, receives the bytes read.
    /// </summary>
    internal static FileBreak? CompareBytes(ManifestFileV1 file, Stream stream, Stream? copy)
    {
        var (length, sha256) = Measure(stream, file.Bytes + 1, copy);
        return length != file.Bytes ? FileBreak.SizeMismatch
            : !sha256.AsSpan().SequenceEqual(file.Sha256.Span) ? FileBreak.Sha256Mismatch
            : null;
    }

    internal static bool IsText(string? text, int maxLength)
    {
        if (text is null || text.Length < 1 || text.Length > maxLength)
        {
            return false;
        }

        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                index++;
            }
            else if (char.IsSurrogate(text[index]))
            {
                return false;
            }
        }

        return true;
    }

    // Reads to the end of the stream or to limit bytes, whichever comes first.
    private static (long Length, byte[] Sha256) Measure(Stream stream, long limit, Stream? copy)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81_920];
        long length = 0;
        int read;
        while ((read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, limit - length))) > 0)
        {
            hash.AppendData(buffer.AsSpan(0, read));
            copy?.Write(buffer, 0, read);
            length += read;
        }

        return (length, hash.GetHashAndReset());
    }

    private ManifestProblem? Problem() =>
        Malformed() is { } malformed ? new ManifestProblem(ManifestError.Malformed, malformed.Message, malformed.Parameter)
        : NotSorted() is { } unsorted ? new ManifestProblem(ManifestError.NotSorted, unsorted.Message, unsorted.Parameter)
        : Inconsistent() is { } inconsistent ? new ManifestProblem(ManifestError.Inconsistent, inconsistent.Message, inconsistent.Parameter)
        : null;

    // Phase 1: each value in its form, on its own.
    private (string Message, string Parameter)? Malformed()
    {
        if (VerificationCode is null || !VerificationCodeText().IsMatch(VerificationCode))
        {
            return ("The verificationCode of a manifest is 12 characters of Crockford's base32 in three groups of 4 joined by hyphens.", nameof(VerificationCode));
        }

        if (Employer is null || !IsText(Employer.LegalName, MaxLegalNameLength))
        {
            return ($"The legalName of the employer is a text of 1 to {MaxLegalNameLength} UTF-16 code units.", nameof(Employer));
        }

        if (Employer.Rfc is null || !RfcText().IsMatch(Employer.Rfc))
        {
            return ("The rfc of the employer is an RFC: 3 or 4 letters (A-Z, Ñ, &), 6 digits and 3 letters or digits.", nameof(Employer));
        }

        if (Employer.Registrations is null || Employer.Registrations.Any(static registration => registration is null || !RegistrationText().IsMatch(registration)))
        {
            return ("Each registration of the employer is an IMSS number: a letter or digit and 10 digits.", nameof(Employer));
        }

        if (Scope is null || Scope.WorkSites is null || Scope.Employees is { Count: 0 })
        {
            return ("The scope has its work sites, and its employees are null (everyone in the scope) or at least one.", nameof(Scope));
        }

        if (Reason is null || Reason.Code is null || !ReasonCodeText().IsMatch(Reason.Code) || !IsText(Reason.Reference, MaxReferenceLength))
        {
            return ($"The reason has a code of 1 to 32 ASCII letters and a reference of 1 to {MaxReferenceLength} UTF-16 code units.", nameof(Reason));
        }

        if (Sensitive is null)
        {
            return ("A manifest says whether it includes coordinates and selfies.", nameof(Sensitive));
        }

        if (Template is null || Template.Code is null || !TemplateCodeText().IsMatch(Template.Code) || Template.Version < 1 || !PackageV1.IsPath(Template.Path))
        {
            return ("The template has a code of 1 to 64 ASCII letters, digits and hyphens, a version of 1 or more and a path of the package.", nameof(Template));
        }

        if (RuleSetVersions is null || RuleSetVersions.Any(static version => version is null || !RuleSetVersionText().IsMatch(version)))
        {
            return ("Each ruleSetVersion is printable ASCII without spaces, of 1 to 32 characters.", nameof(RuleSetVersions));
        }

        if (GeneratedAt is null || !LedgerEntryV1.IsInstant(GeneratedAt))
        {
            return ("The generatedAt of a manifest is RFC 3339 in UTC with milliseconds.", nameof(GeneratedAt));
        }

        if (Generator is null || !AnchorDocumentV1.GeneratorText().IsMatch(Generator))
        {
            return ("A generator is printable ASCII without spaces, of 1 to 48 characters.", nameof(Generator));
        }

        if (Cutoff is null || Cutoff.TakenAt is null || !LedgerEntryV1.IsInstant(Cutoff.TakenAt) || Cutoff.Chains is null
            || Cutoff.Chains.Any(static chain => chain is null || chain.Seq is < 0 or > Jcs.MaxSafeInteger || chain.EntryHash.Length != LedgerV1.HashLength))
        {
            return ("The cutoff was taken at an instant in UTC with milliseconds, and each chain has a seq of 0 or more and an entryHash of 32 bytes.", nameof(Cutoff));
        }

        if (Ledger is null || Ledger.Any(static chain => chain is null || chain.Segments is not { Count: > 0 } || chain.Segments.Any(static segment =>
                segment is null || segment.FromSeq is < 1 or > Jcs.MaxSafeInteger || segment.ToSeq is < 1 or > Jcs.MaxSafeInteger)))
        {
            return ("Each chain of the ledger has at least one segment, and each segment goes from a seq of 1 or more to a seq of 1 or more.", nameof(Ledger));
        }

        if (Files is null || Files.Any(static file => file is null || !PackageV1.IsPath(file.Path)
                || PackageV1.FoldCase(file.Path) is PackageV1.ManifestPath or PackageV1.SignaturePath
                || file.Sha256.Length != LedgerV1.HashLength || file.Bytes is < 0 or > Jcs.MaxSafeInteger || file.Rows is < 0 or > Jcs.MaxSafeInteger))
        {
            return ("Each file has a path of the package that is not manifest.json or manifest.jws in any case, a SHA-256 of 32 bytes, a size of 0 or more bytes and rows that are null or 0 or more.", nameof(Files));
        }

        return null;
    }

    // Phase 2: each list in its order, without repeating an item.
    private (string Message, string Parameter)? NotSorted()
    {
        if (!Ascending(Employer.Registrations, string.CompareOrdinal))
        {
            return ("The registrations of the employer are sorted by ordinal text, without repeating any.", nameof(Employer));
        }

        if (!Ascending(RuleSetVersions, string.CompareOrdinal))
        {
            return ("The ruleSetVersions are sorted by ordinal text, without repeating any.", nameof(RuleSetVersions));
        }

        if (!Ascending(Scope.WorkSites, AnchorV1.CompareIds) || (Scope.Employees is { } employees && !Ascending(employees, AnchorV1.CompareIds)))
        {
            return ("The work sites and the employees of the scope are sorted by id, without repeating any.", nameof(Scope));
        }

        if (!Ascending(Cutoff.Chains, static (left, right) => AnchorV1.CompareIds(left.Employee, right.Employee)))
        {
            return ("The chains of the cutoff are sorted by employee, without repeating any.", nameof(Cutoff));
        }

        if (!Ascending(Ledger, static (left, right) => AnchorV1.CompareIds(left.Employee, right.Employee)))
        {
            return ("The chains of the ledger are sorted by employee, without repeating any.", nameof(Ledger));
        }

        foreach (var chain in Ledger)
        {
            for (var index = 1; index < chain.Segments.Count; index++)
            {
                var previous = chain.Segments[index - 1];
                var segment = chain.Segments[index];
                if (segment.FromSeq <= previous.FromSeq || segment.FromSeq <= previous.ToSeq)
                {
                    return ("The segments of a chain are sorted by fromSeq, each one after the end of the one before.", nameof(Ledger));
                }
            }
        }

        if (!Ascending(Files, static (left, right) => string.CompareOrdinal(left.Path, right.Path))
            || Files.Select(static file => PackageV1.FoldCase(file.Path)).Distinct(StringComparer.Ordinal).Count() != Files.Count)
        {
            return ("The files are sorted by ordinal path, without repeating any, not even in another case (LEEME.txt and leeme.txt).", nameof(Files));
        }

        return null;
    }

    // Phase 3: the values that must agree with each other.
    private (string Message, string Parameter)? Inconsistent()
    {
        if (Scope.From > Scope.To)
        {
            return ("The scope ends on or after the day it starts.", nameof(Scope));
        }

        if (Anchors is { } anchors && anchors.From > anchors.To)
        {
            return ("The range of anchors ends on or after the day it starts.", nameof(Anchors));
        }

        var cut = Cutoff.Chains.ToDictionary(static chain => chain.Employee, static chain => chain.Seq);
        foreach (var chain in Ledger)
        {
            if (!cut.TryGetValue(chain.Employee, out var head))
            {
                return ("Each chain of the ledger has its cutoff.", nameof(Ledger));
            }

            foreach (var segment in chain.Segments)
            {
                if (segment.ToSeq < segment.FromSeq)
                {
                    return ("A segment ends at or after the seq it starts with.", nameof(Ledger));
                }

                if ((segment.FromSeq == 1) != (segment.BaseDate is null))
                {
                    return ("A segment has a baseDate, the day of the proof of the entry before it, unless it starts at the genesis (fromSeq 1).", nameof(Ledger));
                }

                if (segment.ToSeq > head)
                {
                    return ("No segment goes past the seq of the cutoff of its chain.", nameof(Ledger));
                }
            }
        }

        foreach (var file in Files)
        {
            if (HasRows(file.Path) == file.Rows is null)
            {
                return ("A .csv or .jsonl file has its rows, and any other file has none (null).", nameof(Files));
            }
        }

        return null;
    }

    private static bool HasRows(string path) =>
        path.EndsWith(".csv", StringComparison.Ordinal) || path.EndsWith(".jsonl", StringComparison.Ordinal);

    private static bool Ascending<T>(IReadOnlyList<T> items, Comparison<T> compare)
    {
        for (var index = 1; index < items.Count; index++)
        {
            if (compare(items[index - 1], items[index]) >= 0)
            {
                return false;
            }
        }

        return true;
    }

    private JsonObject ToJson() => new()
    {
        ["v"] = Version,
        ["kind"] = AuthorityExport,
        ["folio"] = LedgerV1.FormatId(Folio),
        ["verificationCode"] = VerificationCode,
        ["tenant"] = LedgerV1.FormatId(Tenant),
        ["employer"] = Employer.ToJson(),
        ["scope"] = Scope.ToJson(),
        ["reason"] = new JsonObject { ["code"] = Reason.Code, ["reference"] = Reason.Reference },
        ["sensitive"] = new JsonObject { ["coordinates"] = Sensitive.Coordinates, ["selfies"] = Sensitive.Selfies },
        ["template"] = new JsonObject { ["code"] = Template.Code, ["version"] = Template.Version, ["path"] = Template.Path },
        ["ruleSetVersions"] = new JsonArray([.. RuleSetVersions.Select(static version => (JsonNode)version)]),
        ["generatedAt"] = GeneratedAt,
        ["generatedBy"] = LedgerV1.FormatId(GeneratedBy),
        ["generator"] = Generator,
        ["cutoff"] = Cutoff.ToJson(),
        ["ledger"] = new JsonArray([.. Ledger.Select(static chain => (JsonNode)chain.ToJson())]),
        ["anchors"] = Anchors is { } anchors
            ? new JsonObject { ["from"] = AnchorDocumentV1.FormatDate(anchors.From), ["to"] = AnchorDocumentV1.FormatDate(anchors.To) }
            : null,
        ["files"] = new JsonArray([.. Files.Select(static file => (JsonNode)file.ToJson())]),
    };

    private static ManifestV1 FromJson(JsonElement root)
    {
        AnchorV1.RequireKeys(
            root,
            Keys,
            "A manifest has exactly the keys v, kind, folio, verificationCode, tenant, employer, scope, reason, sensitive, template, ruleSetVersions, "
            + "generatedAt, generatedBy, generator, cutoff, ledger, anchors and files.");
        if (AnchorV1.Integer(root, "v", "The v of a manifest is an integer.") != Version)
        {
            throw new AnchorFormatException("The manifest is not of version 1.");
        }

        if (AnchorV1.Text(root, "kind", "The kind of a manifest is a string.") != AuthorityExport)
        {
            throw new AnchorFormatException("The kind of a manifest is AuthorityExport.");
        }

        const string ruleSets = "The ruleSetVersions of a manifest are an array of strings.";
        const string ledger = "The ledger of a manifest is an array of chains.";
        const string files = "The files of a manifest are an array of files.";
        var anchors = root.GetProperty("anchors");
        return new ManifestV1(
            AnchorV1.Id(root, "folio", "The folio of a manifest is a UUID in lowercase."),
            AnchorV1.Text(root, "verificationCode", "The verificationCode of a manifest is a string."),
            AnchorV1.Id(root, "tenant", "The tenant of a manifest is a UUID in lowercase."),
            ManifestEmployerV1.Read(root.GetProperty("employer")),
            ManifestScopeV1.Read(root.GetProperty("scope")),
            ManifestReasonV1.Read(root.GetProperty("reason")),
            ManifestSensitiveV1.Read(root.GetProperty("sensitive")),
            ManifestTemplateV1.Read(root.GetProperty("template")),
            AnchorV1.Items(root.GetProperty("ruleSetVersions"), ruleSets, static item => AnchorV1.TextValue(item, ruleSets)),
            AnchorV1.Text(root, "generatedAt", "The generatedAt of a manifest is a string."),
            AnchorV1.Id(root, "generatedBy", "The generatedBy of a manifest is a UUID in lowercase."),
            AnchorV1.Text(root, "generator", "The generator of a manifest is a string."),
            ManifestCutoffV1.Read(root.GetProperty("cutoff")),
            AnchorV1.Items(root.GetProperty("ledger"), ledger, ManifestLedgerV1.Read),
            anchors.ValueKind == JsonValueKind.Null ? null : ManifestAnchorsV1.Read(anchors),
            AnchorV1.Items(root.GetProperty("files"), files, ManifestFileV1.Read));
    }

    [GeneratedRegex(@"^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex VerificationCodeText();

    // The RFC of 06 CK_Employer_Rfc: a legal person has 3 letters, a natural person 4; Ñ is Ñ.
    [GeneratedRegex(@"^[A-ZÑ&]{3,4}[0-9]{6}[A-Z0-9]{3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RfcText();

    // The number of a registration with the IMSS (CK_EmployerRegistration_Number of the Organization module).
    [GeneratedRegex(@"^[A-Z0-9][0-9]{10}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RegistrationText();

    // The name of a reason (Inspection, Lawsuit, InternalAudit, EmployeeRequest, Other today; 06 ExportJob ReasonCode vc(32)).
    [GeneratedRegex(@"^[A-Za-z]{1,32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ReasonCodeText();

    // The code of a template, as the catalogue of the platform admits it (BLK-F1-029 part 29a).
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TemplateCodeText();

    [GeneratedRegex(@"^[!-~]{1,32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RuleSetVersionText();

    private sealed record ManifestProblem(ManifestError Error, string Message, string Parameter);
}

/// <summary>The employer of a manifest: <c>{"id","legalName","rfc","registrations"}</c>.</summary>
/// <param name="Id">The employer (06 ENT-Employer).</param>
/// <param name="LegalName">Its legal name: 1 to 254 UTF-16 code units (06 nvc(254)).</param>
/// <param name="Rfc">Its RFC: <c>^[A-ZÑ&amp;]{3,4}[0-9]{6}[A-Z0-9]{3}$</c> (06 <c>CK_Employer_Rfc</c>).</param>
/// <param name="Registrations">Its IMSS registrations in the scope, <c>^[A-Z0-9][0-9]{10}$</c> each, sorted by ordinal text without repeating any;
/// empty when it has none.</param>
public sealed record ManifestEmployerV1(Guid Id, string LegalName, string Rfc, IReadOnlyList<string> Registrations)
{
    private static readonly string[] Keys = ["id", "legalName", "registrations", "rfc"];

    internal JsonObject ToJson() => new()
    {
        ["id"] = LedgerV1.FormatId(Id),
        ["legalName"] = LegalName,
        ["rfc"] = Rfc,
        ["registrations"] = new JsonArray([.. Registrations.Select(static registration => (JsonNode)registration)]),
    };

    internal static ManifestEmployerV1 Read(JsonElement element)
    {
        const string registrations = "The registrations of the employer are an array of strings.";
        AnchorV1.RequireKeys(element, Keys, "The employer of a manifest has exactly the keys id, legalName, rfc and registrations.");
        return new ManifestEmployerV1(
            AnchorV1.Id(element, "id", "The id of the employer is a UUID in lowercase."),
            AnchorV1.Text(element, "legalName", "The legalName of the employer is a string."),
            AnchorV1.Text(element, "rfc", "The rfc of the employer is a string."),
            AnchorV1.Items(element.GetProperty("registrations"), registrations, static item => AnchorV1.TextValue(item, registrations)));
    }
}

/// <summary>The scope of a manifest: <c>{"from","to","workSites","employees"}</c>.</summary>
/// <param name="From">The first day of the period.</param>
/// <param name="To">The last day of the period (on or after <paramref name="From"/>).</param>
/// <param name="WorkSites">The work sites the request named, sorted by id without repeating any; empty when it named none (the whole employer).</param>
/// <param name="Employees">The employees the request named, sorted by id without repeating any (at least one); null when it named none (everyone in the scope).</param>
public sealed record ManifestScopeV1(DateOnly From, DateOnly To, IReadOnlyList<Guid> WorkSites, IReadOnlyList<Guid>? Employees)
{
    private static readonly string[] Keys = ["employees", "from", "to", "workSites"];

    internal JsonObject ToJson() => new()
    {
        ["from"] = AnchorDocumentV1.FormatDate(From),
        ["to"] = AnchorDocumentV1.FormatDate(To),
        ["workSites"] = Ids(WorkSites),
        ["employees"] = Employees is null ? null : Ids(Employees),
    };

    internal static ManifestScopeV1 Read(JsonElement element)
    {
        const string workSites = "The workSites of the scope are an array of UUIDs in lowercase.";
        const string employees = "The employees of the scope are null or an array of UUIDs in lowercase.";
        AnchorV1.RequireKeys(element, Keys, "The scope of a manifest has exactly the keys from, to, workSites and employees.");
        var named = element.GetProperty("employees");
        return new ManifestScopeV1(
            AnchorV1.DayValue(element.GetProperty("from"), "The from of the scope is a day that exists, as yyyy-MM-dd."),
            AnchorV1.DayValue(element.GetProperty("to"), "The to of the scope is a day that exists, as yyyy-MM-dd."),
            AnchorV1.Items(element.GetProperty("workSites"), workSites, static item => AnchorV1.IdValue(item, workSites)),
            named.ValueKind == JsonValueKind.Null ? null : AnchorV1.Items(named, employees, static item => AnchorV1.IdValue(item, employees)));
    }

    private static JsonArray Ids(IReadOnlyList<Guid> ids) => new([.. ids.Select(static id => (JsonNode)LedgerV1.FormatId(id))]);
}

/// <summary>The reason of a manifest (RF-AUT-005): <c>{"code","reference"}</c>.</summary>
/// <param name="Code">The reason (<c>Inspection</c>, <c>Lawsuit</c>, <c>InternalAudit</c>, <c>EmployeeRequest</c>, <c>Other</c>): 1 to 32 ASCII letters.</param>
/// <param name="Reference">The number of the order of inspection or of the file of the lawsuit: 1 to 500 UTF-16 code units.</param>
public sealed record ManifestReasonV1(string Code, string Reference)
{
    private static readonly string[] Keys = ["code", "reference"];

    internal static ManifestReasonV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "The reason of a manifest has exactly the keys code and reference.");
        return new ManifestReasonV1(
            AnchorV1.Text(element, "code", "The code of the reason is a string."),
            AnchorV1.Text(element, "reference", "The reference of the reason is a string."));
    }
}

/// <summary>What sensitive data the package includes (RF-AUT-002 CA2): <c>{"coordinates","selfies"}</c>.</summary>
/// <param name="Coordinates">Whether it includes exact coordinates.</param>
/// <param name="Selfies">Whether it includes selfies.</param>
public sealed record ManifestSensitiveV1(bool Coordinates, bool Selfies)
{
    private static readonly string[] Keys = ["coordinates", "selfies"];

    internal static ManifestSensitiveV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "The sensitive of a manifest has exactly the keys coordinates and selfies.");
        return new ManifestSensitiveV1(
            AnchorV1.BooleanValue(element.GetProperty("coordinates"), "The coordinates of sensitive is true or false."),
            AnchorV1.BooleanValue(element.GetProperty("selfies"), "The selfies of sensitive is true or false."));
    }
}

/// <summary>The template the package follows (RF-AUT-006): <c>{"code","version","path"}</c>.</summary>
/// <param name="Code">Its code (<c>JORNADA-PROPIA</c>, <c>STPS-2027</c>): <c>^[A-Za-z0-9][A-Za-z0-9-]{0,63}$</c>, as the catalogue of the platform admits it.</param>
/// <param name="Version">Its version: 1 to 2³¹−1.</param>
/// <param name="Path">The path of its definition in the package (<see cref="PackageV1.IsPath"/>).</param>
public sealed record ManifestTemplateV1(string Code, int Version, string Path)
{
    private static readonly string[] Keys = ["code", "path", "version"];

    internal static ManifestTemplateV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "The template of a manifest has exactly the keys code, version and path.");
        var version = AnchorV1.Integer(element, "version", "The version of the template is an integer.");
        if (version is < 1 or > int.MaxValue)
        {
            throw new AnchorFormatException("The version of the template is between 1 and 2^31-1.");
        }

        return new ManifestTemplateV1(
            AnchorV1.Text(element, "code", "The code of the template is a string."),
            (int)version,
            AnchorV1.Text(element, "path", "The path of the template is a string."));
    }
}

/// <summary>The cutoff of a package (REP-028, 07 API-Exports): <c>{"basis":"ChainHeadSeq","takenAt","chains"}</c>.</summary>
/// <param name="TakenAt">When the cutoff was fixed, as the canonical form writes an instant.</param>
/// <param name="Chains">The head of the chain of each employee of the package at that instant, sorted by employee without repeating any.</param>
public sealed record ManifestCutoffV1(string TakenAt, IReadOnlyList<ManifestChainV1> Chains)
{
    private static readonly string[] Keys = ["basis", "chains", "takenAt"];

    internal JsonObject ToJson() => new()
    {
        ["basis"] = ManifestV1.ChainHeadSeq,
        ["takenAt"] = TakenAt,
        ["chains"] = new JsonArray([.. Chains.Select(static chain => (JsonNode)new JsonObject
        {
            ["employee"] = LedgerV1.FormatId(chain.Employee),
            ["seq"] = chain.Seq,
            ["entryHash"] = AnchorV1.Hex(chain.EntryHash.Span),
        })]),
    };

    internal static ManifestCutoffV1 Read(JsonElement element)
    {
        const string chains = "The chains of the cutoff are an array of chains.";
        AnchorV1.RequireKeys(element, Keys, "The cutoff of a manifest has exactly the keys basis, takenAt and chains.");
        if (AnchorV1.Text(element, "basis", "The basis of the cutoff is a string.") != ManifestV1.ChainHeadSeq)
        {
            throw new AnchorFormatException("The basis of the cutoff is ChainHeadSeq.");
        }

        return new ManifestCutoffV1(
            AnchorV1.Text(element, "takenAt", "The takenAt of the cutoff is a string."),
            AnchorV1.Items(element.GetProperty("chains"), chains, ManifestChainV1.Read));
    }
}

/// <summary>The cut of the chain of an employee: <c>{"employee","seq","entryHash"}</c>.</summary>
/// <param name="Employee">The employee who owns the chain.</param>
/// <param name="Seq">The <c>seq</c> of its head at the cutoff (0 for a chain without entries yet).</param>
/// <param name="EntryHash">The <c>entryHash</c> of that entry (the genesis of the chain for <c>seq</c> 0): 32 bytes.</param>
public sealed record ManifestChainV1(Guid Employee, long Seq, ReadOnlyMemory<byte> EntryHash)
{
    private static readonly string[] Keys = ["employee", "entryHash", "seq"];

    internal static ManifestChainV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "A chain of the cutoff has exactly the keys employee, seq and entryHash.");
        return new ManifestChainV1(
            AnchorV1.Id(element, "employee", "The employee of a chain of the cutoff is a UUID in lowercase."),
            AnchorV1.Integer(element, "seq", "The seq of a chain of the cutoff is an integer."),
            AnchorV1.HashText(element, "entryHash", "The entryHash of a chain of the cutoff is 64 lowercase hex digits."));
    }
}

/// <summary>The segments of the chain of an employee in <c>ledger/{employeeId}.jsonl</c>: <c>{"employee","segments"}</c>.</summary>
/// <param name="Employee">The employee who owns the chain; the cutoff has its chain.</param>
/// <param name="Segments">At least one segment, sorted by <c>fromSeq</c>, each one after the end of the one before.</param>
public sealed record ManifestLedgerV1(Guid Employee, IReadOnlyList<ManifestSegmentV1> Segments)
{
    private static readonly string[] Keys = ["employee", "segments"];

    internal JsonObject ToJson() => new()
    {
        ["employee"] = LedgerV1.FormatId(Employee),
        ["segments"] = new JsonArray([.. Segments.Select(static segment => (JsonNode)new JsonObject
        {
            ["fromSeq"] = segment.FromSeq,
            ["toSeq"] = segment.ToSeq,
            ["baseDate"] = segment.BaseDate is { } day ? AnchorDocumentV1.FormatDate(day) : null,
        })]),
    };

    internal static ManifestLedgerV1 Read(JsonElement element)
    {
        const string segments = "The segments of a chain of the ledger are an array of segments.";
        AnchorV1.RequireKeys(element, Keys, "A chain of the ledger has exactly the keys employee and segments.");
        return new ManifestLedgerV1(
            AnchorV1.Id(element, "employee", "The employee of a chain of the ledger is a UUID in lowercase."),
            AnchorV1.Items(element.GetProperty("segments"), segments, ManifestSegmentV1.Read));
    }
}

/// <summary>
/// A segment of a chain in the package: <c>{"fromSeq","toSeq","baseDate"}</c>. It covers whole UTC days of the chain: its entries are lines of
/// <c>ledger/{employeeId}.jsonl</c>, in order, after those of the segments before it.
/// </summary>
/// <param name="FromSeq">The <c>seq</c> of its first entry, the first one of a UTC day (1 or more).</param>
/// <param name="ToSeq">The <c>seq</c> of its last entry (on or after <paramref name="FromSeq"/>, never past the cutoff of the chain).</param>
/// <param name="BaseDate">The previous day with entries of the employee, whose proof travels in the package and whose leaf is entry
/// <c>fromSeq − 1</c>: the segment chains to it. Null only when <paramref name="FromSeq"/> is 1, which chains to the genesis.</param>
public sealed record ManifestSegmentV1(long FromSeq, long ToSeq, DateOnly? BaseDate)
{
    private static readonly string[] Keys = ["baseDate", "fromSeq", "toSeq"];

    internal static ManifestSegmentV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "A segment has exactly the keys fromSeq, toSeq and baseDate.");
        var baseDate = element.GetProperty("baseDate");
        return new ManifestSegmentV1(
            AnchorV1.Integer(element, "fromSeq", "The fromSeq of a segment is an integer."),
            AnchorV1.Integer(element, "toSeq", "The toSeq of a segment is an integer."),
            baseDate.ValueKind == JsonValueKind.Null ? null : AnchorV1.DayValue(baseDate, "The baseDate of a segment is null or a day that exists, as yyyy-MM-dd."));
    }
}

/// <summary>The contiguous range of days with <c>anclajes/{date}.json</c> in the package: <c>{"from","to"}</c>.</summary>
/// <param name="From">The first day anchored in the package.</param>
/// <param name="To">The last one (on or after <paramref name="From"/>).</param>
public sealed record ManifestAnchorsV1(DateOnly From, DateOnly To)
{
    private static readonly string[] Keys = ["from", "to"];

    internal static ManifestAnchorsV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "The anchors of a manifest are null or have exactly the keys from and to.");
        return new ManifestAnchorsV1(
            AnchorV1.DayValue(element.GetProperty("from"), "The from of the anchors is a day that exists, as yyyy-MM-dd."),
            AnchorV1.DayValue(element.GetProperty("to"), "The to of the anchors is a day that exists, as yyyy-MM-dd."));
    }
}

/// <summary>A file of the package: <c>{"path","sha256","bytes","rows"}</c>.</summary>
/// <param name="Path">Its path in the package (<see cref="PackageV1.IsPath"/>), never <c>manifest.json</c> or <c>manifest.jws</c> in any case.</param>
/// <param name="Sha256">The SHA-256 of its bytes (32 bytes).</param>
/// <param name="Bytes">Its length in bytes (0 to 2⁵³−1).</param>
/// <param name="Rows">The data rows of a <c>.csv</c> (without its header) or the lines of a <c>.jsonl</c> (0 to 2⁵³−1); null for any other file.</param>
public sealed record ManifestFileV1(string Path, ReadOnlyMemory<byte> Sha256, long Bytes, long? Rows)
{
    private static readonly string[] Keys = ["bytes", "path", "rows", "sha256"];

    /// <summary>The entry of a file from its bytes: their SHA-256 and their length.</summary>
    /// <param name="path">Its path in the package.</param>
    /// <param name="content">Its bytes.</param>
    /// <param name="rows">Its rows (a <c>.csv</c> or a <c>.jsonl</c>), or null.</param>
    public static ManifestFileV1 Create(string path, ReadOnlySpan<byte> content, long? rows) =>
        new(path, SHA256.HashData(content), content.Length, rows);

    internal JsonObject ToJson() => new()
    {
        ["path"] = Path,
        ["sha256"] = AnchorV1.Hex(Sha256.Span),
        ["bytes"] = Bytes,
        ["rows"] = Rows,
    };

    internal static ManifestFileV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "A file of a manifest has exactly the keys path, sha256, bytes and rows.");
        var rows = element.GetProperty("rows");
        return new ManifestFileV1(
            AnchorV1.Text(element, "path", "The path of a file is a string."),
            AnchorV1.HashText(element, "sha256", "The sha256 of a file is 64 lowercase hex digits."),
            AnchorV1.Integer(element, "bytes", "The bytes of a file is an integer."),
            rows.ValueKind == JsonValueKind.Null ? null : AnchorV1.IntegerValue(rows, "The rows of a file is null or an integer."));
    }
}

/// <summary>
/// Why bytes are not a manifest of <c>jornada-manifest/v1</c>: the first phase of the reader that refuses them. The names are those of the vectors
/// (<c>package-v1/manifest.json</c>) and of the reference verifier.
/// </summary>
public enum ManifestError
{
    /// <summary>The bytes are not their own canonical form, so the signature and the SHA-256 of the manifest would be over other bytes.</summary>
    NotCanonical,

    /// <summary>A value is out of its form: other keys, another version or kind, an id, a day, an instant, a hash, a code, a path or a length that
    /// is not the one of its field, a number out of its range, or a list that should not be empty.</summary>
    Malformed,

    /// <summary>A list is not in its order or repeats an item; the segments of a chain overlap.</summary>
    NotSorted,

    /// <summary>Two values disagree: a range that ends before it starts, a segment without its <c>baseDate</c> or past its cutoff, a chain of the
    /// ledger without its cutoff, or rows on a file that has none (or none on one that has).</summary>
    Inconsistent,
}

/// <summary>A manifest read from the bytes of <c>manifest.json</c>, or why they are not one.</summary>
/// <param name="Manifest">The manifest, or null when the bytes are not one.</param>
/// <param name="Error">Why they are not one, or null.</param>
public sealed record ManifestReading(ManifestV1? Manifest, ManifestError? Error)
{
    /// <summary>Whether the bytes are a manifest of version 1.</summary>
    public bool IsValid => Error is null;
}

/// <summary>What breaks the agreement between the files of a package and its manifest. The names are those of the vectors (<c>package-v1/files.json</c>).</summary>
public enum FileBreak
{
    /// <summary>The manifest lists the file and the package does not have it.</summary>
    MissingFile,

    /// <summary>The package has the file and the manifest does not list it, or the package has it more than once.</summary>
    ExtraFile,

    /// <summary>The file has another length than the one the manifest lists.</summary>
    SizeMismatch,

    /// <summary>The file has the length the manifest lists but another SHA-256: its bytes were changed.</summary>
    Sha256Mismatch,
}

/// <summary>What the comparison of the files of a package with its manifest found.</summary>
/// <param name="Count">How many files of the manifest matched before the first break, or all of them.</param>
/// <param name="Path">The path of the first file that breaks the agreement, or null when it holds.</param>
/// <param name="Break">Why it breaks there, or null.</param>
public sealed record FileVerification(int Count, string? Path, FileBreak? Break)
{
    /// <summary>Whether every file of the package is the one the manifest lists, and nothing else.</summary>
    public bool IsValid => Break is null;
}

/// <summary>Bytes that are not a manifest of <c>jornada-manifest/v1</c>.</summary>
public sealed class ManifestFormatException : FormatException
{
    /// <summary>Creates the exception.</summary>
    public ManifestFormatException()
        : this(ManifestError.Malformed, "The bytes are not a manifest of version 1.")
    {
    }

    /// <summary>Creates the exception.</summary>
    public ManifestFormatException(string message)
        : this(ManifestError.Malformed, message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public ManifestFormatException(string message, Exception innerException)
        : this(ManifestError.Malformed, message, innerException)
    {
    }

    /// <summary>Creates the exception.</summary>
    public ManifestFormatException(ManifestError error, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Error = error;
    }

    /// <summary>The phase of the reader that refused the bytes.</summary>
    public ManifestError Error { get; }
}
