using System.Globalization;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>An act on the agreement that <c>datos/convenios.csv</c> writes, with its section and the reference zone its instant is written in.</summary>
/// <param name="Section">The code of its section: <see cref="AgreementsExportFile.BeforePeriod"/> or <see cref="AgreementsExportFile.InPeriod"/>.</param>
/// <param name="Act">The act, as the chain records it.</param>
/// <param name="Zone">The reference zone of the worker when it was recorded (<see cref="AgreementsExportFile.Zone"/>).</param>
internal sealed record AgreementRow(string Section, ChainedAgreementAct Act, DateTimeZone Zone);

/// <summary>
/// The file <c>datos/convenios.csv</c> of the package for the authority (04 REP-028: "Aceptaciones (versión, hash del documento, fecha, canal,
/// <c>entryHash</c>)"; RN-168, RN-189, TST-040 in its part of the export; BLK-F1-030 part 30f): the acts on the agreement of registration of the employer
/// of each worker of the export as the entries <c>AgreementAccepted</c> of their chains record them (<see cref="IAgreementEvidence"/>), each with the
/// <c>seq</c> and the <c>entryHash</c> of its entry; and a row <see cref="WithoutAgreement"/> for a worker of the export without one.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 30f, minimization of PRV-035): of the acts of a worker up to the cut, the file holds the last act before the period, the last
/// acceptance before the period when a decline came after it (the records of the period stay tied to the last version accepted, RN-168), and every act
/// recorded in the period; an act after the period does not change what was in force in it and stays out. An act is before, in or after the period by the
/// date of its instant in its reference zone.
/// </para>
/// <para>
/// One row per act, by worker in the order of the population and then by <c>seq</c>. The conventions of <see cref="CsvExportWriter"/>: UTF-8 with BOM,
/// CR LF, RFC 4180 and the separator <c>,</c>. The codes are the names the body of the entry writes (<c>Accepted</c>, <c>Declined</c>; <c>App</c>,
/// <c>Web</c>, <c>Paper</c>, <c>Cct</c>, <c>InternalRegulation</c>); the instant is ISO 8601 with the offset of <c>zona_referencia</c>; the SHA-256 of the
/// text of the version and the <c>entryHash</c> are lowercase hex, as the manifest and <c>anchor.json</c> write a hash. Only the number of the worker is
/// text a person typed, and it is guarded against formulas; every other cell is an id, a name of letters, a date or hex, which cannot start one.
/// </para>
/// <para>
/// What the chain does not hold is not written: the number of the version (<c>convenios/{id}-v{n}.pdf</c>), whether a later version was already published
/// (<c>PendingReacceptance</c>, <c>NewerVersionPending</c>), the reference HR registered with a paper (free text, kept only in Compliance), the device and
/// the commitment of the address (<c>deviceId</c>, <c>ipCommitment</c>, which stay in the lines of <c>ledger/</c>).
/// </para>
/// </remarks>
internal static class AgreementsExportFile
{
    /// <summary>The name of the file in <c>datos/</c>.</summary>
    public const string FileName = "convenios.csv";

    /// <summary>The name a file of a template cannot take: it would be this one.</summary>
    public const string ReservedTemplateName = "convenios";

    /// <summary>The separator of the cells, the one a template has by default.</summary>
    public const char Separator = ',';

    /// <summary>The section of an act recorded before the first day of the period: what was in force when it started.</summary>
    public const string BeforePeriod = "anterior_al_periodo";

    /// <summary>The section of an act recorded in the period, up to the cut.</summary>
    public const string InPeriod = "en_el_periodo";

    /// <summary>
    /// The section of the row of a worker of the export without an act on the agreement of the employer up to the end of the period (or up to the cut):
    /// RN-168 "sin convenio vigente aceptado". A worker who only declined has the rows of the declines, none of an acceptance.
    /// </summary>
    public const string WithoutAgreement = "sin_convenio";

    /// <summary>The action of an acceptance, as the body of <c>AgreementAccepted</c> writes it (06 ENT-AgreementAcceptance <c>Action</c>).</summary>
    public const string Accepted = "Accepted";

    /// <summary>
    /// The zone of reference of a worker with no adscription the export sees: the zone of reference of the country, in which the dates of a relation are
    /// read (06 ENT-Employment).
    /// </summary>
    public static readonly DateTimeZone CountryZone = ExportZones.Of("America/Mexico_City");

    /// <summary>The header line, in Spanish (es-MX).</summary>
    public static IReadOnlyList<string> Headers { get; } =
    [
        "seccion",
        "trabajador_id",
        "numero_trabajador",
        "zona_referencia",
        "acto_id",
        "version_convenio_id",
        "accion",
        "canal",
        "contenido_sha256",
        "registrado_en",
        "seq",
        "entry_hash",
    ];

    /// <summary>For each column, whether its cells are guarded against formulas (<see cref="CsvExportWriter"/>): only the number of the worker.</summary>
    public static IReadOnlyList<bool> Guarded { get; } = [.. Headers.Select(static header => header == "numero_trabajador")];

