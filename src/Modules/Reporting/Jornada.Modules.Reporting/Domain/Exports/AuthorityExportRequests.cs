using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>Why an authority export is generated (RF-AUT-005: "inspección, juicio, auditoría interna, solicitud del trabajador, otro").</summary>
internal enum ExportReasonCode
{
    /// <summary>An inspection of the labour authority (STPS or a state one).</summary>
    Inspection,

    /// <summary>A lawsuit before a labour court.</summary>
    Lawsuit,

    /// <summary>An internal audit of the employer.</summary>
    InternalAudit,

    /// <summary>The worker asked for their own record.</summary>
    EmployeeRequest,

    /// <summary>Another reason, which the reference explains.</summary>
    Other,
}

/// <summary>The codes of 07 an export answers with.</summary>
internal static class ExportErrors
{
    /// <summary>An authority export without reason or reference (07, 422; RF-AUT-005 CA1).</summary>
    public const string ExportReasonRequired = nameof(ExportReasonRequired);

    /// <summary>Including coordinates or photos without a justification (07, 422; RF-AUT-002 CA2).</summary>
    public const string SensitiveExportJustificationRequired = nameof(SensitiveExportJustificationRequired);

    /// <summary>A link for a file that already expired, after its 7 days (07, 409): the export has to be generated again.</summary>
    public const string ExportFileExpired = nameof(ExportFileExpired);

    /// <summary>A download token that expired, after at most 24 hours (07, 410; D39): ask for another with <c>/download-links</c>.</summary>
    public const string DownloadLinkExpired = nameof(DownloadLinkExpired);

    /// <summary>An action the status of the export does not admit (07, 409): cancelling one already running, a link for one not completed.</summary>
    public const string InvalidStateTransition = nameof(InvalidStateTransition);
}

/// <summary>What a person asks for when they request an authority export (07 <c>POST /exports/authority</c>), before it is checked.</summary>
/// <param name="EmployerId">The employer (UX-075: "razón social (obligatoria)").</param>
/// <param name="WorkSiteIds">The work sites; null or empty for all of the employer.</param>
/// <param name="EmployeeIds">The workers; null or empty for all of the scope, the ones who left included (RF-AUT-001 CA1).</param>
/// <param name="From">The first date of the period.</param>
/// <param name="To">The last date of the period.</param>
/// <param name="ReasonCode">The reason, one of <see cref="ExportReasonCode"/> by its name.</param>
/// <param name="Reference">The reference (number of the file of the lawsuit or of the order of inspection).</param>
/// <param name="IncludeCoordinates">Whether to include the exact coordinates.</param>
/// <param name="IncludeSelfies">Whether to include the photos.</param>
/// <param name="SensitiveJustification">Why the coordinates or the photos are included.</param>
internal sealed record AuthorityExportInput(
    Guid EmployerId,
    IReadOnlyList<Guid>? WorkSiteIds,
    IReadOnlyList<Guid>? EmployeeIds,
    LocalDate From,
    LocalDate To,
    string? ReasonCode,
    string? Reference,
    bool IncludeCoordinates,
    bool IncludeSelfies,
    string? SensitiveJustification);

/// <summary>An authority export request that passed its rules, normalised: the lists without repeats and the texts trimmed.</summary>
/// <param name="EmployerId">The employer.</param>
/// <param name="WorkSiteIds">The work sites, in the order given, without repeats; empty for all of the employer.</param>
/// <param name="EmployeeIds">The workers, in the order given, without repeats; empty for all of the scope.</param>
/// <param name="From">The first date of the period.</param>
/// <param name="To">The last date of the period.</param>
/// <param name="Reason">The reason.</param>
/// <param name="Reference">The reference, trimmed.</param>
/// <param name="IncludeCoordinates">Whether the exact coordinates go in.</param>
/// <param name="IncludeSelfies">Whether the photos go in.</param>
/// <param name="SensitiveJustification">The justification, trimmed; null when nothing sensitive goes in.</param>
internal sealed record AuthorityExportRequest(
    Guid EmployerId,
    IReadOnlyList<Guid> WorkSiteIds,
    IReadOnlyList<Guid> EmployeeIds,
    LocalDate From,
    LocalDate To,
    ExportReasonCode Reason,
    string Reference,
    bool IncludeCoordinates,
    bool IncludeSelfies,
    string? SensitiveJustification)
{
    /// <summary>Whether something minimised by default goes in (PRV-035): the exact coordinates or the photos.</summary>
    public bool IncludesSensitive => IncludeCoordinates || IncludeSelfies;
}

