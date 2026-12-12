using System.Globalization;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>Punches written as local times of Mexico City, the zone of the common assumptions of 03 §15, for the tests of the engine.</summary>
internal static class Punches
{
    private static readonly LocalDateTimePattern Local = LocalDateTimePattern.Create("uuuu-MM-dd'T'HH':'mm", CultureInfo.InvariantCulture);
    private static readonly LocalDateTimePattern LocalWithSeconds = LocalDateTimePattern.Create("uuuu-MM-dd'T'HH':'mm':'ss", CultureInfo.InvariantCulture);
    private static int next;

    public static readonly DateTimeZone MexicoCity = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    /// <summary><c>duplicate_window_seconds</c> of the catalogue (RN-023: 60 s). In production it comes from the policy in force.</summary>
    public static readonly Duration DuplicateWindow = Duration.FromSeconds(60);

    /// <summary>The pairing of RN-022 with the window of RN-023 of the catalogue.</summary>
    public static Pairing Pair(IEnumerable<WorkdayPunch> punches) => PunchPairing.Pair(punches, DuplicateWindow);

    /// <summary>The instant of a local time of Mexico City written as <c>2027-01-18T21:55</c>, or <c>2027-01-18T21:55:30</c> for the windows measured in seconds.</summary>
    public static Instant At(string local) =>
        MexicoCity.AtStrictly((local.Length > 16 ? LocalWithSeconds : Local).Parse(local).Value).ToInstant();

    /// <summary>A punch at a local time of Mexico City, received when it happened and with a fresh id, unless given.</summary>
    public static WorkdayPunch Punch(
        PunchTypeCode type,
        string local,
        PunchStatusCode status = PunchStatusCode.Valid,
        Instant? receivedAt = null,
        Guid? id = null,
        bool corrected = false,
        bool disputed = false,
        BreakKind breakType = BreakKind.Meal)
    {
        var at = At(local);
        return new WorkdayPunch(
            id ?? NewId(), type, at, receivedAt ?? at, status, corrected, disputed, type == PunchTypeCode.BreakStart ? breakType : null);
    }

    public static WorkdayPunch In(string local, PunchStatusCode status = PunchStatusCode.Valid) => Punch(PunchTypeCode.ClockIn, local, status);

    public static WorkdayPunch Out(string local, PunchStatusCode status = PunchStatusCode.Valid) => Punch(PunchTypeCode.ClockOut, local, status);

    public static WorkdayPunch BreakStart(string local, PunchStatusCode status = PunchStatusCode.Valid, BreakKind type = BreakKind.Meal) =>
        Punch(PunchTypeCode.BreakStart, local, status, breakType: type);

    public static WorkdayPunch BreakEnd(string local, PunchStatusCode status = PunchStatusCode.Valid) => Punch(PunchTypeCode.BreakEnd, local, status);

    /// <summary>Ids that grow with each call, so the tests that compare them read in the order they were written.</summary>
    public static Guid NewId()
    {
        var value = Interlocked.Increment(ref next);
        return new Guid(value, 0, 0, new byte[8]);
    }
}
