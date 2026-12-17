using System.Globalization;
using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Minors;

/// <summary>
/// The rules of minors over the effective days of a worker when a change programs some of them (BLK-F2-003 part 3i; RN-047, last row; RN-051; art. 177
/// and 178): what blocks is what the change programs (the days it governs and their weeks), a day of a flexible schedule is read from the start of its band
/// up to its latest end, <c>S_d</c> of a weekly target of a worker under 16 is capped (RN-046), and the refusal names the rules and nothing of the worker.
/// </summary>
public sealed class MinorProgrammingTests
{
    private static readonly DayRules Seed = new(IsoDayOfWeek.Monday, 1, Fixtures.Night, Fixtures.MixedThreshold);

    private static readonly string[] Weekdays = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    private static readonly DateTimeZone MexicoCity = Fixtures.Zone("America/Mexico_City");

    /// <summary>Monday 4 January 2027.</summary>
    private static readonly LocalDate Monday = new(2027, 1, 4);

    private static readonly LocalDate Wednesday = new(2027, 1, 6);

    private static readonly LocalDate Saturday = new(2027, 1, 9);

    private static readonly LocalDate Sunday = new(2027, 1, 10);

    /// <summary>A worker of 17: turns 18 on 1 June 2027.</summary>
    private static readonly MinorDates Seventeen = new(null, new LocalDate(2027, 6, 1));

    /// <summary>A worker of 15: turns 16 on 1 March 2028 and 18 on 1 March 2030.</summary>
    private static readonly MinorDates Fifteen = new(new LocalDate(2028, 3, 1), new LocalDate(2030, 3, 1));

    private static readonly DaySchedule Assignment = new(
        Guid.Parse("80000000-0000-7000-8000-000000000001"),
        ScheduleAssignmentTarget.Employee,
        Guid.Parse("30000000-0000-7000-8000-000000000001"),
        false,
        Guid.Parse("90000000-0000-7000-8000-000000000001"),
        Guid.Parse("90000000-0000-7000-8000-000000000002"),
        1,
        false,
        "Fixed");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void RN_047_a_change_is_refused_for_what_it_programs_on_the_days_it_governs_and_not_for_a_finding_of_another_day()
    {
        // Monday to Saturday 08:00 to 16:00 and Sunday 09:00 to 13:00: the Sunday breaks art. 178, and so does the week of 52 h.
        var days = Week(Monday, Sunday: true);

        var sunday = MinorProgramming.Decide(Seventeen, days, Governed(Sunday), [Limits()]);
        sunday.IsBlocked.ShouldBeTrue();
        sunday.Blocking.Select(static finding => finding.Code).ShouldBe(
            [MinorScheduleRules.MinorSundayScheduled, MinorScheduleRules.MinorWeeklyOvertimeScheduled],
            "the Sunday it governs and its week");
        sunday.Warnings.ShouldBeEmpty("a rule of minors never only warns");

        // Governing only the Wednesday, the Sunday is not the change's; the week of the Wednesday is.
        MinorProgramming.Decide(Seventeen, days, Governed(Wednesday), [Limits()]).Blocking.Select(static finding => finding.Code)
            .ShouldBe([MinorScheduleRules.MinorWeeklyOvertimeScheduled]);

        // Governing a day of the next week, nothing of this week is the change's.
        MinorProgramming.Decide(Seventeen, days, Governed(Sunday.PlusDays(1)), [Limits()]).IsBlocked.ShouldBeFalse();

        // An adult is never refused.
        MinorProgramming.Decide(new MinorDates(null, null), days, Governed(Sunday), [Limits()]).IsBlocked.ShouldBeFalse();
    }

    [Fact]
    public void RN_051_a_holiday_designated_to_be_worked_programs_work_on_a_day_of_mandatory_rest_and_one_not_designated_programs_nothing()
    {
        // Wednesday 6-ene-2027 is a holiday of a calendar of the tenant for this test.
        var holiday = new DayHoliday("Calendar", "Company", null, Guid.CreateVersion7());
        var definition = Fixtures.Definition("""{"days":{"Wed":{"segments":[{"start":"08:00","end":"12:00"}]}}}""");
        var free = EffectiveDays.Resolve(Wednesday, MexicoCity, Assignment, definition, [holiday], Seed);

        free.Scheduled.ShouldBeNull("RN-041: a holiday not designated to work programs nothing");
        MinorProgramming.Programmed([free]).ShouldBeEmpty();
        MinorProgramming.Holidays([free]).ShouldBe([Wednesday]);
        MinorProgramming.Decide(Seventeen, [free], Governed(Wednesday), [Limits()]).IsBlocked.ShouldBeFalse();

        var designated = EffectiveDays.Override(free, new DayOverride(Guid.CreateVersion7(), null, Guid.CreateVersion7(), 1, "Fixed", true), Fixtures.Day("08:00", "12:00"), Seed);

        MinorProgramming.Decide(Seventeen, [designated], Governed(Wednesday), [Limits()]).Blocking.ShouldHaveSingleItem().Code
            .ShouldBe(MinorScheduleRules.MinorHolidayScheduled);
    }

