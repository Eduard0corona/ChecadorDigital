using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>The status of a punch (06 <c>PunchStatus</c>, RN-180). It starts <c>Valid</c> or <c>UnderReview</c> (RN-144); only a correction invalidates it.</summary>
internal enum PunchStatus
{
    /// <summary>Counts in the calculations.</summary>
    Valid,

    /// <summary>"En revisión": counts provisionally, with an indicator, until someone resolves it (D18, RN-030).</summary>
    UnderReview,

    /// <summary>Terminal: a correction invalidated it (RN-164).</summary>
    Invalidated,
}

/// <summary>
/// Why an attributable attempt is not recorded as a punch (06 ENT-PunchAttempt <c>Reason</c>; the attributable <c>Reject</c> of RN-143). It is kept as a
/// <c>PunchAttempt</c>, never discarded.
/// </summary>
internal enum AttemptReason
{
    /// <summary>The employment of the worker was not in force at the trusted time (RF-MAR-001 CA3).</summary>
    InactiveEmployment,

    /// <summary>The QR of the kiosk had a false signature.</summary>
    QrSignatureInvalid,

    /// <summary>The phone of the worker was revoked before the capture.</summary>
    DeviceRevokedBeforeCapture,

    /// <summary>The kiosk was revoked before the capture.</summary>
    KioskRevokedBeforeCapture,

    /// <summary>The rule of the worker does not allow the channel in the work mode of the day (RN-141).</summary>
    ChannelNotAllowed,
}

/// <summary>The values of the policies of the worker that decide the status of a punch (03 §12.3, RN-144).</summary>
/// <param name="ReviewMinSeverity"><c>P.Verification.review_min_severity</c> (<c>Medium</c> by default): a signal of this severity or more sends the punch to review.</param>
/// <param name="RiskScoreThreshold"><c>P.Verification.risk_score_threshold</c> (50 by default): a score of this or more sends the punch to review.</param>
/// <param name="JustificationOnHigh">
/// Whether a <c>High</c> signal asks for a justification (RF-VER-011: "pedir justificación"). <c>SUPUESTO:</c> 03 §12.3 has no key for it yet, so the punch
/// path passes false until one exists.
/// </param>
internal sealed record ReviewThresholds(Severity ReviewMinSeverity, int RiskScoreThreshold, bool JustificationOnHigh);

/// <summary>What the punch path does with a punch (RN-144).</summary>
internal abstract record PunchDecision
{
    private PunchDecision()
    {
    }

    /// <summary>No punch: an attributable attempt with its reason.</summary>
    /// <param name="Reason">Why.</param>
    internal sealed record Attempt(AttemptReason Reason) : PunchDecision;

    /// <summary>A punch with its initial status.</summary>
    /// <param name="Status"><c>Valid</c> or <c>UnderReview</c>.</param>
    /// <param name="JustificationRequired">A <c>High</c> signal with the policy on.</param>
    /// <param name="RiskScore">The score of its signals (RN-143).</param>
    /// <param name="MaxSeverity">The greatest severity of its signals; null without signals.</param>
    internal sealed record Record(PunchStatus Status, bool JustificationRequired, int RiskScore, Severity? MaxSeverity) : PunchDecision;
}

/// <summary>
/// RN-144 (D18): the initial status of a punch. There is no action that blocks a punch for a failed verification: a <c>Fail</c>, a high score or a serious
/// signal records it "en revisión". Only an attributable <c>Reject</c> or an employment not in force keeps it as an attempt. A punch out of sequence is
/// always "en revisión", whatever the thresholds of the tenant (RN-022: "p → UnderReview"; RF-MAR-004 CA2).
/// <c>SUPUESTO:</c> the <c>Indeterminate</c> of RN-144 is a result of a method (RN-142); RN-141 folds it into the result of the rule, which is
/// <c>Fail</c> when no other method of its group passes, so a <c>Fail</c> of the rule covers it.
/// </summary>
internal static class InitialStatus
{
    /// <summary>The decision of RN-144, in its order.</summary>
    /// <param name="reject">The attributable <c>Reject</c> of the punch, if any (a revoked device, a false QR, a channel the rule does not allow).</param>
    /// <param name="employmentInForce">Whether the employment of the worker was in force at the trusted time.</param>
    /// <param name="verification">The result of the rule (RN-141).</param>
    /// <param name="pendingOverdue">Whether the result has been <c>Pending</c> more than 24 h. An online punch is never overdue when it is recorded; RN-145 revisits it.</param>
    /// <param name="signals">The signals detected on the punch path.</param>
    /// <param name="thresholds">The values of the policies of the worker.</param>
    public static PunchDecision Decide(
        AttemptReason? reject,
        bool employmentInForce,
        VerificationOutcome verification,
        bool pendingOverdue,
        IReadOnlyCollection<RiskSignal> signals,
        ReviewThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(signals);
        ArgumentNullException.ThrowIfNull(thresholds);
        if (reject is { } reason)
        {
            return new PunchDecision.Attempt(reason);
        }

        if (!employmentInForce)
        {
            return new PunchDecision.Attempt(AttemptReason.InactiveEmployment);
        }

        var score = RiskScore.Of(signals);
        var max = RiskScore.MaxSeverity(signals);
        var review = verification == VerificationOutcome.Fail
            || signals.Any(static signal => signal.Code == RiskSignalCode.OutOfSequence)
            || (max is { } severity && severity >= thresholds.ReviewMinSeverity)
            || score >= thresholds.RiskScoreThreshold
            || (verification == VerificationOutcome.Pending && pendingOverdue);
        var justification = thresholds.JustificationOnHigh && max == Severity.High;
        return new PunchDecision.Record(review ? PunchStatus.UnderReview : PunchStatus.Valid, justification, score, max);
    }
}
