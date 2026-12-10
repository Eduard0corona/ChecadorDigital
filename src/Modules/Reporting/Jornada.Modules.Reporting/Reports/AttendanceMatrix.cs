using Jornada.Modules.Reporting.Domain.Metrics;
using NodaTime;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// The status of a cell of the attendance matrix (REP-004, RF-REP-003) that the daily fact can tell in BLK-F1-032, in the order of the legend of 04:
/// each one with its icon and abbreviation in the web, never only a color (RNF-014).
/// </summary>
/// <remarks>
/// SUPUESTO (S3): without the absences of BLK-F2-010 nor the punctuality of BLK-F2-005 there is no "Retardo", "Falta preliminar", "Falta", "Avisó",
/// "Vacaciones", "Incapacidad", "Permiso", "Licencia", "Suspensión" nor "Viaje": a closed expected day without a punch in force is
/// <see cref="WithoutRecord"/>, never "Falta", and one whose evaluation is still open is <see cref="Pending"/>.
/// </remarks>
internal enum MatrixStatus
{
    /// <summary>"Asistió" (A): an expected day with a punch in force (<c>ATT</c>).</summary>
    Attended,

    /// <summary>
    /// "Incompleta" (I): attended, with a missing punch open (RN-031), or with only orphan punches (<c>ORPH</c>): an orphan whose day closes unresolved
    /// counts as an incomplete workday and stays flagged (04 §3.0, A-07).
    /// </summary>
    Incomplete,

    /// <summary>"En revisión" (?): attended, resting on a punch "en revisión" (RN-030).</summary>
    UnderReview,

    /// <summary>"Sin registro" (SR): an expected day whose evaluation closed without a punch in force (S3), where 04 has "Falta".</summary>
    WithoutRecord,

    /// <summary>"Pendiente" (…): an expected day without a punch in force whose evaluation has not closed yet (<c>CERR</c>): today, or a later date.</summary>
    Pending,

    /// <summary>"Descanso" (D): the weekly rest, or a day the schedule does not work (RN-041).</summary>
    Rest,

    /// <summary>"Festivo" (Fe): a mandatory rest day (art. 74) the worker is not designated to work (art. 75).</summary>
    Holiday,

    /// <summary>"Remoto" (Rm): attended, in telework (RN-140, art. 330-A).</summary>
    Remote,

    /// <summary>"Sin horario" (SH): a working day without a schedule (RN-044, G1): never late, never absent.</summary>
    NoSchedule,

    /// <summary>"Exento" (Ex): not subject to the register on the date, or exempt (RN-241).</summary>
    Exempt,

    /// <summary>"No vigente" (—): no labour relation in force on the date, or the date is outside what the caller sees (RF-REP-011).</summary>
    NotInForce,
}

/// <summary>A cell of the matrix: a worker on a date.</summary>
/// <param name="Date">The date.</param>
/// <param name="Status">Its status; null when the row lacks what tells it (the counts of punches of a row before part 32b-3 without worked minutes, S2).</param>
/// <param name="Worked">With a worked segment (<c>TRAB</c>: <c>W_d &gt; 0</c>), also on a rest day or a holiday.</param>
/// <param name="Provisional">Counts in <c>n_prov</c> (04 §1.3).</param>
/// <param name="Corrected">With a value corrected (RN-031).</param>
/// <param name="Disputed">With a value resolved by the employer (D14).</param>
/// <param name="NoAgreement">Without an agreement of register (RN-168); null without the column, or without a row.</param>
internal sealed record MatrixCell(LocalDate Date, MatrixStatus? Status, bool Worked, bool Provisional, bool Corrected, bool Disputed, bool? NoAgreement);

/// <summary>The totals of a date over every worker of the report (04 REP-004 "totales por columna").</summary>
/// <param name="Date">The date.</param>
/// <param name="Scheduled">Scheduled (<c>PROG</c>).</param>
/// <param name="Present">Presence reported (<c>ATT</c>): <see cref="MatrixStatus.Attended"/>, <see cref="MatrixStatus.Incomplete"/>,
/// <see cref="MatrixStatus.UnderReview"/> or <see cref="MatrixStatus.Remote"/>.</param>
/// <param name="WithoutRecord"><see cref="MatrixStatus.WithoutRecord"/>: where 04 counts the absent until BLK-F2-010 (S3).</param>
internal sealed record MatrixColumn(LocalDate Date, int Scheduled, int Present, int WithoutRecord);

