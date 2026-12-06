using System.Net;
using System.Text.Json;
using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The recalculation of the workdays of a date (05 §11.2, RN-223; BLK-F1-017 part 17c-1) over SQL Server, with the inputs of the other modules given
/// through their contracts: the first one keeps the workday and publishes <see cref="WorkdayRecalculatedV1"/> with the commit, one with the same inputs
/// writes and publishes nothing, a change takes the next revision and a date whose worker is no longer placed on it is left without workdays; each tenant
/// recalculates only its own rows (SEC-002).
/// </summary>
public sealed class RecalculateWorkdayTests(SqlServerFixture sql)
{
    // Wednesday 10 March 2027 in Mexico City (UTC−6 all year): the schedule of 09:00 to 18:00 is 15:00Z to 00:00Z.
    private static readonly LocalDate Wednesday = new(2027, 3, 10);
    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a1"));
    private static readonly Guid Employer = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");
    private static readonly Guid Site = Guid.Parse("0199c000-0000-7000-8000-0000000000f1");
    private static readonly Guid Department = Guid.Parse("0199c000-0000-7000-8000-0000000000d1");
    private static readonly Guid Version = Guid.Parse("0199c000-0000-7000-8000-0000000000b1");
    private static readonly Guid ClockIn = Guid.Parse("0199c000-0000-7000-8000-000000000101");
    private static readonly Guid ClockOut = Guid.Parse("0199c000-0000-7000-8000-000000000102");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_223_a_date_is_written_and_published_only_when_its_workdays_change()
    {
        var world = new World();
        await using var database = await CreateAsync(world);

        // 09:00 to 18:00 without punching the meal, which is deducted (RN-026): 8 effective hours.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = At(20, 0);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));

        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        row.ShouldSatisfyAllConditions(
            () => row.Ordinal.ShouldBe(1),
            () => row.Revision.ShouldBe(1),
            () => row.LastRecalcReason.ShouldBe("PunchRecorded"),
            () => row.CalculatedAtUtc.ShouldBe(At(20, 0).ToDateTimeUtc()),
            () => (row.EmployerId, row.WorkSiteId, row.DepartmentId).ShouldBe((Employer, Site, (Guid?)Department)),
            () => row.ScheduleVersionId.ShouldBe(Version),
            () => (row.GrossMinutes, row.NonComputableBreakMinutes, row.EffectiveMinutes).ShouldBe((540, 60, 480)),
            () => (row.IsOpen, row.IsIncomplete, row.HasNoAgreement).ShouldBe((false, false, true)),
            () => row.CalendarSplitJson.ShouldBe("""[{"date":"2027-03-10","minutes":480}]"""),
            () => row.CalculationVersion.ShouldBe(1),
            () => row.RuleSetVersion.Length.ShouldBe(32));
        (await EventsAsync(database)).ShouldBe([(TestDatabase.TenantA.Value, 1, (int)WorkdayStates.NoAgreement)]);

        // The same inputs later: nothing is written (not even the instant) and nothing is published.
        world.Now = At(22, 0);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PolicyChanged")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: false));
        var same = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (same.Revision, same.LastRecalcReason, same.CalculatedAtUtc).ShouldBe((1, "PunchRecorded", At(20, 0).ToDateTimeUtc()));
        same.RowVersion.ShouldBe(row.RowVersion, "the row was not written");
        (await EventsAsync(database)).Count.ShouldBe(1);

        // A later exit changes the workday: the next revision, with its reason and its instant.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 19)];
        world.Now = At(23, 0);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected")).ShouldBe(new RecalculatedWorkday(2, 1, Changed: true));
        var changed = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (changed.Revision, changed.LastRecalcReason, changed.CalculatedAtUtc, changed.EffectiveMinutes).ShouldBe((2, "PunchCorrected", At(23, 0).ToDateTimeUtc(), 540));
        (await EventsAsync(database)).Last().ShouldBe((TestDatabase.TenantA.Value, 2, (int)WorkdayStates.NoAgreement));

        // The worker is no longer placed on the date: it is left without workdays, and the event says so with revision 0 and no flags.
        world.Placed = false;
        (await RecalculateAsync(database, TestDatabase.TenantA, "EmployeeChanged")).ShouldBe(new RecalculatedWorkday(0, 0, Changed: true));
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await EventsAsync(database)).Last().ShouldBe((TestDatabase.TenantA.Value, 0, (int)WorkdayStates.None));

        (await RecalculateAsync(database, TestDatabase.TenantA, "EmployeeChanged")).ShouldBe(new RecalculatedWorkday(0, 0, Changed: false));
        (await EventsAsync(database)).Count.ShouldBe(3);

