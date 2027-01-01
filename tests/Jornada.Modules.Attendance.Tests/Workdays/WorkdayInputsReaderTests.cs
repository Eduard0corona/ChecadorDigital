using System.Net;
using System.Text.Json;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The inputs of the engine read through the contracts of the other modules (BLK-F1-017 part 17a-3, <see cref="WorkdayInputsReader"/>): the days of
/// <c>d−3..d+3</c> from Scheduling, the punches of <c>d−2..d+2</c> from TimeTracking (RN-024; one more day on each side since BLK-F1-019 part 19e-3), the
/// policies and the structure of the worker from
/// Organization and the legal values of the date from the catalogue (RN-222); since part 17c-1, with the structure and the values it used; since
/// BLK-F1-020 part 20h, with the acceptances of the agreement of register of each day from Compliance (RN-168).
/// </summary>
public sealed class WorkdayInputsReaderTests
{
    // Wednesday 10 March 2027 in Mexico City (UTC−6 all year): the schedule of 09:00 to 18:00 is 15:00Z to 00:00Z, its meal of 14:00 to 15:00 is 20:00Z.
    private static readonly LocalDate Wednesday = new(2027, 3, 10);
    private static readonly EmployeeId Ana = EmployeeId.From(Guid.CreateVersion7());
    private static readonly Guid Version = Guid.CreateVersion7();
    private static readonly Guid Employer = Guid.CreateVersion7();
    private static readonly Guid FormerEmployer = Guid.CreateVersion7();
    private static readonly Guid Site = Guid.CreateVersion7();
    private static readonly Guid Department = Guid.CreateVersion7();
    private static readonly WorkdayPolicies Policies = new(
        Duration.FromMinutes(120), Duration.FromHours(3), Duration.FromHours(2), Duration.FromHours(14), Duration.FromSeconds(45), Duration.FromMinutes(5), false,
        null, Duration.FromMinutes(10), Duration.FromDays(2));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_222_the_values_are_the_policies_of_the_worker_and_the_legal_values_in_force_on_the_date()
    {
        var legal = new Catalogue();
        var read = await Reader(Scheduling.Placed(Wednesday.PlusDays(-2), Wednesday.PlusDays(2)), new TimeTracking([]), legal).ReadAsync(Ana, Wednesday, At(10, 0), Token);

        read.ShouldNotBeNull().RuleSet.ShouldBe(new WorkdayRuleSet(
            new WorkdayGroupingRules(Duration.FromMinutes(120), Duration.FromHours(3), Duration.FromHours(2), Duration.FromHours(14), Duration.FromSeconds(45)),
            new WorkedTimeRules(Duration.FromMinutes(5), EarlyArrivalCounts: false),
            new NightWindow(new LocalTime(20, 0), new LocalTime(6, 0)),
            Duration.FromMinutes(210),
            Duration.FromHours(8),
            Duration.FromHours(7),
            Duration.FromMinutes(450),
            Duration.FromHours(6),
            CompanyDailyMax: null));
        legal.Days.ShouldAllBe(day => day == Wednesday, "the values of the date of the workday, not those of its neighbours (RN-222)");
        legal.Keys.Order(StringComparer.Ordinal).ShouldBe([
            LegalParameterKeys.DailyMaxHoursDay, LegalParameterKeys.DailyMaxHoursMixed, LegalParameterKeys.DailyMaxHoursNight,
            LegalParameterKeys.MinorsUnder16DailyMaxHours, LegalParameterKeys.MixedNightThresholdHours, LegalParameterKeys.ShiftWindowNight,
        ]);
        read.Inputs.AsOf.ShouldBe(At(10, 0));
        read.Sources.Policies.ShouldBe(Policies);
        read.Sources.Legal.Select(static value => value.Key).ShouldBe([
            LegalParameterKeys.DailyMaxHoursDay, LegalParameterKeys.DailyMaxHoursMixed, LegalParameterKeys.DailyMaxHoursNight,
            LegalParameterKeys.MinorsUnder16DailyMaxHours, LegalParameterKeys.MixedNightThresholdHours, LegalParameterKeys.ShiftWindowNight,
        ]);
        read.Sources.Legal.ShouldAllBe(static value => value.ParameterSetCode == "LFT-2026-05");
    }

