namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The values of the columns of the provisional <c>time.Punch</c> (06 ENT-Punch). The check constraints of the table and the validation of the request
/// come from these lists, so the database and the API accept the same values.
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

    /// <summary>RN-007: an online punch takes the time of its receipt by the server.</summary>
    public const string ServerReceipt = "ServerReceipt";

    /// <summary>RN-007: the only status of a time the server observed itself; every other one is an estimate.</summary>
    public const string ServerObserved = "ServerObserved";

    /// <summary>The maximum length of <c>CaptureTimeZone</c> (06: vc(64)).</summary>
    public const int TimeZoneMaxLength = 64;

    /// <summary>The maximum length of <c>AppVersion</c> (06: vc(32), 07 <c>appVersion</c>).</summary>
    public const int AppVersionMaxLength = 32;
}
