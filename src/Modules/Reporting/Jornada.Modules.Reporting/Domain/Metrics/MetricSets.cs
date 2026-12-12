using NodaTime;

namespace Jornada.Modules.Reporting.Domain.Metrics;

/// <summary>
/// The base sets of 04 §3.0, one definition reused by every metric: <c>E</c>, <c>R</c>, <c>PROG</c>, <c>AUT</c>, <c>EXP</c>, <c>ATT</c>, <c>ORPH</c> and
/// <c>TRAB</c> as membership of a row (the period and the scope are the rows the caller passes, with the structure of the date of each row), and
/// <c>CERR</c> in <see cref="EvaluationClosing"/>. A membership that needs a column the row lacks is null: unknown, never false (S2).
/// </summary>
internal static class MetricSets
{
    /// <summary><c>E</c>: the labour relation is in force on the date.</summary>
    public static bool InE(FactRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.EmploymentActive;
    }

    /// <summary><c>R</c>: in <c>E</c>, subject to the register and not exempt (RN-241). Without exemptions yet, <c>R = E</c> (S4).</summary>
    public static bool InR(FactRow row) => InE(row) && row.SubjectToRegistration && !row.IsExempt;

    /// <summary>
    /// <c>PROG</c>: in <c>R</c>, with a schedule (G1) on a working day or a holiday the worker is designated to work (RN-040, 041, 044).
    /// </summary>
    /// <remarks>
    /// SUPUESTO: a row written before part 32b-3 has no <c>ScheduleKind</c>; it counts as with a schedule when <c>S_d &gt; 0</c> (RN-040: 0 when the
    /// date is not scheduled). A flexible day without minutes of its own falls out until then, which only ever drops a day that could read "Sin registro".
    /// </remarks>
    public static bool InProg(FactRow row) =>
        InR(row)
        && (row.ScheduleKind is { } kind ? kind != ScheduleKind.None : row.ScheduledMinutes > 0)
        && (row.DayKind == DayKind.Workday || (row.DayKind == DayKind.Holiday && row.DesignatedToWork));

    /// <summary>
    /// <c>AUT</c>: the authorized full-day absences. SUPUESTO (S3): empty until the absences of BLK-F2-010 reach the fact, so <c>EXP = PROG</c> and a
    /// scheduled day without punches reads "Sin registro", never "Falta".
    /// </summary>
    public static bool InAut(FactRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return false;
    }

    /// <summary><c>EXP</c> = <c>PROG \ AUT</c>: the days a presence is expected.</summary>
    public static bool InExp(FactRow row) => InProg(row) && !InAut(row);

    /// <summary>
    /// <c>vig(e,d)</c>: the date has a punch in force (<c>PunchValidCount + PunchUnderReviewCount &gt; 0</c>, RN-020, RN-030); null when the row lacks the
    /// counts and has no worked minutes.
    /// </summary>
    /// <remarks>
    /// SUPUESTO: a date with <c>W_d &gt; 0</c> has a punch in force even if its counts are missing or lag behind: a worked segment is made of punches in
    /// force (RN-022, RN-027). So <c>TRAB ∩ PROG ⊆ ATT</c> always holds and <c>TJT ≤ TA</c> (MET-058, TST-099).
    /// </remarks>
    public static bool? HasPunchInForce(FactRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.EffectiveMinutes > 0)
        {
            return true;
        }

