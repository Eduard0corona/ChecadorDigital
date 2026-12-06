using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The vocabularies of a punch translated between the request and the columns (<see cref="PunchVocabulary"/>), the domain (6a), the rule of verification
/// (Organization) and the integration events: each one keeps its own enumeration, and this is the one place that maps them.
/// </summary>
internal static class PunchCodes
{
    /// <summary>The type of the request or of a column (one of <see cref="PunchVocabulary.PunchTypes"/>, already validated).</summary>
    public static PunchType TypeOf(string text) => text switch
    {
        PunchVocabulary.ClockIn => PunchType.ClockIn,
        PunchVocabulary.ClockOut => PunchType.ClockOut,
        PunchVocabulary.BreakStart => PunchType.BreakStart,
        PunchVocabulary.BreakEnd => PunchType.BreakEnd,
        _ => throw new ArgumentOutOfRangeException(nameof(text), text, "A type outside the vocabulary of a punch."),
    };

    /// <summary>The type as the rule of verification names it (RF-VER-010: a variant of the methods per type).</summary>
    public static RulePunchType RuleTypeOf(PunchType type) => type switch
    {
        PunchType.ClockIn => RulePunchType.ClockIn,
        PunchType.ClockOut => RulePunchType.ClockOut,
        PunchType.BreakStart => RulePunchType.BreakStart,
        PunchType.BreakEnd => RulePunchType.BreakEnd,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "An unknown type of punch."),
    };

    /// <summary>The type on the wire of the events.</summary>
    public static PunchTypeCode CodeOf(PunchType type) => type switch
    {
        PunchType.ClockIn => PunchTypeCode.ClockIn,
        PunchType.ClockOut => PunchTypeCode.ClockOut,
        PunchType.BreakStart => PunchTypeCode.BreakStart,
        PunchType.BreakEnd => PunchTypeCode.BreakEnd,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "An unknown type of punch."),
    };

    /// <summary>The status on the wire of the events.</summary>
    public static PunchStatusCode CodeOf(PunchStatus status) => status switch
    {
        PunchStatus.Valid => PunchStatusCode.Valid,
        PunchStatus.UnderReview => PunchStatusCode.UnderReview,
        PunchStatus.Invalidated => PunchStatusCode.Invalidated,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "An unknown status of a punch."),
    };

    /// <summary>The type of break of a column (one of <see cref="PunchVocabulary.BreakTypes"/>) as the queries of other modules publish it.</summary>
    public static PunchBreakTypeCode BreakCodeOf(string text) => text switch
    {
        "Meal" => PunchBreakTypeCode.Meal,
        "Rest" => PunchBreakTypeCode.Rest,
        "Personal" => PunchBreakTypeCode.Personal,
        "Lactation" => PunchBreakTypeCode.Lactation,
        "UncountedTravel" => PunchBreakTypeCode.UncountedTravel,
        _ => throw new ArgumentOutOfRangeException(nameof(text), text, "A type of break outside the vocabulary of a punch."),
    };

    /// <summary>The reason of an attempt on the wire of the events.</summary>
    public static PunchAttemptReasonCode CodeOf(AttemptReason reason) => reason switch
    {
        AttemptReason.InactiveEmployment => PunchAttemptReasonCode.InactiveEmployment,
        AttemptReason.QrSignatureInvalid => PunchAttemptReasonCode.QrSignatureInvalid,
        AttemptReason.DeviceRevokedBeforeCapture => PunchAttemptReasonCode.DeviceRevokedBeforeCapture,
        AttemptReason.KioskRevokedBeforeCapture => PunchAttemptReasonCode.KioskRevokedBeforeCapture,
        AttemptReason.ChannelNotAllowed => PunchAttemptReasonCode.ChannelNotAllowed,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "An unknown reason of an attempt."),
    };

    /// <summary><c>review_min_severity</c> as the domain names it: the options of the key are the names of <see cref="Severity"/> (<see cref="RiskSeverities"/>).</summary>
    public static Severity SeverityOf(string option) => option switch
    {
        RiskSeverities.Info => Severity.Info,
        RiskSeverities.Low => Severity.Low,
        RiskSeverities.Medium => Severity.Medium,
        RiskSeverities.High => Severity.High,
        _ => throw new ArgumentOutOfRangeException(nameof(option), option, "A severity outside the options of review_min_severity."),
    };
}
