using NodaTime;

namespace Jornada.Modules.Reporting.Domain.Metrics;

/// <summary>MET-020: incomplete workdays over the days with punches.</summary>
/// <param name="Incomplete"><c>JI = |{IsIncomplete}|</c>, current status (a corrected one stops counting).</param>
/// <param name="DaysWithPunches"><c>DM = |{(e,d) ∈ R : vig(e,d)}|</c>, the base of MET-020, MET-043 and MET-044.</param>
/// <param name="Rate"><c>%JI = JI / DM</c>.</param>
/// <param name="Overdue"><c>JI_vencidas</c>: unavailable until the escalation of missing punches (BLK-F1-017 part 17d-3).</param>
internal sealed record IncompleteWorkdayMetrics(MetricValue Incomplete, MetricValue DaysWithPunches, MetricValue Rate, MetricValue Overdue);

/// <summary>MET-041: the punches by status, each rate over <c>NM</c>.</summary>
/// <param name="Punches"><c>NM = Σ PunchCount</c>, including the ones added by correction.</param>
/// <param name="Valid"><c>%Válidos</c>.</param>
/// <param name="UnderReview"><c>%EnRevisión</c>: current status, the backlog.</param>
/// <param name="EnteredUnderReview"><c>%IngresoRevisión</c>: initial status (RN-144), the configuration of verification.</param>
/// <param name="Invalidated"><c>%Invalidados</c>.</param>
/// <param name="ByCorrection"><c>%PorCorrección</c>.</param>
/// <param name="RejectedAttempts"><c>IntentosRechazados</c> (not punches): unavailable until <c>PunchAttemptRejectedCount</c> reaches the fact.</param>
internal sealed record PunchStatusMetrics(
    MetricValue Punches,
    MetricValue Valid,
    MetricValue UnderReview,
    MetricValue EnteredUnderReview,
    MetricValue Invalidated,
    MetricValue ByCorrection,
    MetricValue RejectedAttempts);

/// <summary>MET-044: disputes (D14, RN-162).</summary>
/// <param name="Disputed"><c>JD = |{IsDisputed}|</c>, current status.</param>
/// <param name="Rate"><c>%JD = JD / DM</c>.</param>
/// <param name="Minutes"><c>MinEnDisputa = Σ DisputedMinutes</c>, as a count of minutes.</param>
/// <param name="WithoutConsent"><c>SinConsentimiento</c>: unavailable until the corrections fact (<c>rep.CorrectionFact</c>).</param>
internal sealed record DisputeMetrics(MetricValue Disputed, MetricValue Rate, MetricValue Minutes, MetricValue WithoutConsent);

/// <summary>MET-045: the agreement of register (RN-168).</summary>
/// <param name="AcceptedRate"><c>%Convenio = |{e ∈ R(t) : Accepted}| / |R(t)|</c> at the cut <c>t</c>, over people.</param>
/// <param name="PendingReacceptance"><c>PendReaceptación</c> at the cut: tied to the previous version, not "sin convenio", but shown.</param>
/// <param name="WithoutAgreement"><c>SinConvenio = |{WithoutAgreement ∨ Declined}|</c> at the cut.</param>
/// <param name="NoAgreementWorkdayRate"><c>%JornadasSinConvenio = |{(e,d) ∈ TRAB : NoAgreement}| / |TRAB|</c> over the period.</param>
internal sealed record AgreementMetrics(MetricValue AcceptedRate, MetricValue PendingReacceptance, MetricValue WithoutAgreement, MetricValue NoAgreementWorkdayRate);

/// <summary>The quality and defensibility of the register of a period and scope (04 §3.7, REP-019 in part), version <see cref="MetricVersion.Current"/>.</summary>
/// <param name="Incomplete">MET-020.</param>
/// <param name="PunchStatuses">MET-041.</param>
/// <param name="CorrectedWorkdayRate">MET-043 <c>%JornadasCorregidas = |{IsCorrected}| / DM</c>; the counts by status need the corrections fact.</param>
/// <param name="Disputes">MET-044.</param>
/// <param name="Agreement">MET-045.</param>
internal sealed record RecordQualitySummary(
    IncompleteWorkdayMetrics Incomplete, PunchStatusMetrics PunchStatuses, MetricValue CorrectedWorkdayRate, DisputeMetrics Disputes, AgreementMetrics Agreement);