/// <summary>
/// The attendance matrix of REP-004 (RF-REP-003 CA1; BLK-F1-032 part 32d-1b): for each worker and date of the range, a status with the sets of 04 §3.0
/// that the metrics of 32a already use, so a cell never disagrees with MET-002, MET-004 or MET-058 of the same rows. Pure.
/// </summary>
/// <remarks>
/// SUPUESTO: one status per cell, the first that applies: not in force; exempt; not scheduled (holiday, rest, without a schedule); and on a scheduled day
/// with a punch in force, incomplete, then "en revisión", then remote, then attended (MET-004 counts the four as attended, RN-030). The flags of the cell
/// keep what the status does not show.
/// </remarks>
internal static class AttendanceMatrix
{
    /// <summary>The statuses in the order of the legend.</summary>
    public static IReadOnlyList<MatrixStatus> Legend { get; } = Enum.GetValues<MatrixStatus>();

    /// <summary>The status of <paramref name="row"/> (null: no row on the date) at <paramref name="now"/>.</summary>
    public static MatrixStatus? StatusOf(FactRow? row, EvaluationClosing closing, Instant now)
    {
        ArgumentNullException.ThrowIfNull(closing);
        if (row is null || !MetricSets.InE(row))
        {
            return MatrixStatus.NotInForce;
        }

        if (!MetricSets.InR(row))
        {
            return MatrixStatus.Exempt;
        }

        if (!MetricSets.InProg(row))
        {
            return row.DayKind switch
            {
                DayKind.Holiday => MatrixStatus.Holiday,
                DayKind.RestDay or DayKind.NonWorkingDay => MatrixStatus.Rest,
                _ => MatrixStatus.NoSchedule,
            };
        }

        return MetricSets.HasPunchInForce(row) switch
        {
            true when row.IsIncomplete || MetricSets.InOrph(row) == true => MatrixStatus.Incomplete,
            true when row.IsProvisional || row.PunchUnderReviewCount > 0 => MatrixStatus.UnderReview,
            true when row.WorkMode == WorkMode.Remote => MatrixStatus.Remote,
            true => MatrixStatus.Attended,
            false => closing.IsClosed(row, now) ? MatrixStatus.WithoutRecord : MatrixStatus.Pending,
            null => null,
        };
    }

    /// <summary>The cells of one worker, one for each date of <paramref name="dates"/>, from the rows of that worker the caller sees.</summary>
    /// <exception cref="ArgumentException">The rows are of more than one worker.</exception>
    public static IReadOnlyList<MatrixCell> Cells(IReadOnlyList<FactRow> rows, DateInterval dates, EvaluationClosing closing, Instant now)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(dates);
        ArgumentNullException.ThrowIfNull(closing);
        if (rows.Select(static row => row.Employee).Distinct().Skip(1).Any())
        {
            throw new ArgumentException("The cells of the matrix are of one worker.", nameof(rows));
        }

        var byDate = rows.ToDictionary(static row => row.Date);
        return
        [
            .. dates.Select(date => byDate.GetValueOrDefault(date) is { } row
                ? new MatrixCell(
                    date,
                    StatusOf(row, closing, now),
                    MetricSets.InTrab(row),
                    MetricSets.IsProvisional(row),
                    row.IsCorrected,
                    row.IsDisputed,
                    row.NoAgreement)
                : new MatrixCell(date, MatrixStatus.NotInForce, false, false, false, false, null)),
        ];
    }

    /// <summary>How many cells of each status, in the order of the legend, without the ones that do not appear (04 REP-004 "días por categoría").</summary>
    public static IReadOnlyList<(MatrixStatus Status, int Days)> Counts(IEnumerable<MatrixCell> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var counts = cells.Where(static cell => cell.Status is not null).CountBy(static cell => cell.Status!.Value).ToDictionary();
        return [.. Legend.Where(counts.ContainsKey).Select(status => (status, counts[status]))];
    }

    /// <summary>The totals of each date of <paramref name="dates"/> over <paramref name="rows"/>, every worker of the report.</summary>
    public static IReadOnlyList<MatrixColumn> Columns(IEnumerable<FactRow> rows, DateInterval dates, EvaluationClosing closing, Instant now)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(dates);
        ArgumentNullException.ThrowIfNull(closing);
        var byDate = rows.ToLookup(static row => row.Date);
        return
        [
            .. dates.Select(date =>
            {
                var statuses = byDate[date].Select(row => StatusOf(row, closing, now)).ToList();
                return new MatrixColumn(
                    date,
                    byDate[date].Count(MetricSets.InProg),
                    statuses.Count(static status => status is MatrixStatus.Attended or MatrixStatus.Incomplete or MatrixStatus.UnderReview or MatrixStatus.Remote),
                    statuses.Count(static status => status == MatrixStatus.WithoutRecord));
            }),
        ];
    }
}