    [Fact]
    public void A_day_of_a_flexible_schedule_is_read_from_the_start_of_its_band_for_S_d_with_its_breaks()
    {
        // A band from 07:00 to 10:00 and six hours a day: from 07:00 the day runs to 13:00, and may end at 16:00 entering at 10:00.
        var flexible = Flex("07:00", "10:00", "\"targetDailyMinutes\":360", "\"Mon\",\"Tue\",\"Wed\",\"Thu\",\"Fri\"");
        var day = EffectiveDays.Resolve(Wednesday, MexicoCity, Assignment with { TemplateKind = "Flexible" }, flexible, [], Seed, Limits().Schedule).Flexible.ShouldNotBeNull();

        var scheduled = MinorProgramming.Flexible(day);

        scheduled.Segments.ShouldBe([new Interval(Instant.FromUtc(2027, 1, 6, 13, 0), Instant.FromUtc(2027, 1, 6, 19, 0))]);
        scheduled.Scheduled.ShouldBe(Duration.FromHours(6));
        scheduled.LatestEnd.ShouldBe(Instant.FromUtc(2027, 1, 6, 22, 0));
        scheduled.Breaks.ShouldBe(day.Breaks);

        // For a worker under 16 six hours are the daily maximum, but six hours in a row without a rest of an hour are not (art. 177); for one of 17, nothing.
        var days = new[] { EffectiveDays.Resolve(Wednesday, MexicoCity, Assignment with { TemplateKind = "Flexible" }, flexible, [], Seed, Limits().Schedule) };
        MinorProgramming.Decide(Fifteen, days, Governed(Wednesday), [Limits()]).Blocking.Select(static finding => finding.Code)
            .ShouldBe([MinorScheduleRules.MinorPeriodWithoutRest]);
        MinorProgramming.Decide(Seventeen, days, Governed(Wednesday), [Limits()]).IsBlocked.ShouldBeFalse();
    }

    [Fact]
    public void A_day_of_a_flexible_schedule_that_may_end_on_a_sunday_programs_work_on_it_for_a_worker_under_18()
    {
        // A band on Saturday from 18:00 to 21:00 and three hours: entering at 18:00 it ends at 21:00, entering at 21:00 at midnight, and entering later is
        // not possible, so nothing reaches Sunday; with a band to 22:00 the latest end is 01:00 of Sunday.
        var early = Flex("18:00", "21:00", "\"targetDailyMinutes\":180", "\"Sat\"");
        var late = Flex("18:00", "22:00", "\"targetDailyMinutes\":180", "\"Sat\"");

        MinorProgramming.Decide(Seventeen, [Flexible(Saturday, early)], Governed(Saturday), [Limits()]).IsBlocked.ShouldBeFalse();
        var finding = MinorProgramming.Decide(Seventeen, [Flexible(Saturday, late)], Governed(Saturday), [Limits()]).Blocking.ShouldHaveSingleItem();
        (finding.Code, finding.Date).ShouldBe((MinorScheduleRules.MinorSundayScheduled, Saturday));
    }

    [Fact]
    public void RN_046_S_d_of_a_weekly_target_of_a_worker_under_16_is_at_most_minors_u16_daily_max_hours()
    {
        var weekly = Flex("07:00", "10:00", "\"targetWeeklyMinutes\":1800", "\"Mon\",\"Tue\",\"Wed\",\"Thu\",\"Fri\"");
        var schedule = Assignment with { TemplateKind = "Flexible" };

        EffectiveDays.Resolve(Wednesday, MexicoCity, schedule, weekly, [], Seed, Limits().Schedule).ProgrammedTime.ShouldBe(Duration.FromHours(8), "L_d of a day workday");
        EffectiveDays.Resolve(Wednesday, MexicoCity, schedule, weekly, [], Seed, Limits().Schedule, Duration.FromHours(6)).ProgrammedTime.ShouldBe(Duration.FromHours(6));
    }

