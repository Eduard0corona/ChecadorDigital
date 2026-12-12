using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The values of the columns of <c>time.Punch</c> and of the tables beside it (06 §3.6). The check constraints of the tables and the validation of the
/// request come from these lists, so the database and the API accept the same values.
/// </summary>
internal static class PunchVocabulary
{
    /// <summary>06 ENT-Punch <c>PunchType</c> (07 <c>PunchType</c>).</summary>
    public static IReadOnlyList<string> PunchTypes { get; } = [ClockIn, ClockOut, BreakStart, BreakEnd];

    /// <summary>06 ENT-Punch <c>BreakType</c>, only with <c>BreakStart</c> (RN-026).</summary>
    public static IReadOnlyList<string> BreakTypes { get; } = ["Meal", "Rest", "Personal", "Lactation", "UncountedTravel"];

    public const string ClockIn = "ClockIn";

    public const string ClockOut = "ClockOut";

    public const string BreakStart = "BreakStart";

    public const string BreakEnd = "BreakEnd";

    /// <summary>The only channel of the skeleton: the web, without a signed envelope (07 §4.1, "Web").</summary>
    public const string WebChannel = "Web";

    /// <summary>
    /// 06 ENT-Punch <c>Channel</c> of the punch an accepted correction <c>AddPunch</c> created (BLK-F1-019 part 19e-2): never mistaken for an original
    /// (RF-COR-001).
    /// </summary>
    public const string CorrectionChannel = "Correction";

    /// <summary>The channels <c>time.Punch</c> holds today: the web and the corrections. The app and the kiosk come with BLK-F1-011 to BLK-F1-013.</summary>
    public static IReadOnlyList<string> Channels { get; } = [WebChannel, CorrectionChannel];

    /// <summary>RN-007: an online punch takes the time of its receipt by the server.</summary>
    public const string ServerReceipt = "ServerReceipt";

    /// <summary>RN-007: a time no clock of the server observed nor anchored; also that of a punch of a correction, which was agreed, not observed.</summary>
    public const string Unverifiable = "Unverifiable";

    /// <summary>06 ENT-Punch <c>TrustedTimeSource</c> (RN-007), as 06 lists it.</summary>
    public static IReadOnlyList<string> TrustedTimeSources { get; } = [ServerReceipt, "MonotonicEstimate", "DeviceClockCorrected", Unverifiable];

    /// <summary>RN-007: the only status of a time the server observed itself; every other one is an estimate.</summary>
    public const string ServerObserved = "ServerObserved";

    /// <summary>RN-007: an estimate without an anchor the server issued; shown as "estimada", never as certified.</summary>
    public const string UnanchoredEstimate = "UnanchoredEstimate";

    /// <summary>06 ENT-Punch <c>TimeEvidenceStatus</c> (RN-007), as 06 lists it.</summary>
    public static IReadOnlyList<string> TimeEvidenceStatuses { get; } = [ServerObserved, "AnchoredEstimate", UnanchoredEstimate];

    /// <summary>06 ENT-Punch <c>WorkMode</c>: the effective mode of the day (RN-140), never <c>Hybrid</c>.</summary>
    public static IReadOnlyList<string> WorkModes { get; } = Enum.GetNames<RuleWorkMode>();

    /// <summary>
    /// 06 ENT-Punch <c>VerificationOutcome</c>, as 06 lists it. The punch path writes <c>Pass</c>, <c>Pending</c> or <c>Fail</c> (RN-141, <see cref="VerificationOutcome"/>):
    /// the <c>Indeterminate</c> of a method reaches the rule as a <c>Fail</c>.
    /// </summary>
    public static IReadOnlyList<string> VerificationOutcomes { get; } = ["Pass", "Fail", "Indeterminate", "Pending"];

    /// <summary>06 ENT-Punch <c>InitialStatus</c> (RN-144): a punch starts valid or under review, never invalidated.</summary>
    public static IReadOnlyList<string> InitialStatuses { get; } = [nameof(PunchStatus.Valid), nameof(PunchStatus.UnderReview)];

    /// <summary>06 ENT-PunchView <c>CurrentStatus</c> (RN-180).</summary>
    public static IReadOnlyList<string> Statuses { get; } = Enum.GetNames<PunchStatus>();

    /// <summary>06 ENT-PunchAttempt <c>Reason</c>.</summary>
    public static IReadOnlyList<string> AttemptReasons { get; } = Enum.GetNames<AttemptReason>();

    /// <summary>06 ENT-RejectedSubmission <c>Reason</c>: the five of the signed channel (BLK-F1-013) and the conflict of a key (RN-023 b).</summary>
    public static IReadOnlyList<string> RejectionReasons { get; } =
        ["SignatureInvalid", "UnknownDevice", "MalformedEnvelope", "EmployeeDeviceMismatch", "KioskTokenInvalid", ClientPunchIdConflict];

    /// <summary>07 §1.3 and 06 ENT-RejectedSubmission: the key was used by another worker, device or content (RN-023 b).</summary>
    public const string ClientPunchIdConflict = "ClientPunchIdConflict";

    /// <summary>06 §1.4, block <c>[E]</c>: an authenticated person acted.</summary>
    public const string UserActor = "User";

    /// <summary>06 <c>Severity</c> (RN-143), for <c>MaxSeverity</c>.</summary>
    public static IReadOnlyList<string> Severities { get; } = Enum.GetNames<Severity>();

    /// <summary>Where the sequence of RN-022 stands (<c>time.EmployeePunchState.WorkState</c>).</summary>
    public static IReadOnlyList<string> WorkStates { get; } = Enum.GetNames<WorkState>();

    /// <summary>06 §1.4, block <c>[E]</c>: <c>ActorKind</c>.</summary>
    public static IReadOnlyList<string> ActorKinds { get; } = [UserActor, "System", "Kiosk", "Support"];

    /// <summary>The maximum length of <c>MethodResultsJson</c> (06: nvc(1000)).</summary>
    public const int MethodResultsMaxLength = 1000;

    /// <summary>The maximum length of <c>CaptureTimeZone</c> (06: vc(64)).</summary>
    public const int TimeZoneMaxLength = 64;

    /// <summary>The maximum length of <c>AppVersion</c> (06: vc(32), 07 <c>appVersion</c>).</summary>
    public const int AppVersionMaxLength = 32;
}
