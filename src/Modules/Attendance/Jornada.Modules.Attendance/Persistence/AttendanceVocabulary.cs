using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// The values the columns of text of <c>att</c> admit (06 §3.7), from the enumerations of the contracts the engine already uses, so the checks of the table
/// and the code never drift apart.
/// </summary>
internal static class AttendanceVocabulary
{
    /// <summary>The longest name of an IANA zone that 06 admits (<c>ReferenceTimeZone</c> vc(64)).</summary>
    public const int TimeZoneMaxLength = 64;

    /// <summary>The longest reason of a recalculation (<c>LastRecalcReason</c> and <c>RecalcQueue.Reason</c>, vc(48)).</summary>
    public const int RecalcReasonMaxLength = 48;

    /// <summary><c>DayKind</c>: <c>Workday</c>, <c>NonWorkingDay</c>, <c>RestDay</c> and <c>Holiday</c> (RN-041).</summary>
    public static IReadOnlyList<string> DayKinds { get; } = Enum.GetNames<DayKind>();

    /// <summary><c>WorkMode</c>: <c>OnSite</c>, <c>Remote</c> and <c>Field</c> (RN-140; never hybrid).</summary>
    public static IReadOnlyList<string> WorkModes { get; } = Enum.GetNames<DayMode>();

    /// <summary><c>WorkdayType</c> and <c>ActualWorkdayType</c>: <c>Day</c>, <c>Night</c> and <c>Mixed</c> (RN-045).</summary>
    public static IReadOnlyList<string> WorkdayTypes { get; } = Enum.GetNames<WorkdayType>();

    /// <summary><c>MissingType</c>: the type of the punch that is missing (RN-025).</summary>
    public static IReadOnlyList<string> MissingTypes { get; } = Enum.GetNames<PunchTypeCode>();

    /// <summary>A missing punch that stands.</summary>
    public const string Open = "Open";

    /// <summary>A missing punch that a punch synchronized later supplied (RN-024).</summary>
    public const string ResolvedByPunch = "ResolvedByPunch";

    /// <summary>A missing punch that an accepted correction supplied.</summary>
    public const string ResolvedByCorrection = "ResolvedByCorrection";

    /// <summary><c>Status</c> of a missing punch.</summary>
    public static IReadOnlyList<string> MissingPunchStatuses { get; } = [Open, ResolvedByPunch, ResolvedByCorrection];

    /// <summary>
    /// The length of <c>Status</c>: vc(20), the length of <see cref="ResolvedByCorrection"/>, the longest of its values. 06 ENT-MissingPunch says vc(16),
    /// which does not fit one of the values it lists (<c>SUPUESTO</c> of the note, §4).
    /// </summary>
    public const int MissingPunchStatusMaxLength = 20;
}