    [Fact]
    public void The_refusal_names_each_rule_once_and_nothing_of_the_worker_or_the_days()
    {
        var days = Week(Monday, Sunday: true);
        var decision = MinorProgramming.Decide(Seventeen, days, Governed([.. days.Select(static day => day.Date)]), [Limits()]);

        var refusal = MinorChecks.Refusal(decision.Blocking);

        refusal.Code.ShouldBe("ScheduleViolatesLaw");
        refusal.Type.ShouldBe(ErrorType.BusinessRule);
        refusal.Message.ShouldBe(
            "El horario programa a un trabajador menor de edad lo que la LFT le prohíbe: trabajo en domingo (art. 178); horas extra (art. 178). No se guardó: cambia "
            + "el horario, sus fechas o a quién se asigna.");
        MinorChecks.Refusal([.. decision.Blocking.Where(static finding => finding.Code == MinorScheduleRules.MinorWeeklyOvertimeScheduled), .. decision.Blocking])
            .Message.ShouldContain("horas extra (art. 178); trabajo en domingo (art. 178).", Case.Sensitive, "in the order of the findings, each once");
        Should.Throw<ArgumentOutOfRangeException>(() => MinorChecks.Refusal([new ScheduleWarning(ScheduleWarnings.WeeklyMaxExceeded, "LFT 59", null, Monday, "")]));
    }

    [Fact]
    public async Task RN_047_the_values_of_minors_start_a_period_at_every_change_of_one_of_them_within_the_days()
    {
        var catalog = new FakeCatalog([.. Catalogue(), Value(LegalParameterKeys.MinorsUnder16DailyMaxHours, "5", new LocalDate(2027, 2, 1), null, "REFORMA")]);

        var periods = (await MinorChecks.PeriodsAsync(catalog, new LocalDate(2026, 12, 28), new LocalDate(2027, 2, 14), Token)).ShouldNotBeNull();

        periods.Select(static period => period.From).ShouldBe([new LocalDate(2026, 12, 28), new LocalDate(2027, 1, 1), new LocalDate(2027, 2, 1)]);
        periods.Select(static period => period.Under16DailyMax).ShouldBe([Duration.FromHours(6), Duration.FromHours(6), Duration.FromHours(5)]);
        periods.Select(static period => period.Schedule.WeeklyMax).ShouldBe([Duration.FromHours(48), Duration.FromHours(46), Duration.FromHours(46)]);
        periods.ShouldAllBe(static period => !period.OvertimeAllowed && !period.SundayHolidayWorkAllowed && period.WeekStart == IsoDayOfWeek.Monday);

        var withoutMinors = new FakeCatalog([.. Catalogue().Where(static value => value.Key != LegalParameterKeys.MinorsUnder16MinRestHours)]);
        (await MinorChecks.PeriodsAsync(withoutMinors, new LocalDate(2027, 1, 4), new LocalDate(2027, 1, 10), Token)).ShouldBeNull("a value of minors is missing");
    }

    private static HashSet<LocalDate> Governed(params LocalDate[] dates) => [.. dates];

    /// <summary>The days from Monday to the Monday after: 08:00 to 16:00 from Monday to Saturday and, with <paramref name="Sunday"/>, 09:00 to 13:00 on it.</summary>
    private static List<EffectiveDay> Week(LocalDate monday, bool Sunday)
    {
        var json = "{\"days\":{" + string.Join(',', Weekdays.Select(static day => $$"""
            "{{day}}":{"segments":[{"start":"08:00","end":"16:00"}]}
            """))
            + (Sunday ? ""","Sun":{"segments":[{"start":"09:00","end":"13:00"}]}""" : "") + "}}";
        var definition = Fixtures.Definition(json);
        var rules = Seed with { RestDaysPerWeek = Sunday ? 0 : 1 };
        return [.. Enumerable.Range(0, 8).Select(offset => EffectiveDays.Resolve(monday.PlusDays(offset), MexicoCity, Assignment, definition, [], rules))];
    }

    private static EffectiveDay Flexible(LocalDate date, FlexibleSchedule flexible) =>
        EffectiveDays.Resolve(date, MexicoCity, Assignment with { TemplateKind = "Flexible" }, flexible, [], Seed with { RestDaysPerWeek = 0 }, Limits().Schedule);

