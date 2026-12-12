using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jornada.Verifier;

/// <summary>
/// <c>jornada-verify-report/v1</c>: what <c>jornada-verify</c> found in an evidence package (05 §5.7, BLK-F1-031; ADR-IMP-012), as the canonical bytes
/// (JCS) of
/// <c>{"spec","tool","verdict","package":{"folio","verificationCode","manifestSha256","kid"},"firstBreak","chainBreak","steps":[{"step","name","status","reason","findings":[…],"omitted"}]}</c>.
/// </summary>
/// <remarks>
/// <para>
/// The report holds codes, never prose: the text in es-MX is the CLI's (31b). It holds no clock time and no local path, so the same package, keys and
/// options give the same bytes on any machine; two implementations (this one and the reference verifier in Python) give the same bytes but for
/// <see cref="Tool"/>, which names the implementation.
/// </para>
/// <para>
/// The six steps of 05 §5.7 are always there, in their order, each one <see cref="VerifyStatus.Passed"/>, <see cref="VerifyStatus.Failed"/> (it has
/// findings) or <see cref="VerifyStatus.NotEvaluated"/> (its input is missing, with a <see cref="VerifyReason"/>). The verdict is the worst one:
/// <see cref="VerifyVerdict.Mismatch"/> when a step failed, else <see cref="VerifyVerdict.Incomplete"/> when a step was not evaluated, for whatever
/// reason, else <see cref="VerifyVerdict.Intact"/>. A step this version does not implement yet (<see cref="VerifyReason.NotImplemented"/>) is not
/// evaluated like any other: a package whose chains, proofs and anchors were not checked is never <see cref="VerifyVerdict.Intact"/>.
/// </para>
/// </remarks>
/// <param name="Tool">The implementation that wrote the report: printable ASCII without spaces, 1 to <see cref="MaxToolLength"/> characters
/// (<see cref="IsTool"/>).</param>
/// <param name="Package">What the verifier read from the package to name it.</param>
/// <param name="Steps">The six steps, in their order (<see cref="VerifyStep"/>).</param>
public sealed partial record VerifyReportV1(string Tool, VerifyPackageV1 Package, IReadOnlyList<VerifyStepReportV1> Steps)
{
    /// <summary>The name of the specification, the value of <c>spec</c>.</summary>
    public const string Specification = "jornada-verify-report/v1";

    /// <summary>The exit code of <see cref="VerifyVerdict.Intact"/>: all six steps passed (ADR-IMP-012).</summary>
    public const int IntactExitCode = 0;

    /// <summary>The exit code of <see cref="VerifyVerdict.Mismatch"/>: at least one break, an entry that cannot be read included.</summary>
    public const int MismatchExitCode = 1;

    /// <summary>The exit code of <see cref="VerifyVerdict.Incomplete"/>: no break, but a step was not evaluated, also one not implemented yet. Code 2
    /// (usage) is the CLI's.</summary>
    public const int IncompleteExitCode = 3;

    /// <summary>The longest <see cref="Tool"/>.</summary>
    public const int MaxToolLength = 128;

    /// <summary>The number of steps of 05 §5.7.</summary>
    public const int StepCount = 6;

    /// <summary>Whether a text can be the <c>tool</c> of a report: printable ASCII without spaces, 1 to <see cref="MaxToolLength"/> characters.</summary>
    public static bool IsTool(string? tool) => tool is not null && ToolText().IsMatch(tool);

    /// <summary>The worst verdict of the steps: <see cref="VerifyVerdict.Mismatch"/> over <see cref="VerifyVerdict.Incomplete"/> over
    /// <see cref="VerifyVerdict.Intact"/>. Any step not evaluated, <see cref="VerifyReason.NotImplemented"/> included, makes it at least
    /// <see cref="VerifyVerdict.Incomplete"/>.</summary>
    public VerifyVerdict Verdict =>
        Steps.Any(static step => step.Status == VerifyStatus.Failed) ? VerifyVerdict.Mismatch
        : Steps.Any(static step => step.Status == VerifyStatus.NotEvaluated) ? VerifyVerdict.Incomplete
        : VerifyVerdict.Intact;

    /// <summary>The exit code of the verdict: 0, 1 or 3 (ADR-IMP-012). The library never gives 2, the CLI's code for a usage error.</summary>
    public int ExitCode => Verdict switch
    {
        VerifyVerdict.Intact => IntactExitCode,
        VerifyVerdict.Mismatch => MismatchExitCode,
        _ => IncompleteExitCode,
    };

