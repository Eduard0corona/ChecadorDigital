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

    /// <summary>The signal on the wire of the events and commands: the same name of 06 §3.6.1 (the numbers are the order of its catalogue).</summary>
    public static SignalCode CodeOf(RiskSignalCode code) =>
        Enum.TryParse<SignalCode>(code.ToString(), ignoreCase: false, out var wire) && Enum.IsDefined(wire) && wire.ToString() == code.ToString()
            ? wire
            : throw new ArgumentOutOfRangeException(nameof(code), code, "A signal outside the catalogue of 06 §3.6.1.");

    /// <summary>The signal of a command of another module; null for a number outside the catalogue (a newer sender).</summary>
    public static RiskSignalCode? SignalOf(SignalCode code) =>
        Enum.IsDefined(code) && Enum.TryParse<RiskSignalCode>(code.ToString(), ignoreCase: false, out var signal) && Enum.IsDefined(signal) ? signal : null;

    /// <summary>The severity on the wire of the events and commands.</summary>
    public static SignalSeverityCode CodeOf(Severity severity) => severity switch
    {
        Severity.Info => SignalSeverityCode.Info,
        Severity.Low => SignalSeverityCode.Low,
        Severity.Medium => SignalSeverityCode.Medium,
        Severity.High => SignalSeverityCode.High,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "An unknown severity."),
    };

    /// <summary>The severity of a command of another module; null for a number outside RN-143.</summary>
    public static Severity? SeverityOf(SignalSeverityCode severity) => severity switch
    {
        SignalSeverityCode.Info => Severity.Info,
        SignalSeverityCode.Low => Severity.Low,
        SignalSeverityCode.Medium => Severity.Medium,
        SignalSeverityCode.High => Severity.High,
        _ => null,
    };

    /// <summary>The reason of a change of status on the wire of the events.</summary>
    public static PunchStatusChangeReasonCode CodeOf(PunchStatusChangeReason reason) => reason switch
    {
        PunchStatusChangeReason.ReviewValidated => PunchStatusChangeReasonCode.ReviewValidated,
        PunchStatusChangeReason.AutoRevalidated => PunchStatusChangeReasonCode.AutoRevalidated,
        PunchStatusChangeReason.ReviewReopened => PunchStatusChangeReasonCode.ReviewReopened,
        PunchStatusChangeReason.InvalidatedByCorrection => PunchStatusChangeReasonCode.InvalidatedByCorrection,
        PunchStatusChangeReason.AsyncSignalEscalation => PunchStatusChangeReasonCode.AsyncSignalEscalation,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "An unknown reason of a change of status."),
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