    private static FlexibleSchedule Flex(string start, string end, string target, string days) =>
        Fixtures.Flex($$"""{"bandStart":"{{start}}","bandEnd":"{{end}}",{{target}},"days":[{{days}}],"breaks":[]}""");

    /// <summary>The values of the seed <c>LFT-2026-05</c> in force on 2027, with the weekly maximum of 46 h.</summary>
    private static MinorLimits Limits() => new(
        new ScheduleLimits(Monday, Fixtures.Night, Fixtures.MixedThreshold, Duration.FromHours(8), Duration.FromHours(7), Duration.FromMinutes(450), Duration.FromHours(46), 30, 1),
        IsoDayOfWeek.Monday,
        false,
        false,
        Duration.FromHours(6),
        Duration.FromHours(3),
        Duration.FromHours(1));

    /// <summary>The values of <c>LFT-2026-05</c> that the rules of minors read (<c>db/seed/plat/010_lft_2026_05.sql</c>), with 48 h in 2026 and 46 h in 2027.</summary>
    private static List<LegalParameterValue> Catalogue()
    {
        var open = new LocalDate(1970, 1, 1);
        return
        [
            Value(LegalParameterKeys.ShiftWindowNight, """{"from":"20:00","to":"06:00"}""", open),
            Value(LegalParameterKeys.MixedNightThresholdHours, "3.5", open),
            Value(LegalParameterKeys.DailyMaxHoursDay, "8", open),
            Value(LegalParameterKeys.DailyMaxHoursNight, "7", open),
            Value(LegalParameterKeys.DailyMaxHoursMixed, "7.5", open),
            Value(LegalParameterKeys.MinBreakContinuousShiftMinutes, "30", open),
            Value(LegalParameterKeys.WeeklyRestDaysPer6Worked, "1", open),
            Value(LegalParameterKeys.WeeklyMaxOrdinaryHours, "48", new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 1)),
            Value(LegalParameterKeys.WeeklyMaxOrdinaryHours, "46", new LocalDate(2027, 1, 1), new LocalDate(2028, 1, 1)),
            Value(LegalParameterKeys.WeekStartDay, "\"Monday\"", open),
            Value(LegalParameterKeys.MinorsOvertimeAllowed, "false", open),
            Value(LegalParameterKeys.MinorsSundayHolidayWorkAllowed, "false", open),
            Value(LegalParameterKeys.MinorsUnder16DailyMaxHours, "6", open),
            Value(LegalParameterKeys.MinorsUnder16MaxPeriodHours, "3", open),
            Value(LegalParameterKeys.MinorsUnder16MinRestHours, "1", open),
        ];
    }

    private static LegalParameterValue Value(string key, string json, LocalDate from, LocalDate? to = null, string set = "LFT-2026-05") =>
        new(Guid.CreateVersion7(), key, JsonDocument.Parse(json).RootElement.Clone(), from, to, LegalLevel.Minimum, ImprovementDirection.Lower, "LFT", set);

    /// <summary>A catalogue over <paramref name="versions"/>: of two versions for the same day, the later one in the list wins (RN-222).</summary>
    private sealed class FakeCatalog(IReadOnlyList<LegalParameterValue> versions) : ILegalParameters
    {
        public Task<LegalParameterValue?> GetAsync(string key, LocalDate day, CancellationToken cancellationToken) => Task.FromResult(Find(key, day));

        public Task<LocalDate?> GetNextChangeAsync(string key, LocalDate day, CancellationToken cancellationToken)
        {
            var current = Find(key, day)?.ParameterId;
            var change = versions
                .Where(version => version.Key == key)
                .SelectMany(static version => version.ValidTo is { } end ? new[] { version.ValidFrom, end } : [version.ValidFrom])
                .Where(bound => bound > day)
                .Order()
                .Select(static bound => (LocalDate?)bound)
                .FirstOrDefault(bound => Find(key, bound!.Value)?.ParameterId != current);
            return Task.FromResult(change);
        }

        public Task<IReadOnlyList<LegalParameterValue>> GetAllAsync(LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<WeeklyLegalValue> GetWeeklyAsync(string key, LocalDate weekStart, WeekCrossingRule rule, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<StatutoryHoliday>> GetHolidaysAsync(int year, CancellationToken cancellationToken) => throw new NotSupportedException();

        private LegalParameterValue? Find(string key, LocalDate day) =>
            versions.LastOrDefault(version => version.Key == key && version.ValidFrom <= day && (version.ValidTo is not { } end || day < end));
    }
}