    /// <summary>The first break (<c>firstBreak</c>, <c>primeraRuptura</c>): the first finding of the first step that failed, or null.</summary>
    public VerifyBreakV1? FirstBreak => FirstOf(Steps);

    /// <summary>
    /// The first break of the chains (<c>chainBreak</c>, <c>cadenaRota</c>): the first finding of step 3 or, if it passed, of step 4, or null. It is
    /// reported apart so that the worker and the <c>seq</c> of a broken chain (TST-041) are there even when step 1 fails first.
    /// </summary>
    public VerifyBreakV1? ChainBreak => FirstOf(Steps.Where(static step => step.Step is VerifyStep.Chains or VerifyStep.Proofs));

    /// <summary>The canonical bytes of the report.</summary>
    /// <exception cref="ArgumentException">The tool is out of its form, the SHA-256 of the manifest is not 32 bytes or the kid not of the profile, the
    /// steps are not the six in their order, a step lists more findings than it may or omits some while listing fewer, a finding has a lone surrogate,
    /// or a number is out of the range of the canonical form.</exception>
    public byte[] Canonicalize()
    {
        if (!IsTool(Tool))
        {
            throw new ArgumentException($"The tool of a report is printable ASCII without spaces, of 1 to {MaxToolLength} characters.", nameof(Tool));
        }

        ArgumentNullException.ThrowIfNull(Package);
        Package.Check();
        ArgumentNullException.ThrowIfNull(Steps);
        if (Steps.Count != StepCount || Steps.Select(static (step, index) => step is not null && (int)step.Step == index + 1).Any(static ordered => !ordered))
        {
            throw new ArgumentException("A report has the six steps of 05 §5.7, in their order.", nameof(Steps));
        }

        foreach (var step in Steps)
        {
            step.Check();
        }

        return Jcs.Canonicalize(new JsonObject
        {
            ["spec"] = Specification,
            ["tool"] = Tool,
            ["verdict"] = Verdict.ToString(),
            ["package"] = Package.ToJson(),
            ["firstBreak"] = FirstBreak?.ToJson(),
            ["chainBreak"] = ChainBreak?.ToJson(),
            ["steps"] = new JsonArray([.. Steps.Select(static step => (JsonNode)step.ToJson())]),
        });
    }

    private static VerifyBreakV1? FirstOf(IEnumerable<VerifyStepReportV1> steps) =>
        steps.FirstOrDefault(static step => step.Status == VerifyStatus.Failed && step.Findings.Count > 0) is { } failed
            ? new VerifyBreakV1(failed.Step, failed.Findings[0])
            : null;