    /// <summary>
    /// The reference zone of <paramref name="worker"/> at <paramref name="at"/>: the zone of the adscription the export sees that had started by the date of
    /// that instant in its own zone, the latest one (as <see cref="CorrectionsExportFile.Zone"/> places an <c>AddPunch</c> not applied); the earliest one
    /// when the instant is before all of them (an act before the period, under an adscription the export does not see); <see cref="CountryZone"/> when the
    /// export sees none.
    /// </summary>
    /// <param name="worker">The worker, with their relations with the employer.</param>
    /// <param name="at">The instant.</param>
    public static DateTimeZone Zone(AuthorityExportGenerator.ExportWorker worker, Instant at)
    {
        ArgumentNullException.ThrowIfNull(worker);
        var adscriptions = worker.Employments.SelectMany(static employment => employment.Adscriptions).ToList();
        if (adscriptions.Count == 0)
        {
            return CountryZone;
        }

        var placed = adscriptions
            .Where(adscription => adscription.ValidFrom <= at.InZone(ExportZones.Of(adscription.TimeZone)).Date)
            .MaxBy(static adscription => adscription.ValidFrom)
            ?? adscriptions.MinBy(static adscription => adscription.ValidFrom)!;
        return ExportZones.Of(placed.TimeZone);
    }

    /// <summary>
    /// The acts of <paramref name="worker"/> the file holds (see the remarks of the class), by <c>seq</c>, each with its section and zone; none when the
    /// worker has none before or in the period.
    /// </summary>
    /// <param name="plan">The export.</param>
    /// <param name="worker">The worker.</param>
    /// <param name="acts">Every act of the worker on the agreement of the employer up to the cut, in any order.</param>
    /// <exception cref="ArgumentException">An act of another worker.</exception>
    public static IReadOnlyList<AgreementRow> Select(AuthorityExportPlan plan, AuthorityExportGenerator.ExportWorker worker, IReadOnlyCollection<ChainedAgreementAct> acts)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(worker);
        ArgumentNullException.ThrowIfNull(acts);
        if (acts.Any(act => act.Employee != worker.Employee))
        {
            throw new ArgumentException("The acts are of the worker.", nameof(acts));
        }

        List<(ChainedAgreementAct Act, DateTimeZone Zone, LocalDate Date)> placed =
        [
            .. acts.Select(act =>
            {
                var zone = Zone(worker, act.RecordedAt);
                return (act, zone, act.RecordedAt.InZone(zone).Date);
            }).OrderBy(static act => act.act.RecordedAt).ThenBy(static act => act.act.Seq),
        ];
        var before = placed.Where(act => act.Date < plan.Dates.Start).ToList();
        List<AgreementRow> rows = [];
        if (before.Count > 0)
        {
            var last = before[^1];
            if (last.Act.Action != Accepted && before.FindLast(static act => act.Act.Action == Accepted) is { Act: not null } accepted)
            {
                rows.Add(new AgreementRow(BeforePeriod, accepted.Act, accepted.Zone));
            }

            rows.Add(new AgreementRow(BeforePeriod, last.Act, last.Zone));
        }

        rows.AddRange(placed.Where(act => plan.Dates.Contains(act.Date)).Select(static act => new AgreementRow(InPeriod, act.Act, act.Zone)));
        return [.. rows.OrderBy(static row => row.Act.Seq)];
    }

    /// <summary>
    /// The rows of <paramref name="worker"/>: one per act of <paramref name="selected"/> (<see cref="Select"/>), or one <see cref="WithoutAgreement"/> with
    /// only the worker when there is none.
    /// </summary>
    /// <param name="plan">The export.</param>
    /// <param name="worker">The worker.</param>
    /// <param name="selected">Its acts in the file.</param>
    public static IEnumerable<IReadOnlyList<string>> Rows(AuthorityExportPlan plan, AuthorityExportGenerator.ExportWorker worker, IReadOnlyList<AgreementRow> selected)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(worker);
        ArgumentNullException.ThrowIfNull(selected);
        var employee = Id(worker.Employee.Value);
        if (selected.Count == 0)
        {
            yield return [WithoutAgreement, employee, worker.NumberOn(plan.Dates.End), .. Enumerable.Repeat(string.Empty, Headers.Count - 3)];
            yield break;
        }

        foreach (var (section, act, zone) in selected)
        {
            var local = act.RecordedAt.InZone(zone);
            yield return
            [
                section,
                employee,
                worker.NumberOn(local.Date),
                zone.Id,
                Id(act.ActId),
                Id(act.AgreementVersionId),
                act.Action,
                act.Channel,
                Convert.ToHexStringLower(act.ContentSha256.Span),
                ExportCellFormatter.Text(local.ToOffsetDateTime()),
                act.Seq.ToString(CultureInfo.InvariantCulture),
                Convert.ToHexStringLower(act.EntryHash.Span),
            ];
        }
    }

    private static string Id(Guid id) => id.ToString("D");
}