    [Fact]
    public async Task The_dimensions_of_the_workday_are_the_employer_the_work_site_and_the_department_in_force_on_the_date()
    {
        var read = await Reader(Scheduling.Placed(Wednesday.PlusDays(-2), Wednesday.PlusDays(2)), new TimeTracking([]), new Catalogue()).ReadAsync(Ana, Wednesday, At(10, 0), Token);

        // The relation and the adscription that end the day before do not count; the ones of the date do.
        read.ShouldNotBeNull().Placement.ShouldBe(new WorkdayPlacement(Employer, Site, Department));
    }

    [Fact]
    public async Task RN_024_the_days_go_from_d_minus_3_to_d_plus_3_with_their_schedule_and_the_punches_are_those_of_d_minus_2_to_d_plus_2()
    {
        var meal = Guid.CreateVersion7();
        var timeTracking = new TimeTracking([
            new PunchInForce(Guid.CreateVersion7(), PunchTypeCode.ClockIn, At(9, 0), At(9, 0), PunchStatusCode.Valid, false, false, null),
            new PunchInForce(meal, PunchTypeCode.BreakStart, At(14, 0), At(14, 1), PunchStatusCode.UnderReview, true, true, PunchBreakTypeCode.Meal),
        ]);

        var read = (await Reader(Scheduling.Placed(Wednesday.PlusDays(-3), Wednesday.PlusDays(3)), timeTracking, new Catalogue())
            .ReadAsync(Ana, Wednesday, At(10, 0), Token)).ShouldNotBeNull();

        timeTracking.Asked.ShouldBe([new Interval(Instant.FromUtc(2027, 3, 8, 6, 0), Instant.FromUtc(2027, 3, 13, 6, 0))]);
        read.Inputs.Days.Select(static day => day.Date).ShouldBe([.. Enumerable.Range(-3, 7).Select(offset => Wednesday.PlusDays(offset))]);
        var wednesday = read.Inputs.Days[3];
        wednesday.ShouldBe(wednesday with
        {
            Zone = DateTimeZoneProviders.Tzdb["America/Mexico_City"],
            Kind = DayKind.Workday,
            ScheduleVersionId = Version,
            WorkMode = DayMode.Remote,
            UnderSixteen = false,
            UnderEighteen = false,
            Exempt = false,
            Agreement = AgreementAcceptanceHistory.None,
        });
        wednesday.Scheduled.ShouldNotBeNull().Segments.ShouldBe([new Interval(Instant.FromUtc(2027, 3, 10, 15, 0), Instant.FromUtc(2027, 3, 11, 0, 0))]);
        wednesday.PlannedBreaks.ShouldBe([new PlannedBreak(BreakKind.Meal, Window(Wednesday), Duration.FromHours(1), false, false)]);
        wednesday.PreauthorizedOvertime.ShouldBeEmpty();
        read.Inputs.Punches.ShouldBe([
            new WorkdayPunch(timeTracking.Punches[0].PunchId, PunchTypeCode.ClockIn, At(9, 0), At(9, 0), PunchStatusCode.Valid),
            new WorkdayPunch(meal, PunchTypeCode.BreakStart, At(14, 0), At(14, 1), PunchStatusCode.UnderReview, true, true, BreakKind.Meal),
        ]);
    }

