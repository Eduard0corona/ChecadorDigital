using System.Globalization;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>A section of <c>datos/correcciones.csv</c> (04 REP-028): its code and the statuses of RN-187 it holds.</summary>
/// <param name="Code">The code of the section, the text of the column <c>seccion</c>.</param>
/// <param name="Statuses">The statuses of its corrections.</param>
internal sealed record CorrectionSection(string Code, IReadOnlyList<CorrectionStatusCode> Statuses);

/// <summary>
/// The file <c>datos/correcciones.csv</c> of the package for the authority (04 REP-028; RN-164, RN-165, RF-COR-001 CA2, RF-COR-005 CA2, RF-COR-007;
/// BLK-F1-030 part 30e): every correction of the export with its section, the punch it corrects as it was recorded, what it proposes and what is in force,
/// its origin, reason, author, dates and the bitácora of its events, each with the <c>seq</c> and the <c>entryHash</c> of its entry in the chain of the
/// worker.
/// </summary>
/// <remarks>
/// <para>
/// One row per event of a correction (its bitácora, RF-COR-007), the columns of the correction repeated on each one. The sections go in the order of
/// REP-028 (<c>aceptada</c>, <c>no_aceptada_resuelta_por_empleador</c>, <c>rechazada</c>, <c>sin_respuesta</c>, <c>pendiente</c>, <c>retirada</c>); within
/// a section, by worker in the order of the population, then by the workday, when it was proposed and its id; the events of a correction by <c>seq</c>.
/// A correction is in the section of its status in force: one rejected that HR resolved is in <c>no_aceptada_resuelta_por_empleador</c> (RN-164), with its
/// rejection among its events.
/// </para>
/// <para>
/// The conventions of <see cref="CsvExportWriter"/>: UTF-8 with BOM, CR LF, RFC 4180 and the separator <c>,</c>. The codes are the names of 06
/// (<c>ChangeTime</c>, <c>Accepted</c>, <c>AffectedEmployee</c>); the instants are ISO 8601 with the offset of <c>zona_referencia</c>, the zone of the
/// punch it touches (or of the adscription of the worker at the proposed time, for an <c>AddPunch</c> not applied); the dates are ISO 8601. The text a
/// person typed (<c>numero_trabajador</c>, <c>motivo_texto</c>, <c>justificacion_texto</c>) is guarded against formulas as every text of the files of a
/// template. So are the commitments and the SHA-256 of a content, in base64url without padding as the chain writes them (05 §5.3): that alphabet has
/// <c>-</c>, which starts a formula, so a value that starts with it carries the leading apostrophe, which is not part of the value. Each
/// <c>*_entry_hash</c> is the <c>entryHash</c> of the entry of its <c>*_seq</c> in lowercase hex, as the manifest and <c>anchor.json</c> write a hash:
/// that alphabet cannot start a formula, so it is written as it is.
/// </para>
/// <para>
/// The texts are only those REP-028 names: the reason of the correction and the justification of a resolution by the employer (RN-164), on the row of its
/// event <c>EmployerResolved</c>. The answer of the worker and the evidence go by their commitment only (<c>nota_compromiso</c>,
/// <c>evidencia_compromiso</c>). A text the retention suppressed is empty, with <c>motivo_suprimido</c> or <c>justificacion_suprimida</c> <c>true</c>;
/// its commitment stays.
/// </para>
/// </remarks>
internal static class CorrectionsExportFile
{
    /// <summary>The name of the file in <c>datos/</c>.</summary>
    public const string FileName = "correcciones.csv";

    /// <summary>The name a file of a template cannot take: it would be this one.</summary>
    public const string ReservedTemplateName = "correcciones";

    /// <summary>The separator of the cells, the one a template has by default.</summary>
    public const char Separator = ',';

    /// <summary>The sections, in the order of 04 REP-028.</summary>
    public static IReadOnlyList<CorrectionSection> Sections { get; } =
    [
        new("aceptada", [CorrectionStatusCode.Accepted]),
        new("no_aceptada_resuelta_por_empleador", [CorrectionStatusCode.EmployerResolved]),
        new("rechazada", [CorrectionStatusCode.Rejected]),
        new("sin_respuesta", [CorrectionStatusCode.NoResponse]),
        new("pendiente", [CorrectionStatusCode.PendingEmployee, CorrectionStatusCode.PendingApproval]),
        new("retirada", [CorrectionStatusCode.Withdrawn]),
    ];

