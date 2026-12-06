namespace Jornada.Modules.Reporting.Persistence;

/// <summary>
/// The values the columns of text of <c>rep.DailyEmployeeFact</c> admit (04 §2.2). The same names as the enumerations of Scheduling that Attendance
/// calculates with: Reporting does not consume the contracts of Scheduling (05 §3.4), so it spells them here, and an integration test compares both.
/// </summary>
internal static class ReportingVocabulary
{
    /// <summary>The longest name of an IANA zone (<c>ReferenceTimeZone</c> vc(64), as in <c>att.WorkdayRecord</c>).</summary>
    public const int TimeZoneMaxLength = 64;

    /// <summary>The longest set of rules (<c>RuleSetVersion</c> vc(32), as in <c>att.WorkdayRecord</c>).</summary>
    public const int RuleSetVersionMaxLength = 32;

    /// <summary><c>DayKind</c> (RN-041).</summary>
    public static IReadOnlyList<string> DayKinds { get; } = ["Workday", "NonWorkingDay", "RestDay", "Holiday"];

    /// <summary><c>EffectiveWorkMode</c> (RN-140, 04 §2.2: <c>OnSite</c>, <c>Remote</c> or <c>Field</c>).</summary>
    public static IReadOnlyList<string> WorkModes { get; } = ["OnSite", "Remote", "Field"];

    /// <summary><c>WorkdayType</c> and <c>ActualWorkdayType</c> (RN-045).</summary>
    public static IReadOnlyList<string> WorkdayTypes { get; } = ["Day", "Night", "Mixed"];
}