    [Fact]
    public async Task A_day_on_which_the_worker_is_not_placed_only_borders_the_others_with_the_zone_of_the_nearest_day_and_without_a_schedule()
    {
        // Hired on Wednesday in Monterrey and terminated on Thursday: Sunday, Monday, Tuesday, Friday and Saturday have no context.
        var scheduling = Scheduling.Placed(Wednesday, Wednesday.PlusDays(1), "America/Monterrey");

        var days = (await Reader(scheduling, new TimeTracking([]), new Catalogue()).ReadAsync(Ana, Wednesday, At(10, 0), Token)).ShouldNotBeNull().Inputs.Days;

        var monterrey = DateTimeZoneProviders.Tzdb["America/Monterrey"];
        foreach (var day in new[] { days[0], days[1], days[2], days[5], days[6] })
        {
            day.ShouldBe(
                new WorkdayDay(day.Date, monterrey, null, [], DayKind.NonWorkingDay, false, false, null, DayMode.OnSite, false, false, false, AgreementAcceptanceHistory.None, []),
                day.Date.ToString());
        }

        days[4].Scheduled.ShouldNotBeNull();
    }

    [Fact]
    public async Task RN_168_each_day_carries_the_acceptances_of_the_agreement_of_the_employer_in_force_on_it_read_once_per_employer()
    {
        // The worker changed employer on the Wednesday: the days before it are of the former one, whose agreement they accepted in 2026, and the Wednesday
        // and after of the new one, whose agreement they accepted on the Wednesday at 08:00. Saturday has no context: it reads nothing.
        var former = new AgreementAcceptanceHistory([new AcceptedAgreementVersion(Guid.CreateVersion7(), 1, Instant.FromUtc(2026, 6, 1, 15, 0))]);
        var current = new AgreementAcceptanceHistory([new AcceptedAgreementVersion(Guid.CreateVersion7(), 3, At(8, 0))]);
        var compliance = new Compliance { Histories = { [FormerEmployer] = former, [Employer] = current } };

        var days = (await Reader(Scheduling.Placed(Wednesday.PlusDays(-3), Wednesday.PlusDays(2)), new TimeTracking([]), new Catalogue(), compliance)
            .ReadAsync(Ana, Wednesday, At(10, 0), Token)).ShouldNotBeNull().Inputs.Days;

        days.Select(static day => day.Agreement).ShouldBe([former, former, former, current, current, current, AgreementAcceptanceHistory.None]);
        compliance.Asked.ShouldBe([(Ana, FormerEmployer), (Ana, Employer)], "once per employer, never for a day without a context");
    }

    [Fact]
    public async Task A_change_of_zone_between_two_days_narrows_the_punches_read_to_those_whose_local_date_is_d_minus_2_to_d_plus_2()
    {
        // Sunday in Tijuana (UTC−8 until 14 March) and Saturday in Cancún (UTC−5): Tijuana ends Sunday at 08:00Z, after the start of Monday in Mexico City
        // (06:00Z), and Cancún starts Saturday at 05:00Z, before the end of Friday in Mexico City (06:00Z).
        var scheduling = Scheduling.Placed(Wednesday.PlusDays(-3), Wednesday.PlusDays(3));
        scheduling.Zones[Wednesday.PlusDays(-3)] = "America/Tijuana";
        scheduling.Zones[Wednesday.PlusDays(3)] = "America/Cancun";
        var timeTracking = new TimeTracking([]);

        var read = (await Reader(scheduling, timeTracking, new Catalogue()).ReadAsync(Ana, Wednesday, At(10, 0), Token)).ShouldNotBeNull();

        timeTracking.Asked.ShouldBe([new Interval(Instant.FromUtc(2027, 3, 8, 8, 0), Instant.FromUtc(2027, 3, 13, 5, 0))]);
        read.Inputs.Days[0].Zone.ShouldBe(DateTimeZoneProviders.Tzdb["America/Tijuana"]);
    }