    [GeneratedRegex(@"^[!-~]{1,128}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ToolText();
}

/// <summary>What the verifier read from the package to name it: <c>{"folio","verificationCode","manifestSha256","kid"}</c>, each one null when it could
/// not be read.</summary>
/// <param name="Folio">The <c>folio</c> of the manifest, when <c>manifest.json</c> is a manifest of version 1.</param>
/// <param name="VerificationCode">Its <c>verificationCode</c>, likewise.</param>
/// <param name="ManifestSha256">The SHA-256 of the bytes of <c>manifest.json</c> (32 bytes), when the package has exactly one and it could be read,
/// whatever they are: the hash <c>/verify</c> looks up.</param>
/// <param name="Kid">The <c>kid</c> of <c>manifest.jws</c>, once its header is of the profile of <c>jornada-signature/v1</c>.</param>
public sealed record VerifyPackageV1(Guid? Folio, string? VerificationCode, ReadOnlyMemory<byte>? ManifestSha256, string? Kid)
{
    internal void Check()
    {
        if (ManifestSha256 is { Length: not 32 })
        {
            throw new ArgumentException("The SHA-256 of manifest.json is 32 bytes, or null.", nameof(ManifestSha256));
        }

        if (VerificationCode is not null && !ManifestV1.IsText(VerificationCode, int.MaxValue))
        {
            throw new ArgumentException("The code of verification is text.", nameof(VerificationCode));
        }

        if (Kid is not null && !ManifestSignatureV1.IsKid(Kid))
        {
            throw new ArgumentException("The kid is one of jornada-signature/v1, or null.", nameof(Kid));
        }
    }

    internal JsonObject ToJson() => new()
    {
        ["folio"] = Folio is { } folio ? LedgerV1.FormatId(folio) : null,
        ["verificationCode"] = VerificationCode,
        ["manifestSha256"] = ManifestSha256 is { } sha256 ? AnchorV1.Hex(sha256.Span) : null,
        ["kid"] = Kid,
    };
}

/// <summary>
/// One step of a report: <c>{"step","name","status","reason","findings","omitted"}</c>. Its status follows from the rest: failed when it has findings,
/// not evaluated when it has a reason, passed otherwise.
/// </summary>
/// <param name="Step">Which step.</param>
/// <param name="Findings">The first <see cref="PackageVerifierV1.MaxFindings"/> findings, in the order of ADR-IMP-012.</param>
/// <param name="Omitted">How many findings follow those, not listed (0 to 2⁵³−1).</param>
/// <param name="Reason">Why the step was not evaluated, or null. Written only when the step has no findings.</param>
public sealed record VerifyStepReportV1(VerifyStep Step, IReadOnlyList<VerifyFindingV1> Findings, long Omitted, VerifyReason? Reason)
{
    /// <summary>Failed when the step has findings, not evaluated when it has a reason and none, passed otherwise.</summary>
    public VerifyStatus Status =>
        Findings.Count > 0 || Omitted > 0 ? VerifyStatus.Failed
        : Reason is not null ? VerifyStatus.NotEvaluated
        : VerifyStatus.Passed;

    /// <summary>The name of a step in the report: <c>files</c>, <c>signature</c>, <c>chains</c>, <c>proofs</c>, <c>anchors</c> or <c>data</c>.</summary>
    public static string NameOf(VerifyStep step) => step switch
    {
        VerifyStep.Files => "files",
        VerifyStep.Signature => "signature",
        VerifyStep.Chains => "chains",
        VerifyStep.Proofs => "proofs",
        VerifyStep.Anchors => "anchors",
        VerifyStep.Data => "data",
        _ => throw new ArgumentOutOfRangeException(nameof(step), step, "A report has six steps."),
    };

    /// <summary>The text of a status in the report: <c>passed</c>, <c>failed</c> or <c>notEvaluated</c>.</summary>
    public static string NameOf(VerifyStatus status) => status switch
    {
        VerifyStatus.Passed => "passed",
        VerifyStatus.Failed => "failed",
        VerifyStatus.NotEvaluated => "notEvaluated",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "A step is passed, failed or not evaluated."),
    };

    internal void Check()
    {
        ArgumentNullException.ThrowIfNull(Findings);
        if (Omitted is < 0 or > Jcs.MaxSafeInteger || (Omitted > 0 && Findings.Count < PackageVerifierV1.MaxFindings)
            || Findings.Count > PackageVerifierV1.MaxFindings)
        {
            throw new ArgumentException(
                $"A step lists at most {PackageVerifierV1.MaxFindings} findings, and omits some only when it lists that many.", nameof(Findings));
        }

        foreach (var finding in Findings)
        {
            ArgumentNullException.ThrowIfNull(finding);
            finding.Check();
        }
    }

    internal JsonObject ToJson() => new()
    {
        ["step"] = (int)Step,
        ["name"] = NameOf(Step),
        ["status"] = NameOf(Status),
        ["reason"] = Status == VerifyStatus.NotEvaluated ? Reason!.Value.ToString() : null,
        ["findings"] = new JsonArray([.. Findings.Select(static finding => (JsonNode)finding.ToJson())]),
        ["omitted"] = Omitted,
    };
}

/// <summary>
/// A finding of a step: <c>{"code","path"}</c>, and for <see cref="VerifyFindingCode.RowsMismatch"/> also <c>"expected"</c> (the <c>rows</c> of the
/// manifest) and <c>"actual"</c> (the lines of the file). Every finding of steps 1 and 2 names a path of the package.
/// </summary>
/// <param name="Code">What was found.</param>
/// <param name="Path">The path of the package it is about, as the package names it (a lone surrogate written as U+FFFD).</param>
/// <param name="Expected">For <see cref="VerifyFindingCode.RowsMismatch"/>, the rows the manifest lists; null otherwise.</param>
/// <param name="Actual">For <see cref="VerifyFindingCode.RowsMismatch"/>, the lines the file has; null otherwise.</param>
public sealed record VerifyFindingV1(VerifyFindingCode Code, string Path, long? Expected = null, long? Actual = null)
{
    internal void Check()
    {
        if (Path is null || (Path.Length > 0 && !ManifestV1.IsText(Path, int.MaxValue)))
        {
            throw new ArgumentException("The path of a finding is text, without a lone surrogate.", nameof(Path));
        }

        if ((Code == VerifyFindingCode.RowsMismatch) != (Expected is not null && Actual is not null)
            || Expected is < 0 or > Jcs.MaxSafeInteger || Actual is < 0 or > Jcs.MaxSafeInteger)
        {
            throw new ArgumentException("A finding of RowsMismatch has the rows expected and the rows found; no other finding has them.", nameof(Code));
        }
    }

