using System.Globalization;
using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Schedules;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Schedules;

/// <summary>
/// How <see cref="ScheduleRules.EvaluateAsync"/> reads the catalogue (RN-047, AI-01 §4 invariant 7): the days evaluated reach 60 days after the later of
/// today and the first day of the version, a period starts at every change of a value in force (including a set published later that opens inside the
/// values in force, RN-222; MAJOR of #126), and a missing value is a 400 on <c>validFrom</c>. The values are those of the seed <c>LFT-2026-05</c>.
/// </summary>
public sealed class ScheduleEvaluationTests
{
    private static readonly string[] Weekdays = ["Mon", "Tue", "Wed", "Thu", "Fri"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_047_a_version_across_the_reform_of_2027_is_evaluated_with_48_hours_and_then_with_46()
    {
        // 47 h a week: within the 48 h of 2026, over the 46 h of 2027 (art. 59, transitional of the DOF of 1-may-2026).
        var evaluation = (await ScheduleRules.EvaluateAsync(new FakeCatalog(Seed()), FortySevenHours(), new LocalDate(2026, 12, 7), new LocalDate(2026, 12, 4), Token)).Value;

        evaluation.From.ShouldBe(new LocalDate(2026, 12, 7));
        evaluation.To.ShouldBe(new LocalDate(2027, 2, 5));
        var warning = evaluation.Warnings.ShouldHaveSingleItem();
        warning.Code.ShouldBe(ScheduleWarnings.WeeklyMaxExceeded);
        warning.From.ShouldBe(new LocalDate(2027, 1, 1));
        evaluation.Figures.WeeklyScheduledMinutes.ShouldBe(47 * 60);
    }

    [Fact]
    public async Task RN_047_a_version_whose_first_day_is_past_is_evaluated_until_60_days_after_today()
    {
        var evaluation = (await ScheduleRules.EvaluateAsync(new FakeCatalog(Seed()), FortySevenHours(), new LocalDate(2026, 6, 1), new LocalDate(2026, 12, 4), Token)).Value;

        evaluation.From.ShouldBe(new LocalDate(2026, 6, 1));
        evaluation.To.ShouldBe(new LocalDate(2027, 2, 2));
        evaluation.Warnings.Select(static warning => (warning.Code, warning.From)).ShouldBe([(ScheduleWarnings.WeeklyMaxExceeded, new LocalDate(2027, 1, 1))]);

        var beforeTheReform = await ScheduleRules.EvaluateAsync(new FakeCatalog(Seed()), FortySevenHours(), new LocalDate(2026, 6, 1), new LocalDate(2026, 9, 1), Token);
        beforeTheReform.Value.To.ShouldBe(new LocalDate(2026, 10, 31));
        beforeTheReform.Value.Warnings.ShouldBeEmpty("the 46 h of 2027 start after the days evaluated");
    }

    [Fact]
    public async Task RN_222_a_set_published_later_that_opens_inside_the_values_in_force_starts_a_period_on_its_first_day()
    {
        // The seed has daily_max_hours.day = 8 open since 1970; a reform published later sets 7 from 1-mar-2027, also open. Seven and a half hours a day
        // are within the first and over the second, though no value in force ends before 2028.
        var reform = Value(LegalParameterKeys.DailyMaxHoursDay, "7", new LocalDate(2027, 3, 1), null, "REFORMA-2027");
        var catalog = new FakeCatalog([.. Seed(), reform]);
        var sevenAndAHalf = Same(Weekdays, """{"segments":[{"start":"08:00","end":"15:30"}]}""");

        var evaluation = (await ScheduleRules.EvaluateAsync(catalog, sevenAndAHalf, new LocalDate(2027, 1, 18), new LocalDate(2027, 1, 15), Token)).Value;

        evaluation.To.ShouldBe(new LocalDate(2027, 3, 19));
        evaluation.Warnings.Select(static warning => warning.Code).Distinct().ShouldBe([ScheduleWarnings.DailyMaxExceeded]);
        evaluation.Warnings.Select(static warning => warning.Day).ShouldBe(Weekdays);
        evaluation.Warnings.ShouldAllBe(warning => warning.From == new LocalDate(2027, 3, 1));

        var beforeTheReform = await ScheduleRules.EvaluateAsync(catalog, sevenAndAHalf, new LocalDate(2026, 12, 7), new LocalDate(2026, 12, 4), Token);
        beforeTheReform.Value.Warnings.ShouldBeEmpty("1-mar-2027 is after the days evaluated, which end on 5-feb-2027");
    }

    [Fact]
    public async Task A_value_missing_in_the_catalogue_is_a_400_on_valid_from_and_a_template_without_hours_reads_none()
    {
        var beforeTheCatalogue = await ScheduleRules.EvaluateAsync(new FakeCatalog(Seed()), FortySevenHours(), new LocalDate(2025, 6, 2), new LocalDate(2025, 6, 1), Token);
        beforeTheCatalogue.IsFailure.ShouldBeTrue("weekly_max_ordinary_hours starts on 1-jan-2026");
        beforeTheCatalogue.Error!.FieldErrors!.Keys.ShouldBe(["validFrom"]);

        var withoutAKey = new FakeCatalog([.. Seed().Where(static value => value.Key != LegalParameterKeys.MinBreakContinuousShiftMinutes)]);
        var missing = await ScheduleRules.EvaluateAsync(withoutAKey, FortySevenHours(), new LocalDate(2027, 1, 4), new LocalDate(2026, 12, 4), Token);
        missing.Error!.FieldErrors!.Keys.ShouldBe(["validFrom"]);

        var unscheduled = await ScheduleRules.EvaluateAsync(new FakeCatalog([]), ScheduleFigures.Unscheduled, new LocalDate(2027, 1, 4), new LocalDate(2026, 12, 4), Token);
        unscheduled.Value.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_047_a_flexible_version_is_evaluated_over_the_same_days_with_the_values_of_each_period()
    {
        // BLK-F2-003 part 3g: 47 h a week in 5 days ask 9.4 h a day (art. 61 from the first day, SUPUESTO 40) and exceed the 46 h of 2027 (art. 59).
        using var json = JsonDocument.Parse("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetWeeklyMinutes":2820,"days":["Mon","Tue","Wed","Thu","Fri"]}}""");
        var definition = ScheduleRules.Definition("Flexible", json.RootElement.Clone());

        var evaluation = (await ScheduleRules.EvaluateAsync(new FakeCatalog(Seed()), definition, new LocalDate(2026, 12, 7), new LocalDate(2026, 12, 4), Token)).Value;

        evaluation.To.ShouldBe(new LocalDate(2027, 2, 5));
        evaluation.Warnings.Select(static warning => (warning.Code, warning.From)).ShouldBe(
        [
            (ScheduleWarnings.DailyMaxExceeded, new LocalDate(2026, 12, 7)),
            (ScheduleWarnings.WeeklyMaxExceeded, new LocalDate(2027, 1, 1)),
        ]);
        evaluation.Figures.WeeklyScheduledMinutes.ShouldBe(2_820);
        evaluation.Figures.DailyScheduledMinutes.ShouldBeEmpty();
        evaluation.Figures.ScheduledWorkdayType.ShouldBe(WorkdayType.Day);

        var beforeTheCatalogue = await ScheduleRules.EvaluateAsync(new FakeCatalog(Seed()), definition, new LocalDate(2025, 6, 2), new LocalDate(2025, 6, 1), Token);
        beforeTheCatalogue.Error!.FieldErrors!.Keys.ShouldBe(["validFrom"]);
    }

    /// <summary>Monday to Friday 8 h and Saturday 7 h, day workdays: 47 h, Sunday free.</summary>
    private static ScheduleDefinition FortySevenHours() => Fixtures.Definition("{\"days\":{"
        + string.Join(',', Weekdays.Select(static day => $$"""
            "{{day}}":{"segments":[{"start":"08:00","end":"16:00"}]}
            """))
        + ""","Sat":{"segments":[{"start":"08:00","end":"15:00"}]}}}""");

    private static ScheduleDefinition Same(string[] days, string day) =>
        Fixtures.Definition("{\"days\":{" + string.Join(',', days.Select(name => $"\"{name}\":{day}")) + "}}");

    /// <summary>The values of <c>LFT-2026-05</c> that classify and validate a workday (<c>db/seed/plat/010_lft_2026_05.sql</c>).</summary>
    private static List<LegalParameterValue> Seed()
    {
        var open = new LocalDate(1970, 1, 1);
        List<LegalParameterValue> values =
        [
            Value(LegalParameterKeys.ShiftWindowNight, """{"from":"20:00","to":"06:00"}""", open),
            Value(LegalParameterKeys.MixedNightThresholdHours, "3.5", open),
            Value(LegalParameterKeys.DailyMaxHoursDay, "8", open),
            Value(LegalParameterKeys.DailyMaxHoursNight, "7", open),
            Value(LegalParameterKeys.DailyMaxHoursMixed, "7.5", open),
            Value(LegalParameterKeys.MinBreakContinuousShiftMinutes, "30", open),
            Value(LegalParameterKeys.WeeklyRestDaysPer6Worked, "1", open),
        ];
        int[] weekly = [48, 46, 44, 42];
        for (var index = 0; index < weekly.Length; index++)
        {
            values.Add(Value(
                LegalParameterKeys.WeeklyMaxOrdinaryHours,
                weekly[index].ToString(CultureInfo.InvariantCulture),
                new LocalDate(2026 + index, 1, 1),
                new LocalDate(2027 + index, 1, 1)));
        }

        values.Add(Value(LegalParameterKeys.WeeklyMaxOrdinaryHours, "40", new LocalDate(2030, 1, 1)));
        return values;
    }

    private static LegalParameterValue Value(string key, string json, LocalDate from, LocalDate? to = null, string set = "LFT-2026-05") =>
        new(Guid.CreateVersion7(), key, JsonDocument.Parse(json).RootElement.Clone(), from, to, LegalLevel.Minimum, ImprovementDirection.Lower, "LFT", set);

    /// <summary>
    /// A catalogue over <paramref name="versions"/> in the order of their publication: of two versions for the same day, the later one in the list wins,
    /// as of two published sets the one published later (RN-222).
    /// </summary>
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