    /// <summary>The header line, in Spanish (es-MX), as REP-028 names what the file holds.</summary>
    public static IReadOnlyList<string> Headers { get; } =
    [
        "seccion",
        "correccion_id",
        "correccion_padre_id",
        "trabajador_id",
        "numero_trabajador",
        "fecha_jornada",
        "zona_referencia",
        "tipo",
        "origen",
        "estado",
        "motivo",
        "motivo_texto",
        "motivo_suprimido",
        "motivo_compromiso",
        "propuesta_por",
        "propuesta_en",
        "plazo_respuesta",
        "aplicada_en",
        "marcaje_id",
        "marcaje_folio",
        "original_tipo",
        "original_hora",
        "original_seq",
        "original_entry_hash",
        "propuesto_tipo",
        "propuesto_hora",
        "propuesto_fecha_jornada",
        "vigente_tipo",
        "vigente_hora",
        "vigente_estado",
        "vigente_fecha_jornada",
        "aplicacion_seq",
        "aplicacion_entry_hash",
        "evento_id",
        "evento",
        "evento_estado_anterior",
        "evento_estado",
        "evento_rol",
        "evento_autor",
        "evento_en_nombre_de",
        "evento_en",
        "evento_seq",
        "evento_entry_hash",
        "evento_contenido_sha256",
        "nota_compromiso",
        "justificacion_texto",
        "justificacion_suprimida",
        "evidencia_compromiso",
    ];

    /// <summary>
    /// For each column, whether its cells are guarded against formulas (<see cref="CsvExportWriter"/>): the text a person typed (the number of the worker,
    /// the reason, the justification) and the values in base64url (the commitments and the SHA-256 of a content), whose alphabet has <c>-</c>. The
    /// <c>*_entry_hash</c> in hex are not: their alphabet cannot start a formula.
    /// </summary>
    public static IReadOnlyList<bool> Guarded { get; } =
    [
        .. Headers.Select(static header => header
            is "numero_trabajador" or "motivo_texto" or "justificacion_texto"
            or "motivo_compromiso" or "evento_contenido_sha256" or "nota_compromiso" or "evidencia_compromiso"),
    ];

    /// <summary>
    /// Whether <paramref name="correction"/> is an <c>AddPunch</c> not applied: no punch says where it was recorded yet, so <see cref="Zone"/> needs the
    /// employer its proposal was chained with.
    /// </summary>
    /// <param name="correction">The correction.</param>
    public static bool PlacedByProposal(CorrectionForExport correction)
    {
        ArgumentNullException.ThrowIfNull(correction);
        return (correction.Target ?? correction.Created) is null;
    }

    /// <summary>
    /// The reference zone of <paramref name="correction"/> when the export holds it, null when it does not: of the employer of the export, on a work site it
    /// reaches, with the workday it corrects (or the one a reassignment proposes) in the period (04 REP-028: "solo sus días bajo ese patrón"). The punch it
    /// touches says where it was recorded. An <c>AddPunch</c> not applied has no punch yet: it is of the employer its proposal was chained with
    /// (<paramref name="proposalEmployer"/>, as TimeTracking answers it), and the adscription of the worker at the proposed time says where, as
    /// <c>CorrectionWindow</c> placed it; never the adscription of its workday, which may be under another employer (a night shift that ends on the first
    /// day of a new relation).
    /// </summary>
    /// <remarks>
    /// The adscription at the proposed time is the latest one that had started by the date of that instant in its own zone, as
    /// <c>IOrganizationQueries.GetPunchContextAsync</c> reads it. Its end does not count: the export sees only the adscriptions within the period, so the
    /// one that follows may be out of sight, and an end recorded after the proposal must not leave the correction without a place.
    /// </remarks>
    /// <param name="plan">The export.</param>
    /// <param name="worker">The worker, with their relations with the employer.</param>
    /// <param name="correction">The correction.</param>
    /// <param name="proposalEmployer">The employer of the entry <c>CorrectionProposed</c> of an <c>AddPunch</c> not applied (<see cref="PlacedByProposal"/>);
    /// null for any other correction, which its punch places.</param>
    /// <exception cref="ArgumentException">An <c>AddPunch</c> not applied without <paramref name="proposalEmployer"/> or without its proposed time.</exception>
    public static DateTimeZone? Zone(
        AuthorityExportPlan plan, AuthorityExportGenerator.ExportWorker worker, CorrectionForExport correction, Guid? proposalEmployer)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(worker);
        ArgumentNullException.ThrowIfNull(correction);
        LocalDate[] dates = correction.ProposedWorkdayDate is { } proposed ? [correction.WorkdayDate, proposed] : [correction.WorkdayDate];
        if ((correction.Target ?? correction.Created) is { } punch)
        {
            return dates.Any(date => plan.Holds(punch.EmployerId, punch.WorkSiteId, date)) ? ExportZones.Of(punch.ReferenceTimeZone) : null;
        }

        var employer = proposalEmployer
            ?? throw new ArgumentException("An added punch not applied is of the employer its proposal was chained with.", nameof(proposalEmployer));
        var at = correction.ProposedOccurredAt ?? throw new ArgumentException("An added punch has its proposed time.", nameof(correction));
        if (employer != plan.EmployerId || !dates.Any(plan.Dates.Contains))
        {
            return null;
        }

