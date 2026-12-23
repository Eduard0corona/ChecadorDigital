using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using Jornada.Verifier;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>A clock the tests move by hand: the pure core receives its instant, never reads a clock.</summary>
internal sealed class FakeClock(Instant start) : IClock
{
    private Instant current = start;

    public Instant GetCurrentInstant() => current;

    public void Set(Instant instant) => current = instant;

    public void Advance(Duration duration) => current += duration;
}

/// <summary>The canonical JSON of the chain as Integrity computes it: SHA-256 over the JCS of the library of <c>jornada-verify</c>.</summary>
internal sealed class JcsCanonicalJson : ICanonicalJson
{
    public byte[] Sha256(JsonObject value) => SHA256.HashData(Jcs.Canonicalize(value));

    public byte[] Canonicalize(JsonObject value) => Jcs.Canonicalize(value);
}

/// <summary>Weeks, zones, contents and settings written as text, for the tests of the weekly summary (BLK-F1-028 part 28a).</summary>
internal static class TimesheetFixtures
{
    public static readonly DateTimeZone MexicoCity = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    public static readonly DateTimeZone Tijuana = DateTimeZoneProviders.Tzdb["America/Tijuana"];

    public static readonly DateTimeZone Cancun = DateTimeZoneProviders.Tzdb["America/Cancun"];

    public static readonly EmployeeId Worker = EmployeeId.From(Guid.Parse("0193f1a0-0000-7000-8000-000000000001"));

    public static readonly ICanonicalJson Canonical = new JcsCanonicalJson();

    /// <summary>The values of the catalogue (03 §12.3): on, 24 hours and 5 natural days. In production they come from the policies in force.</summary>
    public static readonly TimesheetSettings Defaults = new(enabled: true, delayHours: 24, responseDays: 5);

    private static readonly LocalDateTimePattern Local = LocalDateTimePattern.Create("uuuu-MM-dd'T'HH':'mm", CultureInfo.InvariantCulture);

    private static readonly LocalDateTimePattern LocalMillis = LocalDateTimePattern.Create("uuuu-MM-dd'T'HH':'mm':'ss'.'fff", CultureInfo.InvariantCulture);

    public static LocalDate Date(string text) => LocalDatePattern.Iso.Parse(text).Value;

    /// <summary>A local time of a zone (<c>2027-01-18T09:00</c>, or with seconds and milliseconds) as an instant; never an ambiguous or skipped time.</summary>
    public static Instant At(string local, DateTimeZone zone) =>
        zone.AtStrictly((local.Length > 16 ? LocalMillis : Local).Parse(local).Value).ToInstant();

    public static Instant Utc(string text) => InstantPattern.ExtendedIso.Parse(text).Value;

    /// <summary>The week from Monday <paramref name="start"/> (<c>L.week_start_day</c> = Monday, the default of 01).</summary>
    public static TimesheetWeek Week(string start) => TimesheetWeek.Starting(Date(start), IsoDayOfWeek.Monday);

    /// <summary>The seven dates of <paramref name="week"/>, each with the labour relation and exemption given (by default, employed and not exempt).</summary>
    public static IReadOnlyList<TimesheetSubjectDay> Subject(TimesheetWeek week, Func<LocalDate, (bool Employed, bool Exempt)>? of = null) =>
        [.. week.Dates.Select(date => of?.Invoke(date) is { } day ? new TimesheetSubjectDay(date, day.Employed, day.Exempt) : new TimesheetSubjectDay(date, true, false))];

    /// <summary>A punch in force.</summary>
    public static TimesheetPunch Punch(string id, string type, Instant at, string status = "Valid", bool estimated = false) =>
        new(Guid.Parse(id), type, at, status, estimated);

    /// <summary>A workday of 9:00 to 18:00 in <paramref name="zone"/> on <paramref name="date"/>, with its two punches.</summary>
    public static TimesheetWorkday Workday(string date, DateTimeZone zone, string inId, string outId, params string[] flags) =>
        new(
            1,
            "Workday",
            false,
            [Punch(inId, "ClockIn", At($"{date}T09:00", zone)), Punch(outId, "ClockOut", At($"{date}T18:00", zone))],
            480,
            540,
            0,
            0,
            flags,
            []);

    /// <summary>The content of <paramref name="week"/> with the dates given; the others without a record ("Sin registro").</summary>
    public static TimesheetContent Content(TimesheetWeek week, params TimesheetDay[] days) =>
        new(Worker, week, week.Dates.Select(date => days.SingleOrDefault(day => day.Date == date) ?? new TimesheetDay(date, [], [])));

    /// <summary>A content of the week of 11 to 17 January 2027 with a workday on Monday and another on Tuesday.</summary>
    public static TimesheetContent TwoDays() =>
        Content(
            Week("2027-01-11"),
            new TimesheetDay(Date("2027-01-11"), [Workday("2027-01-11", MexicoCity, "0193f1a0-0000-7000-8000-0000000000a1", "0193f1a0-0000-7000-8000-0000000000a2")], []),
            new TimesheetDay(Date("2027-01-12"), [Workday("2027-01-12", MexicoCity, "0193f1a0-0000-7000-8000-0000000000b1", "0193f1a0-0000-7000-8000-0000000000b2")], []));

    /// <summary>A version that waits for the worker.</summary>
    public static TimesheetVersionState Pending(TimesheetWeek week, byte[] contentSha256, Instant due) => new(week, TimesheetStatus.Pending, contentSha256, due);

    /// <summary>A hash of 32 bytes, all <paramref name="value"/>.</summary>
    public static byte[] Hash(byte value) => Enumerable.Repeat(value, 32).ToArray();
}
