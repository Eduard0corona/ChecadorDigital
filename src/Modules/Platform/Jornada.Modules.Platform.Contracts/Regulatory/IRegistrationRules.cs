using NodaTime;

namespace Jornada.Modules.Platform.Contracts.Regulatory;

/// <summary>
/// Who must keep the record and since when (01 §5.3, NRM-058), from the instrument of the STPS in the catalogue: the enforceable date of an employer
/// (RN-240), its grace (RN-243), the concepts a record must have (RN-242) and whether a worker is subject to registration or exempt (RN-241). Every
/// answer uses the versions in force on the day asked (RN-222) and names them, so a publication changes the answer on its dates without deploying code.
/// </summary>
public interface IRegistrationRules
{
    /// <summary>RN-240, RN-242 and RN-243 for an employer (razón social, the obliged party) on a day.</summary>
    Task<RegistrationObligation> GetObligationAsync(EmployerRegistrationProfile employer, LocalDate day, CancellationToken cancellationToken);

    /// <summary>
    /// RN-241 for a worker on a day: subject by default; exempt only by an exemption in force with its legal basis, of the instrument (by sector or
    /// position) or of the tenant (<paramref name="tenantExemptions"/>, <c>org.RegistrationExemption</c>).
    /// </summary>
    Task<RegistrationSubjection> GetSubjectionAsync(
        EmployeeRegistrationProfile employee, IReadOnlyList<RegistrationExemptionRule> tenantExemptions, LocalDate day, CancellationToken cancellationToken);
}

/// <summary>Federal or local labor jurisdiction of an employer (RN-240).</summary>
public enum LaborJurisdiction
{
    /// <summary>Federal jurisdiction (art. 527 LFT).</summary>
    Federal,

    /// <summary>Local jurisdiction.</summary>
    Local,
}

/// <summary>What RN-240 needs of an employer.</summary>
/// <param name="ActiveWorkers">Its active workers on the day: the size band derives from them with the thresholds of the instrument.</param>
/// <param name="CapturedSizeBand">
/// The size band HR captured with evidence, which wins over the derived one when the instrument in force declares it; null to derive it.
/// </param>
/// <param name="ScianCode">Its activity (SCIAN); null when unknown, which matches only the rows of the schedule for every sector.</param>
/// <param name="Jurisdiction">Federal or local.</param>
public sealed record EmployerRegistrationProfile(int ActiveWorkers, string? CapturedSizeBand, string? ScianCode, LaborJurisdiction Jurisdiction);

/// <summary>Where an employer is on a day (RN-240, RN-243).</summary>
public enum RegistrationPhase
{
    /// <summary>Before its enforceable date: the record is kept the same (ZG-09), the dashboard shows "no exigible aún" and the compliance alerts are <c>Info</c>.</summary>
    NotYetMandatory,

    /// <summary>Inside the grace after its enforceable date: the compliance alerts are <c>Info</c> with the legend "periodo de gracia".</summary>
    Grace,

    /// <summary>Enforceable: the compliance alerts have their own severity.</summary>
    Mandatory,
}

/// <summary>The obligation of an employer on a day.</summary>
/// <param name="MandatoryFrom">Its enforceable date (RN-240).</param>
/// <param name="GraceEndsOn">The first day after the grace (<c>MandatoryFrom + grace_period_days</c>); null without grace.</param>
/// <param name="Phase">Where the day falls.</param>
/// <param name="SizeBand">The size band that counted (captured or derived); null without an instrument.</param>
/// <param name="CapturedSizeBandIgnored">
/// Whether HR captured a band that the instrument in force does not declare (another spelling, or a band renamed by a later version): the band then
/// derives from the active workers, and HR is asked to capture it again. Never a silent fall to the default date.
/// </param>
/// <param name="StpsRulesVersion">The reference of the instrument; null while it does not exist.</param>
/// <param name="MinFields">The concepts a record must have (RN-242).</param>
/// <param name="ParameterIds">The versions of the catalogue used (RN-222).</param>
public sealed record RegistrationObligation(
    LocalDate MandatoryFrom,
    LocalDate? GraceEndsOn,
    RegistrationPhase Phase,
    string? SizeBand,
    bool CapturedSizeBandIgnored,
    string? StpsRulesVersion,
    IReadOnlyList<string> MinFields,
    IReadOnlyList<Guid> ParameterIds)
{
    /// <summary>Whether the compliance alerts go down to <c>Info</c> (before the enforceable date and inside the grace).</summary>
    public bool AlertsAsInfo => Phase != RegistrationPhase.Mandatory;
}

/// <summary>What RN-241 needs of a worker.</summary>
/// <param name="EmployeeId">The worker (an exemption of a person).</param>
/// <param name="EmployerId">Their employer.</param>
/// <param name="EmployerScianCode">The activity of their employer (an exemption by sector of the instrument).</param>
/// <param name="WorkSiteId">Their work site, when they have one.</param>
/// <param name="PolicyGroupIds">Their policy groups.</param>
/// <param name="Position">Their position, as the instrument or the tenant names it.</param>
public sealed record EmployeeRegistrationProfile(
    Guid EmployeeId, Guid EmployerId, string? EmployerScianCode, Guid? WorkSiteId, IReadOnlyCollection<Guid> PolicyGroupIds, string? Position);