/// <summary>
/// The family of compliance and quality of the register (04 §3.7) in its part that the daily fact can carry: MET-020, MET-041, MET-043 (only
/// <c>%JornadasCorregidas</c>), MET-044 and MET-045. MET-042, MET-046…049 need facts of other blocks.
/// </summary>
/// <remarks>
/// SUPUESTO: every sum and count is over <c>R</c> (04 does not name the set of MET-041; without exemptions <c>R = E</c>, S4). A rate over <c>DM</c> is
/// unavailable when some row of <c>R</c> cannot say whether it has punches in force (S2).
/// </remarks>
internal static class RecordQualityMetrics
{
    /// <summary>The quality of the register of <paramref name="rows"/>.</summary>
    /// <param name="rows">The rows of the period and scope.</param>
    /// <param name="cut">
    /// The date of the cut of MET-045 (<c>t</c>): the last date of the period, or today for a period in progress; null for a period that has not started,
    /// which has no cut: MET-045 at the cut is then unavailable, never 0 (04 §1).
    /// </param>
    public static RecordQualitySummary Calculate(IEnumerable<FactRow> rows, LocalDate? cut)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var subject = rows.Where(MetricSets.InR).ToList();
        int? daysWithPunches = subject.Exists(static row => MetricSets.HasPunchInForce(row) is null)
            ? null
            : subject.Count(static row => MetricSets.HasPunchInForce(row) == true);

        var incomplete = subject.FindAll(static row => row.IsIncomplete);
        var corrected = subject.FindAll(static row => row.IsCorrected);
        var disputed = subject.FindAll(static row => row.IsDisputed);
        var (disputedProvisional, disputedDisputed) = MetricSets.FlagsOf(disputed);

        return new RecordQualitySummary(
            new IncompleteWorkdayMetrics(
                MetricSets.CountOf(incomplete),
                daysWithPunches is { } days ? MetricValue.Count(days) : MetricValue.Unavailable,
                RateOverDays(incomplete, daysWithPunches),
                MetricValue.Unavailable),
            PunchStatuses(subject),
            RateOverDays(corrected, daysWithPunches),
            new DisputeMetrics(
                MetricSets.CountOf(disputed),
                RateOverDays(disputed, daysWithPunches),
                MetricValue.Count(disputed.Sum(static row => (long)row.DisputedMinutes), disputedProvisional, disputedDisputed),
                MetricValue.Unavailable),
            Agreement(subject, cut));
    }

    // The numerator within its base: a date whose only punch was invalidated by a correction can keep a flag without a punch in force (TST-099), and a rate
    // over DM never counts what DM does not (BLK-F1-032 part 32d-2).
    private static MetricValue RateOverDays(List<FactRow> counted, int? daysWithPunches) =>
        daysWithPunches is { } days
            ? MetricSets.RateOf(counted.FindAll(static row => MetricSets.HasPunchInForce(row) == true), days)
            : MetricValue.Unavailable;

    private static PunchStatusMetrics PunchStatuses(List<FactRow> subject)
    {
        if (subject.Exists(static row => row.PunchCount is null || row.PunchValidCount is null || row.PunchUnderReviewCount is null
            || row.PunchInitialUnderReviewCount is null || row.PunchInvalidatedCount is null || row.PunchByCorrectionCount is null))
        {
            var none = MetricValue.Unavailable;
            return new PunchStatusMetrics(none, none, none, none, none, none, none);
        }

        var (provisional, disputed) = MetricSets.FlagsOf(subject);
        var punches = subject.Sum(static row => (long)row.PunchCount!.Value);
        MetricValue Share(Func<FactRow, int?> count) => MetricValue.Rate(subject.Sum(row => (long)count(row)!.Value), punches, provisional, disputed);

        return new PunchStatusMetrics(
            MetricValue.Count(punches, provisional, disputed),
            Share(static row => row.PunchValidCount),
            Share(static row => row.PunchUnderReviewCount),
            Share(static row => row.PunchInitialUnderReviewCount),
            Share(static row => row.PunchInvalidatedCount),
            Share(static row => row.PunchByCorrectionCount),
            MetricValue.Unavailable);
    }

    private static AgreementMetrics Agreement(List<FactRow> subject, LocalDate? cut)
    {
        var worked = subject.FindAll(MetricSets.InTrab);
        var workdayRate = worked.Exists(static row => row.NoAgreement is null)
            ? MetricValue.Unavailable
            : MetricSets.RateOf(worked.FindAll(static row => row.NoAgreement == true), worked.Count);

        var atCut = cut is { } date ? subject.FindAll(row => row.Date == date) : null;
        if (atCut is null || atCut.Exists(static row => row.AgreementStatus is null))
        {
            var none = MetricValue.Unavailable;
            return new AgreementMetrics(none, none, none, workdayRate);
        }

        // People, not rows: the dense fact has one row per worker and date, and a worker counts once all the same.
        var people = atCut.GroupBy(static row => row.Employee).Select(static rows => rows.First()).ToList();
        var accepted = people.FindAll(static row => row.AgreementStatus == AgreementStatus.Accepted);
        var pending = people.FindAll(static row => row.AgreementStatus == AgreementStatus.PendingReacceptance);
        var without = people.FindAll(static row => row.AgreementStatus is AgreementStatus.WithoutAgreement or AgreementStatus.Declined);
        return new AgreementMetrics(MetricSets.RateOf(accepted, people.Count), MetricSets.CountOf(pending), MetricSets.CountOf(without), workdayRate);
    }
}