    internal JsonObject ToJson()
    {
        var json = new JsonObject { ["code"] = Code.ToString(), ["path"] = Path };
        if (Code == VerifyFindingCode.RowsMismatch)
        {
            json["expected"] = Expected!.Value;
            json["actual"] = Actual!.Value;
        }

        return json;
    }
}

/// <summary>A break of a report: the step and its first finding, written as the finding with <c>"step"</c>.</summary>
/// <param name="Step">The step that failed.</param>
/// <param name="Finding">Its first finding.</param>
public sealed record VerifyBreakV1(VerifyStep Step, VerifyFindingV1 Finding)
{
    internal JsonObject ToJson()
    {
        var json = Finding.ToJson();
        json["step"] = (int)Step;
        return json;
    }
}

/// <summary>The six steps of 05 §5.7, numbered as there.</summary>
public enum VerifyStep
{
    /// <summary>(1) The SHA-256 of each file against <c>manifest.json</c>, the entries of the package, the rows and the references between files.</summary>
    Files = 1,

    /// <summary>(2) The JWS signature of the manifest (ES256) with the published keys.</summary>
    Signature = 2,

    /// <summary>(3) Each chain recomputed (<c>seq</c> without gaps, <c>entryHash</c>) up to its checkpoints and its cutoff (31a-2).</summary>
    Chains = 3,

    /// <summary>(4) The proofs of inclusion of each day in its <c>tenantRoot</c> (31a-2).</summary>
    Proofs = 4,

    /// <summary>(5) The chain of the anchors (31a-2).</summary>
    Anchors = 5,

    /// <summary>(6) The files of <c>datos/</c> against the entries: rows and references to <c>entryHash</c> (31c-2).</summary>
    Data = 6,
}

/// <summary>The status of a step.</summary>
public enum VerifyStatus
{
    /// <summary>Every check of the step held.</summary>
    Passed,

    /// <summary>The step has at least one finding.</summary>
    Failed,

    /// <summary>The step could not run: its <see cref="VerifyReason"/> says why.</summary>
    NotEvaluated,
}

/// <summary>Why a step was not evaluated.</summary>
public enum VerifyReason
{
    /// <summary>No key to verify the signature with: no JWK Set was given, or it has no entry (SUPUESTO 5 of the plan; the JWKS never comes from the
    /// package).</summary>
    NoKeys,

    /// <summary>The step needs the manifest and the package has none that can be used: absent, more than once, unreadable or too large for step 2,
    /// and also refused by the reader for steps 3 to 6.</summary>
    NoManifest,

    /// <summary><c>manifest.json</c> is canonical JSON whose <c>v</c> is an integer other than 1: a version this verifier does not know.</summary>
    UnsupportedVersion,

    /// <summary>This version of the verifier does not implement the step yet (steps 3 to 5 arrive with 31a-2, step 6 with 31c-2). Like any step not
    /// evaluated, it makes the verdict <see cref="VerifyVerdict.Incomplete"/>: an intact package gives 3 until the six steps exist.</summary>
    NotImplemented,
}

/// <summary>The verdict of a report: the worst status of its steps.</summary>
public enum VerifyVerdict
{
    /// <summary>Every step passed (exit code 0).</summary>
    Intact,

    /// <summary>At least one step failed (exit code 1).</summary>
    Mismatch,