        return row.PunchValidCount is { } valid && row.PunchUnderReviewCount is { } underReview ? valid + underReview > 0 : null;
    }

    /// <summary>
    /// <c>ATT</c>: a scheduled day with a punch in force (presence reported, A-07); it includes a day with only an orphan punch while its case stands.
    /// </summary>
    public static bool? InAtt(FactRow row) => InProg(row) ? HasPunchInForce(row) : false;

    /// <summary><c>ORPH</c>: in <c>ATT</c> without a worked segment (<c>W_d = 0</c>: only orphan punches, or segments of no length).</summary>
    public static bool? InOrph(FactRow row) => InAtt(row) is { } attended ? attended && row.EffectiveMinutes == 0 : null;

    /// <summary><c>TRAB</c>: in <c>R</c> with <c>W_d &gt; 0</c>, on any kind of day, with or without a schedule.</summary>
    public static bool InTrab(FactRow row) => InR(row) && row.EffectiveMinutes > 0;

    /// <summary>
    /// Whether the row counts in <c>n_prov</c> (04 §1.3): some workday rests on a punch "en revisión" (RN-030), or the day is an orphan whose missing punch
    /// is still open, which counts only provisionally (04 §3.0, A-07).
    /// </summary>
    public static bool IsProvisional(FactRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.IsProvisional || (row.MissingPunchOpenCount > 0 && InOrph(row) == true);
    }

    /// <summary>A count of <paramref name="rows"/> with their <c>n_prov</c> and <c>n_disp</c>.</summary>
    public static MetricValue CountOf(IReadOnlyCollection<FactRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return MetricValue.Count(rows.Count, rows.Count(IsProvisional), rows.Count(static row => row.IsDisputed));
    }

    /// <summary>The rate of <paramref name="counted"/> over <paramref name="denominator"/> worker-days, with <c>n_prov</c> and <c>n_disp</c> of the counted.</summary>
    public static MetricValue RateOf(IReadOnlyCollection<FactRow> counted, long denominator)
    {
        ArgumentNullException.ThrowIfNull(counted);
        return MetricValue.Rate(counted.Count, denominator, counted.Count(IsProvisional), counted.Count(static row => row.IsDisputed));
    }

    /// <summary>The <c>n_prov</c> and <c>n_disp</c> of <paramref name="rows"/>.</summary>
    public static (int Provisional, int Disputed) FlagsOf(IReadOnlyCollection<FactRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return (rows.Count(IsProvisional), rows.Count(static row => row.IsDisputed));
    }
}

/// <summary>
/// <c>CERR</c> (04 §1.8, §3.0): the dates whose evaluation is closed, the only ones MET-004, MET-058 and MET-059 compare.
/// </summary>
/// <remarks>
/// SUPUESTO (S5): a date <c>d</c> closes at the start of <c>d + 1</c> in its zone plus <c>open_workday_max_hours</c> plus
/// <c>absence_detection_delay_hours</c>: after every workday of <c>d</c> could have ended (RN-005) and its absence detection passed (RN-124). It closes
/// later than 04 §1.8 (<c>ExpectedEndOrdinary + delay</c>), never earlier, also for the last day of a period that just ended. Both values are policies of
/// the company (<c>Attendance</c>), never constants; with several groups in scope the caller passes the largest of each.
/// </remarks>
/// <param name="OpenWorkdayMax"><c>Attendance.open_workday_max_hours</c> (RN-005).</param>
/// <param name="AbsenceDetectionDelay"><c>Attendance.absence_detection_delay_hours</c> (RN-124).</param>
internal sealed record EvaluationClosing(Duration OpenWorkdayMax, Duration AbsenceDetectionDelay)
{
    /// <summary>The instant the evaluation of the date of <paramref name="row"/> closes.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A policy is negative.</exception>
    public Instant ClosesAt(FactRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentOutOfRangeException.ThrowIfLessThan(OpenWorkdayMax, Duration.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(AbsenceDetectionDelay, Duration.Zero);
        return row.ReferenceZone.AtStartOfDay(row.Date.PlusDays(1)).ToInstant() + OpenWorkdayMax + AbsenceDetectionDelay;
    }

    /// <summary><c>CERR</c>: whether the evaluation of the date of <paramref name="row"/> is closed at <paramref name="now"/>.</summary>
    public bool IsClosed(FactRow row, Instant now) => now >= ClosesAt(row);
}