        var placed = worker.Employments
            .SelectMany(static employment => employment.Adscriptions)
            .Where(adscription => adscription.ValidFrom <= at.InZone(ExportZones.Of(adscription.TimeZone)).Date)
            .MaxBy(static adscription => adscription.ValidFrom);
        return placed is not null && plan.Reaches(placed.WorkSiteId) ? ExportZones.Of(placed.TimeZone) : null;
    }

    /// <summary>The rows of <paramref name="correction"/>: one per event, by <c>seq</c>; one without event columns if it had none.</summary>
    /// <param name="section">The code of its section.</param>
    /// <param name="worker">Its worker.</param>
    /// <param name="correction">The correction.</param>
    /// <param name="zone">Its reference zone (<see cref="Zone"/>).</param>
    /// <param name="entryHash">The <c>entryHash</c> of an entry of the chain of the worker by its <c>seq</c>, one of <see cref="ReferencedSeqs"/>.</param>
    public static IEnumerable<IReadOnlyList<string>> Rows(
        string section, AuthorityExportGenerator.ExportWorker worker, CorrectionForExport correction, DateTimeZone zone, Func<long, byte[]> entryHash)
    {
        ArgumentNullException.ThrowIfNull(worker);
        ArgumentNullException.ThrowIfNull(correction);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(entryHash);
        string Hash(long? seq) => seq is { } value ? Convert.ToHexStringLower(entryHash(value)) : string.Empty;
        var target = correction.Target;
        var punch = target ?? correction.Created;
        string[] common =
        [
            section,
            Id(correction.CorrectionId),
            Id(correction.ParentCorrectionId),
            Id(correction.Employee.Value),
            worker.NumberOn(correction.WorkdayDate),
            Day(correction.WorkdayDate),
            zone.Id,
            correction.Kind,
            correction.Origin,
            correction.Status.ToString(),
            correction.ReasonCode,
            correction.Reason.Text ?? string.Empty,
            Flag(correction.Reason.Suppressed),
            correction.ReasonCommitment,
            Id(correction.ProposedBy.Value),
            At(correction.ProposedAt, zone),
            At(correction.ResponseDueAt, zone),
            At(correction.AppliedAt, zone),
            Id(punch?.PunchId),
            punch?.Folio ?? string.Empty,
            target?.RecordedType.ToString() ?? string.Empty,
            At(target?.RecordedAt, zone),
            Seq(target?.LedgerSeq),
            Hash(target?.LedgerSeq),
            correction.ProposedType?.ToString() ?? string.Empty,
            At(correction.ProposedOccurredAt, zone),
            Day(correction.ProposedWorkdayDate),
            punch?.Type.ToString() ?? string.Empty,
            At(punch?.At, zone),
            punch?.Status.ToString() ?? string.Empty,
            Day(punch?.WorkdayDate),
            Seq(correction.ApplicationSeq),
            Hash(correction.ApplicationSeq),
        ];
        if (correction.Events.Count == 0)
        {
            yield return [.. common, .. Enumerable.Repeat(string.Empty, Headers.Count - common.Length)];
            yield break;
        }

        foreach (var step in correction.Events)
        {
            yield return
            [
                .. common,
                Id(step.EventId),
                step.EventType,
                step.FromStatus ?? string.Empty,
                step.ToStatus,
                step.ActorRole,
                Id(step.Actor?.Value),
                Id(step.OnBehalfOf?.Value),
                At(step.RecordedAt, zone),
                Seq(step.LedgerSeq),
                Hash(step.LedgerSeq),
                step.ContentSha256,
                step.NoteCommitment ?? string.Empty,
                step.Justification?.Text ?? string.Empty,
                step.Justification is { } justification ? Flag(justification.Suppressed) : string.Empty,
                step.EvidenceCommitment ?? string.Empty,
            ];
        }
    }

    /// <summary>
    /// The entries of the chain of the worker the rows of <paramref name="correction"/> reference: each of its events, the punch it corrects as it was
    /// recorded and the entry that applied it (the punch an <c>AddPunch</c> created, the change of status of an invalidation).
    /// </summary>
    /// <param name="correction">The correction.</param>
    public static IEnumerable<long> ReferencedSeqs(CorrectionForExport correction)
    {
        ArgumentNullException.ThrowIfNull(correction);
        foreach (var step in correction.Events)
        {
            yield return step.LedgerSeq;
        }

        if (correction.Target is { } target)
        {
            yield return target.LedgerSeq;
        }

        if (correction.ApplicationSeq is { } application)
        {
            yield return application;
        }
    }

    private static string Id(Guid? id) => id?.ToString("D") ?? string.Empty;

    private static string Day(LocalDate? date) => date is { } day ? LocalDatePattern.Iso.Format(day) : string.Empty;

    private static string At(Instant? at, DateTimeZone zone) => at is { } instant ? ExportCellFormatter.Text(instant.InZone(zone).ToOffsetDateTime()) : string.Empty;

    private static string Seq(long? seq) => seq?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    // As a template writes a yes or no without a format (ExportCellFormatter).
    private static string Flag(bool value) => value ? "true" : "false";
}
