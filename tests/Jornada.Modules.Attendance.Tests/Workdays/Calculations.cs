using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>Days and values for the tests of the calculation of the workdays (BLK-F1-016).</summary>
internal static class Calculations
{
    /// <summary>The version of the template the days with a shift carry.</summary>
    public static readonly Guid VersionId = new("6f1d2c3b-4a59-4e6f-8a7b-9c0d1e2f3a4b");

    /// <summary>The version of the agreement of register the worker of the tests accepted long before their punches.</summary>
    public static readonly Guid AgreementVersionId = new("2a3b4c5d-6e7f-4801-9a2b-3c4d5e6f7a8b");

    /// <summary>The acceptance of <see cref="AgreementVersionId"/> on 1 January 2020, before every punch of the tests.</summary>
    public static readonly AgreementAcceptanceHistory Agreed = new([new AcceptedAgreementVersion(AgreementVersionId, 1, Instant.FromUtc(2020, 1, 1, 0, 0))]);

    /// <summary>
    /// The values of the catalogue in 2027 (02 §4, 03 §12.3): night from 20:00 to 06:00, 3.5 h for a mixed workday, 8, 7 and 7.5 h a day, 6 h under 16, and
    /// the policies of the catalogue. In production they come from the legal set and the policies in force.
    /// </summary>
    public static readonly WorkdayRuleSet RuleSet = new(
        Rules,
        WorkedTimeRules.Defaults,
        new NightWindow(new LocalTime(20, 0), new LocalTime(6, 0)),
        Duration.FromMinutes(210),
        Duration.FromHours(8),
        Duration.FromHours(7),
        Duration.FromMinutes(450),
        Duration.FromHours(6),
        CompanyDailyMax: null);

    /// <summary>A working day of a zone, on site, with an agreement, without exemption or breaks; with the version of the template if it has a shift.</summary>
    public static WorkdayDay Plain(LocalDate date, DateTimeZone zone, ScheduledHours? shift = null) => new(
        date,
        zone,
        shift,
        PlannedBreaks: [],
        DayKind.Workday,
        IsHoliday: false,
        DesignatedToWork: false,
        shift is null ? null : VersionId,
        DayMode.OnSite,
        UnderSixteen: false,
        UnderEighteen: false,
        Exempt: false,
        Agreed,
        PreauthorizedOvertime: []);

    /// <summary>The days of Mexico City from the day before <paramref name="first"/> to the day after <paramref name="last"/>, with the shifts given.</summary>
    public static List<WorkdayDay> Week(string first, string last, params (string Date, ScheduledHours Shift)[] shifts)
    {
        var byDate = shifts.ToDictionary(static shift => Day(shift.Date), static shift => shift.Shift);
        var days = new List<WorkdayDay>();
        for (var date = Day(first).PlusDays(-1); date <= Day(last).PlusDays(1); date = date.PlusDays(1))
        {
            days.Add(Plain(date, Punches.MexicoCity, byDate.GetValueOrDefault(date)));
        }

        return days;
    }

    /// <summary>The workdays of the punches with the values of the catalogue.</summary>
    public static IReadOnlyList<WorkdayResult> Calculate(IReadOnlyList<WorkdayDay> days, Instant asOf, params WorkdayPunch[] punches) =>
        Calculate(days, asOf, RuleSet, punches);

    /// <summary>The workdays of the punches with the values given.</summary>
    public static IReadOnlyList<WorkdayResult> Calculate(IReadOnlyList<WorkdayDay> days, Instant asOf, WorkdayRuleSet ruleSet, params WorkdayPunch[] punches) =>
        WorkdayCalculator.Calculate(new WorkdayInputs(punches, days, asOf), ruleSet);
}