    [Fact]
    public async Task A_worker_who_is_not_placed_on_the_date_has_no_workday_to_calculate()
    {
        var scheduling = Scheduling.Placed(Wednesday.PlusDays(-2), Wednesday.PlusDays(2));
        var timeTracking = new TimeTracking([]);
        (await new WorkdayInputsReader(scheduling, timeTracking, new Organization(null), new Minors(), new Catalogue(), new Compliance()).ReadAsync(Ana, Wednesday, At(10, 0), Token))
            .ShouldBeNull();
        scheduling.Asked.ShouldBeEmpty("without policies nothing else is read");

        // Organization places the worker and Scheduling does not (they read at different moments): nothing to calculate either.
        (await Reader(Scheduling.Placed(Wednesday.PlusDays(1), Wednesday.PlusDays(2)), timeTracking, new Catalogue()).ReadAsync(Ana, Wednesday, At(10, 0), Token))
            .ShouldBeNull();
        timeTracking.Asked.ShouldBeEmpty();

        // Organization has policies for the date but no labour relation or no adscription in force on it: nothing to calculate either.
        var noEmployment = new Organization(Policies) { Employments = [] };
        (await new WorkdayInputsReader(Scheduling.Placed(Wednesday.PlusDays(-2), Wednesday.PlusDays(2)), timeTracking, noEmployment, new Minors(), new Catalogue(), new Compliance())
            .ReadAsync(Ana, Wednesday, At(10, 0), Token)).ShouldBeNull();
        var noAdscription = new Organization(Policies) { Adscriptions = [] };
        (await new WorkdayInputsReader(Scheduling.Placed(Wednesday.PlusDays(-2), Wednesday.PlusDays(2)), timeTracking, noAdscription, new Minors(), new Catalogue(), new Compliance())
            .ReadAsync(Ana, Wednesday, At(10, 0), Token)).ShouldBeNull();
        timeTracking.Asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_051_each_day_says_whether_the_worker_is_under_16_and_under_18_on_its_date_as_Organization_gives_their_dates()
    {
        // Turns 16 on Thursday and 18 two years later: under 16 until Wednesday, under 18 every day read.
        var minors = new Minors(new MinorWorker(Ana, Wednesday.PlusDays(1), Wednesday.PlusDays(1).PlusYears(2)));

        var days = (await Reader(Scheduling.Placed(Wednesday.PlusDays(-3), Wednesday.PlusDays(3)), new TimeTracking([]), new Catalogue(), minors: minors)
            .ReadAsync(Ana, Wednesday, At(10, 0), Token)).ShouldNotBeNull().Inputs.Days;

        minors.Asked.ShouldBe([(WorkerReach.Employee, (Guid?)Ana.Value, new DateInterval(Wednesday.PlusDays(-3), Wednesday.PlusDays(3)))]);
        days.Select(static day => day.UnderSixteen).ShouldBe([true, true, true, true, false, false, false]);
        days.ShouldAllBe(static day => day.UnderEighteen);

        // A worker of 17 is under 18 and not under 16; an adult, neither.
        var seventeen = new Minors(new MinorWorker(Ana, null, Wednesday.PlusDays(2)));
        days = (await Reader(Scheduling.Placed(Wednesday.PlusDays(-3), Wednesday.PlusDays(3)), new TimeTracking([]), new Catalogue(), minors: seventeen)
            .ReadAsync(Ana, Wednesday, At(10, 0), Token)).ShouldNotBeNull().Inputs.Days;
        days.ShouldAllBe(static day => !day.UnderSixteen);
        days.Select(static day => day.UnderEighteen).ShouldBe([true, true, true, true, true, false, false]);
        days = (await Reader(Scheduling.Placed(Wednesday.PlusDays(-3), Wednesday.PlusDays(3)), new TimeTracking([]), new Catalogue())
            .ReadAsync(Ana, Wednesday, At(10, 0), Token)).ShouldNotBeNull().Inputs.Days;
        days.ShouldAllBe(static day => !day.UnderSixteen && !day.UnderEighteen);
    }

    [Fact]
    public async Task RN_046_the_daily_limit_of_a_worker_under_16_is_minors_u16_daily_max_hours_of_the_catalogue()
    {
        // 09:00 to 18:00 without the meal is 8 h of a diurnal day: for a worker under 16, L_d = min(8 h, 6 h) and the last 2 h are over the limit.
        var timeTracking = new TimeTracking([
            new PunchInForce(Guid.CreateVersion7(), PunchTypeCode.ClockIn, At(9, 0), At(9, 0), PunchStatusCode.Valid, false, false, null),
            new PunchInForce(Guid.CreateVersion7(), PunchTypeCode.ClockOut, At(18, 0), At(18, 0), PunchStatusCode.Valid, false, false, null),
        ]);
        var minors = new Minors(new MinorWorker(Ana, Wednesday.PlusYears(1), Wednesday.PlusYears(3)));
        var read = (await Reader(Scheduling.Placed(Wednesday, Wednesday.PlusDays(2)), timeTracking, new Catalogue(), minors: minors)
            .ReadAsync(Ana, Wednesday, At(20, 0), Token)).ShouldNotBeNull();

        var workday = WorkdayCalculator.Calculate(read.Inputs, read.RuleSet).ShouldHaveSingleItem();

        read.RuleSet.MinorsUnder16DailyMax.ShouldBe(Duration.FromHours(6), "minors_u16_daily_max_hours of LFT-2026-05");
        workday.Time.Effective.ShouldBe(Duration.FromHours(8));
        workday.DailyLimit.ShouldBe(Duration.FromHours(6));
    }

    [Fact]
    public async Task A_legal_value_missing_on_the_date_stops_the_reading()
    {
        var legal = new Catalogue();
        legal.Values.Remove(LegalParameterKeys.MinorsUnder16DailyMaxHours);

        var failure = await Should.ThrowAsync<InvalidOperationException>(async () =>
            await Reader(Scheduling.Placed(Wednesday.PlusDays(-2), Wednesday.PlusDays(2)), new TimeTracking([]), legal).ReadAsync(Ana, Wednesday, At(10, 0), Token));

        failure.Message.ShouldContain(LegalParameterKeys.MinorsUnder16DailyMaxHours);
    }

    [Theory]
    [InlineData(BreakTypeCode.Meal, PunchBreakTypeCode.Meal, nameof(BreakKind.Meal))]
    [InlineData(BreakTypeCode.Rest, PunchBreakTypeCode.Rest, nameof(BreakKind.Rest))]
    [InlineData(BreakTypeCode.Personal, PunchBreakTypeCode.Personal, nameof(BreakKind.Personal))]
    [InlineData(BreakTypeCode.Lactation, PunchBreakTypeCode.Lactation, nameof(BreakKind.Lactation))]
    [InlineData(BreakTypeCode.UncountedTravel, PunchBreakTypeCode.UncountedTravel, nameof(BreakKind.UncountedTravel))]
    public async Task RN_026_each_type_of_break_of_the_schedule_and_of_a_punch_is_the_kind_of_the_same_name_in_the_engine(
        BreakTypeCode scheduled, PunchBreakTypeCode punched, string name)
    {
        var kind = Enum.Parse<BreakKind>(name);
        var scheduling = Scheduling.Placed(Wednesday.PlusDays(-2), Wednesday.PlusDays(2));
        scheduling.Break = scheduled;
        var timeTracking = new TimeTracking([new PunchInForce(Guid.CreateVersion7(), PunchTypeCode.BreakStart, At(14, 0), At(14, 0), PunchStatusCode.Valid, false, false, punched)]);

        var inputs = (await Reader(scheduling, timeTracking, new Catalogue()).ReadAsync(Ana, Wednesday, At(10, 0), Token)).ShouldNotBeNull().Inputs;

        inputs.Days[2].PlannedBreaks.Single().Type.ShouldBe(kind);
        inputs.Punches.Single().BreakType.ShouldBe(kind);
    }

    [Fact]
    public async Task RF_MAR_008_the_engine_calculates_the_workday_of_the_first_day_of_a_worker_with_what_was_read()
    {
        // Hired on Wednesday: entry at 09:00 and exit at 18:00 without punching the meal, which is deducted (RN-026). Every workday carries NoAgreement
        // until the agreements of BLK-F1-020 exist (RN-168).
        var timeTracking = new TimeTracking([
            new PunchInForce(Guid.CreateVersion7(), PunchTypeCode.ClockIn, At(9, 0), At(9, 0), PunchStatusCode.Valid, false, false, null),
            new PunchInForce(Guid.CreateVersion7(), PunchTypeCode.ClockOut, At(18, 0), At(18, 0), PunchStatusCode.Valid, false, false, null),
        ]);
        var read = (await Reader(Scheduling.Placed(Wednesday, Wednesday.PlusDays(2)), timeTracking, new Catalogue()).ReadAsync(Ana, Wednesday, At(20, 0), Token))
            .ShouldNotBeNull();

        var workday = WorkdayCalculator.Calculate(read.Inputs, read.RuleSet).ShouldHaveSingleItem();

        workday.WorkdayDate.ShouldBe(Wednesday);
        workday.ScheduleVersionId.ShouldBe(Version);
        workday.WorkdayType.ShouldBe(WorkdayType.Day);
        workday.Time.Effective.ShouldBe(Duration.FromHours(8));
        workday.DailyLimit.ShouldBe(Duration.FromHours(8));
        workday.Flags.ShouldBe(WorkdayFlags.NoAgreement);
    }

    /// <summary>An instant of Wednesday in Mexico City (UTC−6).</summary>
    private static Instant At(int hour, int minute) => Instant.FromUtc(2027, 3, 10, hour, minute) + Duration.FromHours(6);

    private static Interval Window(LocalDate date) => new(Local(date, 14), Local(date, 15));

    private static Instant Local(LocalDate date, int hour) => date.At(new LocalTime(hour, 0)).InZoneStrictly(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).ToInstant();

    /// <summary>09:00 to 18:00 with a meal of 14:00 to 15:00 that does not count, in Mexico City.</summary>
    private static ScheduledHours Hours(LocalDate date, BreakTypeCode type = BreakTypeCode.Meal) =>
        new([new Interval(Local(date, 9), Local(date, 18))], [Window(date)], [new Interval(Local(date, 9), Local(date, 14)), new Interval(Local(date, 15), Local(date, 18))], Duration.FromHours(8), false)
        {
            Breaks = [new ScheduledBreakOfDay(type, Window(date), Duration.FromHours(1), false, false)],
        };

    private static WorkdayInputsReader Reader(Scheduling scheduling, TimeTracking timeTracking, Catalogue legal, Compliance? compliance = null, Minors? minors = null) =>
        new(scheduling, timeTracking, new Organization(Policies), minors ?? new Minors(), legal, compliance ?? new Compliance());

    /// <summary>The workers under 18 of Organization: those given, for a query of one worker; it records what it was asked.</summary>
    private sealed class Minors(params MinorWorker[] minors) : IMinorWorkers
    {
        public List<(WorkerReach Level, Guid? Target, DateInterval Dates)> Asked { get; } = [];

        public ValueTask<IReadOnlyList<MinorWorker>> ListAsync(WorkerReach level, Guid? target, DateInterval dates, CancellationToken cancellationToken)
        {
            Asked.Add((level, target, dates));
            return ValueTask.FromResult<IReadOnlyList<MinorWorker>>(
                level == WorkerReach.Employee ? [.. minors.Where(minor => minor.Employee.Value == target)] : throw new NotSupportedException());
        }
    }

    /// <summary>The acceptances of the agreement of each employer given, and none for any other; it records what it was asked.</summary>
    private sealed class Compliance : IComplianceQueries
    {
        public Dictionary<Guid, AgreementAcceptanceHistory> Histories { get; } = [];

        public List<(EmployeeId Employee, Guid Employer)> Asked { get; } = [];

        public ValueTask<AgreementAcceptanceHistory> GetAgreementAcceptancesAsync(EmployeeId employee, Guid employerId, CancellationToken cancellationToken)
        {
            Asked.Add((employee, employerId));
            return ValueTask.FromResult(Histories.GetValueOrDefault(employerId, AgreementAcceptanceHistory.None));
        }

        public ValueTask<IReadOnlyDictionary<Instant, AgreementStandingAt>> GetAgreementStandingsAsync(
            EmployeeId employee, Guid employerId, IReadOnlyCollection<Instant> moments, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The calculation of a workday reads the acceptances, not the standing.");
    }

    /// <summary>The days of a worker placed from <c>First</c> to <c>Last</c>, remote, each with the schedule of 09:00 to 18:00 in its zone.</summary>
    private sealed class Scheduling(LocalDate first, LocalDate last, string zone) : ISchedulingQueries
    {
        public Dictionary<LocalDate, string> Zones { get; } = [];

        public BreakTypeCode Break { get; set; } = BreakTypeCode.Meal;

        public List<LocalDate> Asked { get; } = [];

        public static Scheduling Placed(LocalDate first, LocalDate last, string zone = "America/Mexico_City") => new(first, last, zone);

        public ValueTask<DayContext?> GetDayContextAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken)
        {
            Asked.Add(workdayDate);
            if (employee != Ana || workdayDate < first || workdayDate > last)
            {
                return ValueTask.FromResult<DayContext?>(null);
            }

            var assignment = new ScheduleAssignmentOfDay(
                Guid.CreateVersion7(), ScheduleAssignmentTarget.Employee, employee.Value, false, Guid.CreateVersion7(), Version, 1, false, "Fixed");
            return ValueTask.FromResult<DayContext?>(new DayContext(
                employee,
                workdayDate,
                new ReferenceZoneOfDay(Zones.GetValueOrDefault(workdayDate, zone), MissingTeleworkLocation: false),
                new WorkModeOfDay(DayMode.Remote, DayModeSource.Assignment, Guid.CreateVersion7(), "Remote", null, false),
                new ScheduleOfDay(DayKind.Workday, false, false, assignment, [], Hours(workdayDate, Break), null)));
        }
    }

    /// <summary>The punches in force it was given, whatever the interval; the intervals it was asked.</summary>
    private sealed class TimeTracking(IReadOnlyList<PunchInForce> punches) : ITimeTrackingQueries
    {
        public IReadOnlyList<PunchInForce> Punches => punches;

        public List<Interval> Asked { get; } = [];

        public ValueTask<IReadOnlyList<PunchInForce>> GetPunchesInForceAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken)
        {
            Asked.Add(interval);
            return ValueTask.FromResult(punches);
        }

        public ValueTask<IReadOnlyList<PunchForExport>> GetPunchesForExportAsync(
            EmployeeId employee,
            Interval interval,
            bool withCoordinates,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<LocalDate, PunchCounts>> CountPunchesByDateAsync(
            EmployeeId employee,
            IReadOnlyDictionary<LocalDate, IReadOnlyCollection<Guid>> punchesByDate,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployeePresence>> GetPresenceAsync(
            IReadOnlyCollection<EmployeeId> employees,
            LocalDate day,
            Instant asOf,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<PunchEvidence>> GetPunchEvidenceAsync(
            EmployeeId employee, IReadOnlyCollection<Guid> punchIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<DayRecord> GetDayRecordAsync(
            EmployeeId employee, LocalDate workdayDate, IReadOnlyCollection<Guid> punchIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    /// <summary>The legal values of <c>LFT-2026-05</c> the calculation reads, on any day; the keys and days it was asked.</summary>
    private sealed class Catalogue : ILegalParameters
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal)
        {
            [LegalParameterKeys.ShiftWindowNight] = """{"from":"20:00","to":"06:00"}""",
            [LegalParameterKeys.MixedNightThresholdHours] = "3.5",
            [LegalParameterKeys.DailyMaxHoursDay] = "8",
            [LegalParameterKeys.DailyMaxHoursNight] = "7",
            [LegalParameterKeys.DailyMaxHoursMixed] = "7.5",
            [LegalParameterKeys.MinorsUnder16DailyMaxHours] = "6",
        };

        public List<string> Keys { get; } = [];

        public List<LocalDate> Days { get; } = [];

        public Task<LegalParameterValue?> GetAsync(string key, LocalDate day, CancellationToken cancellationToken)
        {
            Keys.Add(key);
            Days.Add(day);
            return Task.FromResult(Values.TryGetValue(key, out var json)
                ? new LegalParameterValue(Guid.CreateVersion7(), key, JsonDocument.Parse(json).RootElement, new LocalDate(1970, 1, 1), null, LegalLevel.Fixed, ImprovementDirection.None, "LFT", "LFT-2026-05")
                : null);
        }

        public Task<LocalDate?> GetNextChangeAsync(string key, LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LegalParameterValue>> GetAllAsync(LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<WeeklyLegalValue> GetWeeklyAsync(string key, LocalDate weekStart, WeekCrossingRule rule, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<StatutoryHoliday>> GetHolidaysAsync(int year, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>
    /// The policies it was given for Ana on Wednesday, and her structure: a relation and an adscription that end the day before Wednesday and the ones in
    /// force from Wednesday on; nothing else.
    /// </summary>
    private sealed class Organization(WorkdayPolicies? policies) : IOrganizationQueries
    {
        public IReadOnlyList<EmploymentPeriod> Employments { get; init; } =
        [
            new(Guid.CreateVersion7(), FormerEmployer, new LocalDate(2020, 1, 1), Wednesday.PlusDays(-1)),
            new(Guid.CreateVersion7(), Employer, Wednesday, null),
        ];

        public IReadOnlyList<AdscriptionPeriod> Adscriptions { get; init; } =
        [
            new(Guid.CreateVersion7(), "America/Mexico_City", new LocalDate(2020, 1, 1), Wednesday, Guid.CreateVersion7()),
            new(Site, "America/Mexico_City", Wednesday, null, Department),
        ];

        public ValueTask<WorkdayPolicies?> GetWorkdayPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
            ValueTask.FromResult(employee == Ana && workdayDate == Wednesday ? policies : null);

        public ValueTask<CorrectionPolicies?> GetCorrectionPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<ApprovalPolicies?> GetApprovalPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<TimesheetPolicies?> GetTimesheetPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<DirectManagerReading> ReadDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EmployeeId?> GetDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EscalationRecipient> GetEscalationRecipientAsync(
            EmployeeId employee, LocalDate workdayDate, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<PunchContext?> GetPunchContextAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<PunchPolicies> GetTenantPunchPoliciesAsync(Instant instant, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<WorkSiteEmployers?> GetWorkSiteEmployersAsync(Guid workSite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetWorkSiteNamesAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<EmployeeId, string>> GetEmployeeDisplayNamesAsync(
            IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<bool> EmployerExistsAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<string?> GetEmployerLegalNameAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployerWorker>> ListEmployerWorkersAsync(Guid employer, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<Guid>> GetEmployersInForceAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EmployerProfile?> GetEmployerProfileAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<Guid, WorkSiteLabel>> GetWorkSiteLabelsAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployerEmployment>> ListEmployerEmploymentsAsync(
            Guid employer,
            DateInterval dates,
            EmployeeId? after,
            int limit,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> EmployeeExistsAsync(EmployeeId employee, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> DepartmentExistsAsync(Guid department, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> TeamExistsAsync(Guid team, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> PolicyGroupExistsAsync(Guid policyGroup, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<EmployeePlacements?> GetEmployeePlacementsAsync(EmployeeId employee, CancellationToken cancellationToken) =>
            ValueTask.FromResult<EmployeePlacements?>(employee == Ana ? new EmployeePlacements(employee, Employments, Adscriptions, [], [], []) : null);

        public ValueTask<IReadOnlyList<EmployeeId>> ListEmployeesInForceAsync(DateInterval dates, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<Guid?> FindAllowedIpRangeAsync(Guid workSite, LocalDate day, IPAddress address, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<GeofenceOutcome> EvaluateGeofencesAsync(
            Guid workSite, Instant at, GeofenceReading reading, int maxAccuracyM, int marginM, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<GeofenceInForce>> GetGeofencesInForceAsync(Guid workSite, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