/// <summary>Why a request does not pass, with the code of 07 it answers with, the field of the body and the message in Spanish.</summary>
/// <param name="Code">The code of 07 (<see cref="ExportErrors"/>, or <see cref="ErrorCodes.ValidationFailed"/>).</param>
/// <param name="Field">The field of the body, in camelCase as the contract names it.</param>
/// <param name="Message">The message for the person, in Spanish.</param>
internal sealed record ExportRequestProblem(string Code, string Field, string Message);

/// <summary>
/// The rules of an authority export request (RF-AUT-001, RF-AUT-002 CA2, RF-AUT-005 CA1, UX-075), pure: whether it is generated and with what. What
/// needs the database (the employer, the work sites and the workers exist and are in the scope of the person, the template is in force) is checked by
/// the command, not here.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-029 part 29b): the period is of at most <see cref="MaxPeriodYears"/> years and ends today at the latest, in the zone of
/// reference of the tenant. Five years is the longest any record is kept after a worker leaves (R-LAB, D17); what the retention of each worker already
/// removed simply is not in the file, and what is blocked is exported, because handing it to the authority is the legal obligation the block keeps it
/// for. UX-075's "periodo fuera de retención → error con el límite" is the message of the limit here.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: a justification without anything sensitive is dropped, not rejected (the switches of UX-075 may be turned off after writing it), and
/// at most <see cref="MaxWorkSites"/> work sites and <see cref="MaxEmployees"/> workers are named one by one; a larger scope is the whole employer or the
/// whole work site.
/// </para>
/// </remarks>
internal static class AuthorityExportRequests
{
    /// <summary>The longest period, in years (R-LAB, D17).</summary>
    public const int MaxPeriodYears = 5;

    /// <summary>The longest reference (06 <c>Reference</c> nvc(120)).</summary>
    public const int MaxReferenceLength = 120;

    /// <summary>The longest justification (06 <c>SensitiveJustification</c> nvc(400)).</summary>
    public const int MaxJustificationLength = 400;

    /// <summary>The most work sites named one by one.</summary>
    public const int MaxWorkSites = 500;

    /// <summary>The most workers named one by one.</summary>
    public const int MaxEmployees = 1000;

    private static readonly LocalDatePattern DayMonthYear = LocalDatePattern.CreateWithInvariantCulture("dd'/'MM'/'uuuu");

    /// <summary>The reasons by their exact name: <see cref="Enum.TryParse{TEnum}(string, out TEnum)"/> would also take a number or a list.</summary>
    private static readonly Dictionary<string, ExportReasonCode> Reasons =
        Enum.GetValues<ExportReasonCode>().ToDictionary(static reason => reason.ToString(), StringComparer.Ordinal);