    /// <summary>No step failed, and at least one was not evaluated (exit code 3).</summary>
    Incomplete,
}

/// <summary>
/// What a finding is. Within step 1 the findings are sorted by path (ordinal order of UTF-16 code units) and, on the same path, by the order of this
/// enumeration; step 2 has at most one.
/// </summary>
public enum VerifyFindingCode
{
    /// <summary>The package has no <c>manifest.json</c>.</summary>
    MissingManifest,

    /// <summary>More than one entry of the package has the path: a ZIP could show a person one and the verifier the other.</summary>
    DuplicateEntry,

    /// <summary>Another path of the package is equal to this one under ASCII case folding (<c>leeme.txt</c> and <c>LEEME.txt</c>): a file system
    /// that ignores case would keep only one of them. Every path of such a group is reported.</summary>
    CaseCollision,

    /// <summary>The entry cannot be read: an I/O error, an encrypted entry, a compression the source does not know, a damaged entry.</summary>
    UnreadableEntry,

    /// <summary>The entry is larger than the verifier reads into memory (<see cref="PackageVerifierOptions.MaxEntryBytes"/>): <c>manifest.json</c>,
    /// <c>manifest.jws</c>, or a <c>.jsonl</c> whose lines it counts.</summary>
    TooLarge,

    /// <summary><c>manifest.json</c> is not its own canonical form (<see cref="ManifestError.NotCanonical"/>).</summary>
    ManifestNotCanonical,

    /// <summary><c>manifest.json</c> has a value out of its form (<see cref="ManifestError.Malformed"/>).</summary>
    ManifestMalformed,

    /// <summary><c>manifest.json</c> has a list out of its order (<see cref="ManifestError.NotSorted"/>).</summary>
    ManifestNotSorted,

    /// <summary><c>manifest.json</c> has values that disagree (<see cref="ManifestError.Inconsistent"/>).</summary>
    ManifestInconsistent,

    /// <summary>The manifest lists the file and the package does not have it (<see cref="FileBreak.MissingFile"/>).</summary>
    MissingFile,

    /// <summary>The package has the file and the manifest does not list it (<see cref="FileBreak.ExtraFile"/>; twice is
    /// <see cref="DuplicateEntry"/>).</summary>
    ExtraFile,

    /// <summary>The file has another size (<see cref="FileBreak.SizeMismatch"/>).</summary>
    SizeMismatch,

    /// <summary>The file has the size but another SHA-256: its bytes were changed (<see cref="FileBreak.Sha256Mismatch"/>).</summary>
    Sha256Mismatch,

    /// <summary>A <c>.jsonl</c> that matches its SHA-256 is not lines as <see cref="PackageV1.ParseLedgerLines"/> reads them, so its rows cannot be
    /// counted.</summary>
    MalformedLines,

    /// <summary>A <c>.jsonl</c> that matches its SHA-256 has another number of lines than its <c>rows</c>.</summary>
    RowsMismatch,

    /// <summary>The manifest does not list the file of its template (<c>template.path</c>).</summary>
    TemplateNotListed,

    /// <summary>The manifest does not list <c>ledger/{employeeId}.jsonl</c> of a chain of its <c>ledger</c>.</summary>
    LedgerNotListed,

    /// <summary>The manifest does not list <c>pruebas/{baseDate}/{employeeId}.json</c> of a segment with a <c>baseDate</c>.</summary>
    BaseProofNotListed,

    /// <summary>The manifest does not list <c>anclajes/{date}.json</c> of a day of its range of anchors.</summary>
    AnchorNotListed,

    /// <summary>The package has no <c>manifest.jws</c>.</summary>
    MissingSignature,

    /// <summary><see cref="SignatureBreak.MalformedJws"/>.</summary>
    MalformedJws,

    /// <summary><see cref="SignatureBreak.NotCanonicalHeader"/>.</summary>
    NotCanonicalHeader,

    /// <summary><see cref="SignatureBreak.UnsupportedHeader"/>.</summary>
    UnsupportedHeader,

    /// <summary><see cref="SignatureBreak.MalformedSignature"/>.</summary>
    MalformedSignature,

    /// <summary><see cref="SignatureBreak.UnknownKid"/>: the keys given do not list the <c>kid</c>.</summary>
    UnknownKid,

    /// <summary><see cref="SignatureBreak.MalformedKey"/>.</summary>
    MalformedKey,

    /// <summary><see cref="SignatureBreak.BadSignature"/>: the manifest, the header or the signature was changed, or another key signed.</summary>
    BadSignature,
}