/// <summary>Whom an exemption reaches (06 ENT-RegistrationExemption <c>ScopeType</c>, plus the sector of the instrument).</summary>
public enum RegistrationExemptionScope
{
    /// <summary>One worker (<c>ScopeId</c>).</summary>
    Employee,

    /// <summary>A policy group (<c>ScopeId</c>).</summary>
    PolicyGroup,

    /// <summary>A work site (<c>ScopeId</c>).</summary>
    WorkSite,

    /// <summary>An employer (<c>ScopeId</c>).</summary>
    Employer,

    /// <summary>A position (<c>ScopeValue</c>, compared without case).</summary>
    Position,

    /// <summary>A sector of the SCIAN (<c>ScopeValue</c>, a prefix of the code of the employer): only in the instrument.</summary>
    Sector,
}

/// <summary>Total or partial (RN-241).</summary>
public enum RegistrationExemptionKind
{
    /// <summary>The worker is not subject: <c>Exempt</c> on their workdays, no reminders, no <c>MissingPunch</c>, no absences from missing punches.</summary>
    Total,

    /// <summary>Only the concepts or rules it names stop being required (breaks, for instance).</summary>
    Partial,
}

/// <summary>
/// An exemption with its legal basis and validity (RN-241, 06 ENT-RegistrationExemption). Without a legal basis it is rejected: see
/// <see cref="RegistrationExemptionRule.Problems"/>.
/// </summary>
/// <param name="Scope">Whom it reaches.</param>
/// <param name="ScopeId">The worker, group, site or employer.</param>
/// <param name="ScopeValue">The position or the SCIAN prefix.</param>
/// <param name="Kind">Total or partial.</param>
/// <param name="WaivedConcepts">What a partial exemption stops requiring (<c>breaks</c>…); empty for a total one.</param>
/// <param name="LegalBasis">The instrument, article and date it rests on; mandatory.</param>
/// <param name="ValidFrom">The first day it applies.</param>
/// <param name="ValidTo">The first day it no longer applies; null while open.</param>
public sealed record RegistrationExemptionRule(
    RegistrationExemptionScope Scope,
    Guid? ScopeId,
    string? ScopeValue,
    RegistrationExemptionKind Kind,
    IReadOnlyList<string> WaivedConcepts,
    string? LegalBasis,
    LocalDate ValidFrom,
    LocalDate? ValidTo)
{
    /// <summary>The longest legal basis (06: <c>nvc(400)</c>).</summary>
    public const int MaxLegalBasisLength = 400;

    /// <summary>Why the exemption cannot be activated (empty when it can): RN-241 rejects one without a legal basis, and it needs whom it reaches.</summary>
    public IReadOnlyList<string> Problems()
    {
        List<string> problems = [];
        if (string.IsNullOrWhiteSpace(LegalBasis) || LegalBasis.Length > MaxLegalBasisLength || LegalBasis.Trim() != LegalBasis)
        {
            problems.Add($"Una exención solo se activa con su fundamento (instrumento, artículo y fecha), de 1 a {MaxLegalBasisLength} caracteres (RN-241).");
        }

        var byId = Scope is RegistrationExemptionScope.Employee or RegistrationExemptionScope.PolicyGroup or RegistrationExemptionScope.WorkSite or RegistrationExemptionScope.Employer;
        if (byId ? ScopeId is null || ScopeId == Guid.Empty : string.IsNullOrWhiteSpace(ScopeValue))
        {
            problems.Add(byId ? "La exención necesita a quién alcanza (su identificador)." : "La exención necesita el puesto o el sector que alcanza.");
        }

        if (Kind == RegistrationExemptionKind.Partial ? WaivedConcepts.Count == 0 : WaivedConcepts.Count > 0)
        {
            problems.Add("Una exención parcial dice qué deja de exigirse; una total no lleva conceptos.");
        }

        if (ValidTo is { } to && to <= ValidFrom)
        {
            problems.Add("El fin de la vigencia es el primer día sin ella: posterior al inicio.");
        }

        return problems;
    }

    /// <summary>Whether it is in force on <paramref name="day"/>.</summary>
    public bool IsInForce(LocalDate day) => ValidFrom <= day && (ValidTo is not { } to || day < to);
}

/// <summary>Whether a worker is subject to registration on a day (RN-241).</summary>
/// <param name="Exempt">A total exemption in force reaches them: the <c>Exempt</c> flag of their workdays (D19, "trabajador exceptuado").</param>
/// <param name="WaivedConcepts">The concepts partial exemptions stop requiring (empty when exempt or without exemptions).</param>
/// <param name="LegalBases">The bases of the exemptions that reach them, for the export ("exento según disposición X").</param>
/// <param name="ParameterIds">The versions of the catalogue used (RN-222).</param>
public sealed record RegistrationSubjection(bool Exempt, IReadOnlyList<string> WaivedConcepts, IReadOnlyList<string> LegalBases, IReadOnlyList<Guid> ParameterIds)
{
    /// <summary><c>SubjectToRegistration(employee, day)</c>: true by default (S-01 of 01), false only under a total exemption.</summary>
    public bool SubjectToRegistration => !Exempt;
}