    /// <summary>The request, normalised, or why it does not pass; <paramref name="today"/> is the date of today in the zone of reference of the tenant.</summary>
    /// <param name="input">What the person asked for.</param>
    /// <param name="today">The date of today in the zone of reference of the tenant.</param>
    /// <param name="problems">Why it does not pass; empty when it passes.</param>
    public static AuthorityExportRequest? Check(AuthorityExportInput input, LocalDate today, out IReadOnlyList<ExportRequestProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(input);
        var found = new List<ExportRequestProblem>();
        problems = found;

        if (input.EmployerId == Guid.Empty)
        {
            found.Add(Invalid("employerId", "Elige la razón social."));
        }

        var workSites = Distinct(input.WorkSiteIds);
        if (workSites.Contains(Guid.Empty) || workSites.Count > MaxWorkSites)
        {
            found.Add(Invalid("workSiteIds", $"Elige de 1 a {MaxWorkSites} centros de trabajo, o ninguno para toda la razón social."));
        }

        var employees = Distinct(input.EmployeeIds);
        if (employees.Contains(Guid.Empty) || employees.Count > MaxEmployees)
        {
            found.Add(Invalid("employeeIds", $"Elige de 1 a {MaxEmployees} trabajadores, o ninguno para todos los del alcance."));
        }

        CheckPeriod(input.From, input.To, today, found);

        var reason = Reason(input.ReasonCode, found);
        var reference = input.Reference?.Trim();
        if (string.IsNullOrEmpty(reference))
        {
            found.Add(new(ExportErrors.ExportReasonRequired, "reference", "Escribe la referencia: el número de expediente o de la orden de inspección."));
        }
        else if (reference.Length > MaxReferenceLength)
        {
            found.Add(Invalid("reference", $"La referencia tiene a lo más {MaxReferenceLength} caracteres."));
        }

        var sensitive = input.IncludeCoordinates || input.IncludeSelfies;
        var justification = sensitive ? input.SensitiveJustification?.Trim() : null;
        if (sensitive && string.IsNullOrEmpty(justification))
        {
            found.Add(new(
                ExportErrors.SensitiveExportJustificationRequired,
                "sensitiveJustification",
                "Escribe por qué incluyes coordenadas exactas o fotos; queda en la bitácora."));
        }
        else if (justification is { Length: > MaxJustificationLength })
        {
            found.Add(Invalid("sensitiveJustification", $"La justificación tiene a lo más {MaxJustificationLength} caracteres."));
        }

        return found.Count > 0 || reason is null || reference is null
            ? null
            : new AuthorityExportRequest(
                input.EmployerId,
                workSites,
                employees,
                input.From,
                input.To,
                reason.Value,
                reference,
                input.IncludeCoordinates,
                input.IncludeSelfies,
                justification);
    }

    /// <summary>
    /// The code the whole request answers with when it has problems: the reason first (RF-AUT-005 CA1: "sin motivo, no se genera"), then the
    /// justification, then any other validation.
    /// </summary>
    /// <param name="problems">The problems of <see cref="Check"/>, at least one.</param>
    public static string CodeOf(IReadOnlyList<ExportRequestProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        return problems.Any(static problem => problem.Code == ExportErrors.ExportReasonRequired) ? ExportErrors.ExportReasonRequired
            : problems.Any(static problem => problem.Code == ExportErrors.SensitiveExportJustificationRequired) ? ExportErrors.SensitiveExportJustificationRequired
            : problems.Count > 0 ? ErrorCodes.ValidationFailed
            : throw new ArgumentException("A request without problems has no code.", nameof(problems));
    }

    private static void CheckPeriod(LocalDate from, LocalDate to, LocalDate today, List<ExportRequestProblem> found)
    {
        if (from > to)
        {
            found.Add(Invalid("to", "La fecha final no puede ser anterior a la inicial."));
        }
        else if (to > today)
        {
            found.Add(Invalid("to", "El periodo termina hoy a más tardar."));
        }
        else if (from < to.PlusYears(-MaxPeriodYears))
        {
            var earliest = DayMonthYear.Format(to.PlusYears(-MaxPeriodYears));
            found.Add(Invalid("from", $"El periodo es de a lo más {MaxPeriodYears} años: para terminar el {DayMonthYear.Format(to)} empieza el {earliest} o después."));
        }
    }

    private static ExportReasonCode? Reason(string? code, List<ExportRequestProblem> found)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            found.Add(new(ExportErrors.ExportReasonRequired, "reasonCode", "Elige el motivo de la exportación."));
            return null;
        }

        if (Reasons.TryGetValue(code, out var reason))
        {
            return reason;
        }

        found.Add(Invalid("reasonCode", "El motivo es inspección, juicio, auditoría interna, solicitud del trabajador u otro."));
        return null;
    }

    private static List<Guid> Distinct(IReadOnlyList<Guid>? ids) => ids is null ? [] : [.. ids.Distinct()];

    private static ExportRequestProblem Invalid(string field, string message) => new(ErrorCodes.ValidationFailed, field, message);
}
