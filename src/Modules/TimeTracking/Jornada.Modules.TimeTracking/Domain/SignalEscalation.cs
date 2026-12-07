namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>What a signal added after the punch leaves in its view (06 ENT-PunchView) and in its status (RN-180).</summary>
/// <param name="RiskScore">The score of the punch with the signal (RN-143): the one it had plus the weight of the signal.</param>
/// <param name="MaxSeverity">The greatest severity of the punch with the signal.</param>
/// <param name="Escalated">The status it leaves (<c>UnderReview</c>) when the signal sends it to review; null when its status does not change.</param>
internal sealed record SignalAddition(int RiskScore, Severity MaxSeverity, PunchStatus? Escalated);

/// <summary>
/// A signal that an asynchronous detector adds to a punch already recorded (05 §7.1 step 9, D18): it adds its weight to the score and may send a valid punch
/// to review (<see cref="PunchStatusChangeReason.AsyncSignalEscalation"/>), but never changes the punch nor discards it.
/// </summary>
/// <remarks>
/// <para><c>SUPUESTO:</c> the signal escalates by itself, not by the signals the punch already had: a valid punch goes to review when the added signal is
/// <c>OutOfSequence</c> (RN-022: always "en revisión"), when its severity reaches <c>review_min_severity</c>, or when it weighs something and the score with
/// it reaches <c>risk_score_threshold</c> (RN-144). An <c>Info</c> signal, which weighs 0, never escalates by the score. So a punch that a reviewer
/// validated with its signals goes back to review only for a new signal that counts.</para>
/// <para>Only a valid punch changes: one "en revisión" stays there and an invalidated one is terminal (RN-180), and both still keep the signal.</para>
/// </remarks>
internal static class SignalEscalation
{
    /// <summary>
    /// Whether a detector after the punch may add <paramref name="signal"/>: a signal that 06 §3.6.1 gives to an asynchronous detector, with one of the
    /// severities the catalogue gives it (its default one, or the other one of its case).
    /// </summary>
    public static bool Accepts(RiskSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var definition = RiskSignals.Definition(signal.Code);
        return definition.Detection == SignalDetection.Async && (signal.Severity == definition.Default || signal.Severity == definition.Otherwise);
    }

    /// <summary>
    /// Whether Attendance may add <paramref name="signal"/> (05 §7.1 step 9, ADR-020): one that <see cref="Accepts"/> takes, or <c>OutOfSequence</c> with
    /// the severity of its catalogue (BLK-F1-018 part 18e). The recalculation pairs the punches in force again in the order of their time, not of their
    /// arrival (RN-022, RN-024), so a punch that was in sequence when it was recorded can be out of it once the workday is calculated: the late exit of
    /// RN-005, or a punch before it that arrived later.
    /// </summary>
    /// <remarks><c>SUPUESTO:</c> 06 §3.6.1 gives <c>OutOfSequence</c> to the punch path; Attendance, and only Attendance, also adds it after the punch.</remarks>
    public static bool AcceptsFromAttendance(RiskSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Accepts(signal) || (signal.Code == RiskSignalCode.OutOfSequence && signal.Severity == RiskSignals.Definition(signal.Code).Default);
    }

    /// <summary>What <paramref name="added"/> leaves on a punch with <paramref name="status"/>, <paramref name="riskScore"/> and <paramref name="maxSeverity"/>.</summary>
    /// <param name="status">The status in force of the punch.</param>
    /// <param name="riskScore">Its score before the signal (06 ENT-PunchView <c>RiskScore</c>).</param>
    /// <param name="maxSeverity">Its greatest severity before the signal; null when it had none.</param>
    /// <param name="added">The signal.</param>
    /// <param name="thresholds">The values of the policies of the worker (RN-144).</param>
    public static SignalAddition Of(PunchStatus status, int riskScore, Severity? maxSeverity, RiskSignal added, ReviewThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(thresholds);
        ArgumentOutOfRangeException.ThrowIfNegative(riskScore);
        var weight = RiskScore.Weight(added.Severity);
        var score = riskScore + weight;
        var max = maxSeverity is { } before && before > added.Severity ? before : added.Severity;
        var review = added.Code == RiskSignalCode.OutOfSequence
            || added.Severity >= thresholds.ReviewMinSeverity
            || (weight > 0 && score >= thresholds.RiskScoreThreshold);
        return new SignalAddition(score, max, review ? PunchStatusMachine.Next(status, PunchStatusChangeReason.AsyncSignalEscalation) : null);
    }
}