        // Placed again: the date has workdays again, from revision 1 (no row keeps the last one).
        world.Placed = true;
        (await RecalculateAsync(database, TestDatabase.TenantA, "EmployeeChanged")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));
    }

    [Fact]
    public async Task SEC_002_the_recalculation_of_a_tenant_neither_sees_nor_touches_the_workdays_of_another()
    {
        var world = new World
        {
            Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)],
            Now = At(20, 0),
        };
        await using var database = await CreateAsync(world);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));

        // The same worker and date in another tenant: it does not see the row of the first one, so it writes its own (were it to see it, nothing would
        // change); leaving it without workdays deletes only its own.
        world.Now = At(21, 0);
        (await RecalculateAsync(database, TestDatabase.TenantB, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));
        world.Placed = false;
        (await RecalculateAsync(database, TestDatabase.TenantB, "EmployeeChanged")).ShouldBe(new RecalculatedWorkday(0, 0, Changed: true));

        (await RowsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (row.TenantId, row.Revision, row.CalculatedAtUtc).ShouldBe((TestDatabase.TenantA, 1, At(20, 0).ToDateTimeUtc()));
        (await EventsAsync(database)).ShouldBe([
            (TestDatabase.TenantA.Value, 1, (int)WorkdayStates.NoAgreement),
            (TestDatabase.TenantB.Value, 1, (int)WorkdayStates.NoAgreement),
            (TestDatabase.TenantB.Value, 0, (int)WorkdayStates.None),
        ]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Corrección")]
    [InlineData("Punch Recorded")]
    [InlineData("ThisReasonIsLongerThanTheFortyEightCharactersOfIt")]
    public async Task A_reason_that_is_not_a_code_of_its_column_is_rejected_and_nothing_is_written(string reason)
    {
        var world = new World
        {
            Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)],
            Now = At(20, 0),
        };
        await using var database = await CreateAsync(world);

        var result = await SendAsync(database, TestDatabase.TenantA, reason);

        result.IsSuccess.ShouldBeFalse();
        result.Error!.Code.ShouldBe(ErrorCodes.ValidationFailed);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await EventsAsync(database)).ShouldBeEmpty();
    }

    private Task<TestDatabase> CreateAsync(World world) => TestDatabase.CreateAsync(sql, withAttendance: true, withOutbox: true, configure: services =>
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddAttendanceModule();
        services.Replace(ServiceDescriptor.Singleton<IClock>(world));
        services.AddSingleton<ISchedulingQueries>(world);
        services.AddSingleton<ITimeTrackingQueries>(world);
        services.AddSingleton<IOrganizationQueries>(new Organization(world));
        services.AddSingleton<ILegalParameters>(new Catalogue());
    });

    private static async Task<RecalculatedWorkday> RecalculateAsync(TestDatabase database, TenantId tenant, string reason)
    {
        var result = await SendAsync(database, tenant, reason);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        return result.Value;
    }

    private static async Task<Result<RecalculatedWorkday>> SendAsync(TestDatabase database, TenantId tenant, string reason)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecalculateWorkdayCommand(Ana, Wednesday, reason), Token);
    }

    private static async Task<List<WorkdayRecord>> RowsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().WorkdayRecords.AsNoTracking().OrderBy(static row => row.Ordinal).ToListAsync(Token);
    }

    /// <summary>The tenant, the revision and the flags of each <see cref="WorkdayRecalculatedV1"/> in the outbox, in the order they were added.</summary>
    private static async Task<List<(Guid Tenant, int Revision, int Flags)>> EventsAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        var messages = await context.Messages.AsNoTracking().OrderBy(static m => m.Id).ToListAsync(Token);
        return [.. messages.Select(static message =>
        {
            message.Type.ShouldBe(nameof(WorkdayRecalculatedV1));
            using var payload = JsonDocument.Parse(message.PayloadJson);
            payload.RootElement.GetProperty("employeeId").GetGuid().ShouldBe(Ana.Value);
            payload.RootElement.GetProperty("workdayDate").GetString().ShouldBe("2027-03-10");
            return (message.TenantId, payload.RootElement.GetProperty("revision").GetInt32(), payload.RootElement.GetProperty("flags").GetInt32());
        })];
    }

    /// <summary>An instant of Wednesday in Mexico City (UTC−6).</summary>
    private static Instant At(int hour, int minute) => Instant.FromUtc(2027, 3, 10, hour, minute) + Duration.FromHours(6);

    private static PunchInForce Punch(Guid id, PunchTypeCode type, int hour) => new(id, type, At(hour, 0), At(hour, 0), PunchStatusCode.Valid, false, false, null);

    private static Instant Local(LocalDate date, int hour) => date.At(new LocalTime(hour, 0)).InZoneStrictly(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).ToInstant();

    /// <summary>
    /// What the other modules say, as the test sets it: the instant, the punches in force of Ana and whether she is placed; placed, every day has the
    /// schedule of 09:00 to 18:00 with a meal of 14:00 to 15:00 that does not count, in Mexico City. Every identifier is fixed, so the same inputs calculate
    /// the same row.
    /// </summary>
    private sealed class World : IClock, ISchedulingQueries, ITimeTrackingQueries
    {
        public Instant Now { get; set; }

        public IReadOnlyList<PunchInForce> Punches { get; set; } = [];

        public bool Placed { get; set; } = true;

        public Instant GetCurrentInstant() => Now;

        public ValueTask<DayContext?> GetDayContextAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken)
        {
            if (employee != Ana || !Placed)
            {
                return ValueTask.FromResult<DayContext?>(null);
            }

            var meal = new Interval(Local(workdayDate, 14), Local(workdayDate, 15));
            var hours = new ScheduledHours(
                [new Interval(Local(workdayDate, 9), Local(workdayDate, 18))],
                [meal],
                [new Interval(Local(workdayDate, 9), Local(workdayDate, 14)), new Interval(Local(workdayDate, 15), Local(workdayDate, 18))],
                Duration.FromHours(8),
                false)
            {
                Breaks = [new ScheduledBreakOfDay(BreakTypeCode.Meal, meal, Duration.FromHours(1), false, false)],
            };
            var assignment = new ScheduleAssignmentOfDay(Version, ScheduleAssignmentTarget.Employee, employee.Value, false, Version, Version, 1, false);
            return ValueTask.FromResult<DayContext?>(new DayContext(
                employee,
                workdayDate,
                new ReferenceZoneOfDay("America/Mexico_City", MissingTeleworkLocation: false),
                new WorkModeOfDay(DayMode.OnSite, DayModeSource.Assignment, Version, "OnSite", null, false),
                new ScheduleOfDay(DayKind.Workday, false, false, assignment, [], hours, null)));
        }

        public ValueTask<IReadOnlyList<PunchInForce>> GetPunchesInForceAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken) =>
            ValueTask.FromResult(employee == Ana && Placed ? Punches : []);
    }

    /// <summary>The legal values of <c>LFT-2026-05</c> the calculation reads, each with a fixed identifier.</summary>
    private sealed class Catalogue : ILegalParameters
    {
        private static readonly Dictionary<string, string> Values = new(StringComparer.Ordinal)
        {
            [LegalParameterKeys.ShiftWindowNight] = """{"from":"20:00","to":"06:00"}""",
            [LegalParameterKeys.MixedNightThresholdHours] = "3.5",
            [LegalParameterKeys.DailyMaxHoursDay] = "8",
            [LegalParameterKeys.DailyMaxHoursNight] = "7",
            [LegalParameterKeys.DailyMaxHoursMixed] = "7.5",
            [LegalParameterKeys.MinorsUnder16DailyMaxHours] = "6",
        };

        public Task<LegalParameterValue?> GetAsync(string key, LocalDate day, CancellationToken cancellationToken)
        {
            var index = Values.Keys.ToList().IndexOf(key);
            return Task.FromResult(index < 0
                ? null
                : new LegalParameterValue(
                    Guid.Parse($"0199c000-0000-7000-8000-0000000002{index:D2}"), key, JsonDocument.Parse(Values[key]).RootElement, new LocalDate(1970, 1, 1), null,
                    LegalLevel.Fixed, ImprovementDirection.None, "LFT", "LFT-2026-05"));
        }

        public Task<LocalDate?> GetNextChangeAsync(string key, LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LegalParameterValue>> GetAllAsync(LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<WeeklyLegalValue> GetWeeklyAsync(string key, LocalDate weekStart, WeekCrossingRule rule, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<StatutoryHoliday>> GetHolidaysAsync(int year, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>The policies and the structure of Ana while the world says she is placed: one relation with the employer and one adscription, from 2020.</summary>
    private sealed class Organization(World world) : IOrganizationQueries
    {
        private static readonly WorkdayPolicies Policies = new(
            Duration.FromMinutes(120), Duration.FromHours(3), Duration.FromHours(2), Duration.FromHours(14), Duration.FromSeconds(45), Duration.FromMinutes(5), false);

        public ValueTask<WorkdayPolicies?> GetWorkdayPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
            ValueTask.FromResult(employee == Ana && world.Placed ? Policies : null);

        public ValueTask<EmployeePlacements?> GetEmployeePlacementsAsync(EmployeeId employee, CancellationToken cancellationToken) =>
            ValueTask.FromResult<EmployeePlacements?>(employee != Ana
                ? null
                : world.Placed
                    ? new EmployeePlacements(
                        employee,
                        [new EmploymentPeriod(Version, Employer, new LocalDate(2020, 1, 1), null)],
                        [new AdscriptionPeriod(Site, "America/Mexico_City", new LocalDate(2020, 1, 1), null, Department)],
                        [],
                        [])
                    : new EmployeePlacements(employee, [], [], [], []));

        public ValueTask<PunchContext?> GetPunchContextAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<PunchPolicies> GetTenantPunchPoliciesAsync(Instant instant, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<WorkSiteEmployers?> GetWorkSiteEmployersAsync(Guid workSite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetWorkSiteNamesAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<bool> EmployerExistsAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> EmployeeExistsAsync(EmployeeId employee, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> TeamExistsAsync(Guid team, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> PolicyGroupExistsAsync(Guid policyGroup, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<Guid?> FindAllowedIpRangeAsync(Guid workSite, LocalDate day, IPAddress address, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<GeofenceOutcome> EvaluateGeofencesAsync(
            Guid workSite, Instant at, GeofenceReading reading, int maxAccuracyM, int marginM, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<GeofenceInForce>> GetGeofencesInForceAsync(Guid workSite, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
