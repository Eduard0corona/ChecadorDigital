using System.Net;
using System.Text.Json;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// What the other modules tell Attendance about the workdays of Ana (BLK-F1-017), as a test sets it: the instant, her punches in force and whether she is
/// placed. Placed, every day has the schedule of 09:00 to 18:00 with a meal of 14:00 to 15:00 that does not count, in Mexico City, with one relation with
/// the employer and one adscription from 2020; she accepted no version of its agreement of register and has no direct manager unless the test says so
/// (BLK-F1-020 part 20h, BLK-F1-032), and she is of age (BLK-F2-003 part 3i). Every identifier is fixed, so the same inputs calculate the same row.
/// </summary>
internal sealed class WorkdayWorld : IClock, ISchedulingQueries, ITimeTrackingQueries, IComplianceQueries
{
    /// <summary>Wednesday 10 March 2027 in Mexico City (UTC−6 all year): the schedule of 09:00 to 18:00 is 15:00Z to 00:00Z.</summary>
    public static readonly LocalDate Wednesday = new(2027, 3, 10);

    public static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a1"));

    public static readonly Guid Employer = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    public static readonly Guid Site = Guid.Parse("0199c000-0000-7000-8000-0000000000f1");

    public static readonly Guid Department = Guid.Parse("0199c000-0000-7000-8000-0000000000d1");

    public static readonly Guid ScheduleVersion = Guid.Parse("0199c000-0000-7000-8000-0000000000b1");

    /// <summary>The template of the schedule of every day: an id of its own, not the one of its version or its assignment (MINOR of the review of #317).</summary>
    public static readonly Guid ScheduleTemplate = Guid.Parse("0199c000-0000-7000-8000-0000000000b2");

    /// <summary>The assignment of that template to the worker: an id of its own too.</summary>
    public static readonly Guid ScheduleAssignmentId = Guid.Parse("0199c000-0000-7000-8000-0000000000b3");

    public static readonly Guid ClockIn = Guid.Parse("0199c000-0000-7000-8000-000000000101");

    public static readonly Guid ClockOut = Guid.Parse("0199c000-0000-7000-8000-000000000102");

    public Instant Now { get; set; }

    /// <summary>Her <c>missing_punch_escalation_days</c> (RN-025): the default of 03 §12.3, 2 days, unless the test says otherwise (BLK-F1-017 part 17d-3b).</summary>
    public int EscalationDays { get; set; } = 2;

    /// <summary>Her policies on every date while she is placed.</summary>
    public WorkdayPolicies Policies => new(
        Duration.FromMinutes(120), Duration.FromHours(3), Duration.FromHours(2), Duration.FromHours(14), Duration.FromSeconds(45), Duration.FromMinutes(5), false,
        Duration.FromMinutes(7), Duration.FromMinutes(10), Duration.FromDays(EscalationDays));

    public IReadOnlyList<PunchInForce> Punches { get; set; } = [];

    public bool Placed { get; set; } = true;

    /// <summary>Her acceptances of the agreement of register of the employer (none, by default: her workdays carry <c>NoAgreement</c>).</summary>
    public AgreementAcceptanceHistory Agreement { get; set; } = AgreementAcceptanceHistory.None;

    /// <summary>Her direct managers with their validity (none, by default).</summary>
    public IReadOnlyList<ManagerPeriod> Managers { get; set; } = [];

    /// <summary>The kind of every day and whether it is a holiday and designated to work (a workday, by default).</summary>
    public (DayKind Kind, bool IsHoliday, bool DesignatedToWork) Calendar { get; set; } = (DayKind.Workday, false, false);

    /// <summary>Whether every day has the hours of 09:00 to 18:00 (by default) or none (a holiday or a rest day of the template).</summary>
    public bool WithHours { get; set; } = true;

    /// <summary>The punches of <see cref="Punches"/> that entered "en revisión", whatever they are now (none, by default; BLK-F1-032 part 32b-3).</summary>
    public IReadOnlySet<Guid> InitiallyUnderReview { get; set; } = new HashSet<Guid>();

    /// <summary>The punches of <see cref="Punches"/> that an accepted correction added (none, by default).</summary>
    public IReadOnlySet<Guid> AddedByCorrection { get; set; } = new HashSet<Guid>();

    /// <summary>Her three keys of the weekly summary (BLK-F1-028 part 28d-1): the defaults of 03 §12.3 and the window of D37, unless the test says otherwise.</summary>
    public TimesheetPolicies Timesheets { get; set; } = new(true, 24, 5, 24);

    /// <summary>The zone of her adscription (Mexico City, by default); the schedule of the days stays in Mexico City.</summary>
    public string Zone { get; set; } = "America/Mexico_City";

    /// <summary>Her hire and her termination (2020 and none, by default).</summary>
    public (LocalDate Hired, LocalDate? Terminated) Employment { get; set; } = (new LocalDate(2020, 1, 1), null);

    /// <summary>Her other labour relations, with other employers, besides <see cref="Employment"/> (none, by default; review of #501).</summary>
    public IReadOnlyList<EmploymentPeriod> OtherEmployments { get; set; } = [];

    /// <summary>The corrections of her workdays that TimeTracking answers for a date (none, by default).</summary>
    public IReadOnlyList<CorrectionOfDay> Corrections { get; set; } = [];

    /// <summary>The <c>week_start_day</c> of the catalogue in force on a date (<c>"Monday"</c> on every date, unless the test says otherwise; RN-006).</summary>
    public Func<LocalDate, string> WeekStartDayOn { get; set; } = static _ => "Monday";

    /// <summary>Runs each time the placements of Ana are read, before they are returned (BLK-F1-028 part 28d-2: a writer meets the end of a term).</summary>
    public Func<Task>? WhilePlacing { get; set; }

    /// <summary>Runs each time the record of a date is read (<see cref="GetDayRecordAsync"/>), before it is returned.</summary>
    public Func<Task>? WhileReadingDay { get; set; }

    /// <summary>Runs each time the punches of a date are read, before they are returned: a test makes the reading fail or changes the queue meanwhile.</summary>
    public Func<Task>? WhileReading { get; set; }

    /// <summary>An instant of Wednesday in Mexico City (UTC−6).</summary>
    public static Instant At(int hour, int minute) => Instant.FromUtc(2027, 3, 10, hour, minute) + Duration.FromHours(6);

    /// <summary>A valid punch of Wednesday at the hour given, received at the same instant.</summary>
    public static PunchInForce Punch(Guid id, PunchTypeCode type, int hour) => new(id, type, At(hour, 0), At(hour, 0), PunchStatusCode.Valid, false, false, null);

    /// <summary>
    /// Gives the services the world as both clocks (<see cref="IClock"/> and the <see cref="TimeProvider"/> the outbox claims its messages with) and the
    /// six contracts the recalculation reads, and refuses what the issuing of the weekly summary takes from Platform and Integrity unless the test gave it.
    /// </summary>
    public void Register(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IClock>(this));
        services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new Time(this)));
        services.AddSingleton<ISchedulingQueries>(this);
        services.AddSingleton<ITimeTrackingQueries>(this);
        services.AddSingleton<IOrganizationQueries>(new Organization(this));
        services.AddSingleton<IMinorWorkers>(new Adults());
        services.AddSingleton<ILegalParameters>(new Catalogue(this));
        services.AddSingleton<IComplianceQueries>(this);
        services.AddUnusedTimesheetIssuingServices();
    }

    public Instant GetCurrentInstant() => Now;

    public ValueTask<AgreementAcceptanceHistory> GetAgreementAcceptancesAsync(EmployeeId employee, Guid employerId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(employee == Ana && employerId == Employer ? Agreement : AgreementAcceptanceHistory.None);

    /// <summary>
    /// Her standing just before each moment, from <see cref="Agreement"/>: the last version she accepted before it, or none. The world publishes no newer
    /// version and records no refusal, so it is never <see cref="AgreementStatus.PendingReacceptance"/> nor <see cref="AgreementStatus.Declined"/>.
    /// </summary>
    public ValueTask<IReadOnlyDictionary<Instant, AgreementStandingAt>> GetAgreementStandingsAsync(
        EmployeeId employee,
        Guid employerId,
        IReadOnlyCollection<Instant> moments,
        CancellationToken cancellationToken)
    {
        var history = employee == Ana && employerId == Employer ? Agreement : AgreementAcceptanceHistory.None;
        return ValueTask.FromResult<IReadOnlyDictionary<Instant, AgreementStandingAt>>(moments.Distinct().ToDictionary(
            static moment => moment,
            moment => history.Accepted.LastOrDefault(item => item.AcceptedAt < moment) is { } accepted
                ? new AgreementStandingAt(AgreementStatus.Accepted, accepted.AgreementVersionId, accepted.VersionNumber)
                : AgreementStandingAt.Without));
    }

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
        var assignment = new ScheduleAssignmentOfDay(
            ScheduleAssignmentId, ScheduleAssignmentTarget.Employee, employee.Value, false, ScheduleTemplate, ScheduleVersion, 1, false, "Fixed");
        return ValueTask.FromResult<DayContext?>(new DayContext(
            employee,
            workdayDate,
            new ReferenceZoneOfDay("America/Mexico_City", MissingTeleworkLocation: false),
            new WorkModeOfDay(DayMode.OnSite, DayModeSource.Assignment, ScheduleVersion, "OnSite", null, false),
            new ScheduleOfDay(Calendar.Kind, Calendar.IsHoliday, Calendar.DesignatedToWork, assignment, [], WithHours ? hours : null, null)));
    }

    public async ValueTask<IReadOnlyList<PunchInForce>> GetPunchesInForceAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken)
    {
        if (WhileReading is { } whileReading)
        {
            await whileReading();
        }

        return employee == Ana && Placed ? [.. Punches.Where(punch => interval.Contains(punch.At))] : [];
    }

    public ValueTask<IReadOnlyList<PunchForExport>> GetPunchesForExportAsync(
        EmployeeId employee,
        Interval interval,
        bool withCoordinates,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    /// <summary>
    /// The punches of <see cref="Punches"/> among the ids of each date, counted as TimeTracking counts them (BLK-F1-032 part 32b-2): by their status, by
    /// <see cref="InitiallyUnderReview"/> and by <see cref="AddedByCorrection"/>; an id that is not one of hers counts nowhere.
    /// </summary>
    public ValueTask<IReadOnlyDictionary<LocalDate, PunchCounts>> CountPunchesByDateAsync(
        EmployeeId employee,
        IReadOnlyDictionary<LocalDate, IReadOnlyCollection<Guid>> punchesByDate,
        CancellationToken cancellationToken)
    {
        var punches = employee == Ana ? Punches.ToDictionary(static punch => punch.PunchId) : new Dictionary<Guid, PunchInForce>();
        return ValueTask.FromResult<IReadOnlyDictionary<LocalDate, PunchCounts>>(punchesByDate.ToDictionary(
            static date => date.Key,
            date =>
            {
                List<PunchInForce> found = [.. date.Value.Distinct().Select(id => punches.GetValueOrDefault(id)).OfType<PunchInForce>()];
                return new PunchCounts(
                    found.Count,
                    found.Count(static punch => punch.Status == PunchStatusCode.Valid),
                    found.Count(static punch => punch.Status == PunchStatusCode.UnderReview),
                    found.Count(punch => InitiallyUnderReview.Contains(punch.PunchId)),
                    found.Count(static punch => punch.Status == PunchStatusCode.Invalidated),
                    found.Count(punch => AddedByCorrection.Contains(punch.PunchId)));
            }));
    }

    public ValueTask<IReadOnlyList<EmployeePresence>> GetPresenceAsync(
        IReadOnlyCollection<EmployeeId> employees,
        LocalDate day,
        Instant asOf,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<IReadOnlyList<PunchEvidence>> GetPunchEvidenceAsync(
        EmployeeId employee, IReadOnlyCollection<Guid> punchIds, CancellationToken cancellationToken) => throw new NotSupportedException();

    /// <summary>Her punches of <see cref="Punches"/> among the ids, observed by the server, and her corrections of the date (BLK-F1-028 part 28d-1).</summary>
    public async ValueTask<DayRecord> GetDayRecordAsync(
        EmployeeId employee, LocalDate workdayDate, IReadOnlyCollection<Guid> punchIds, CancellationToken cancellationToken)
    {
        if (WhileReadingDay is { } whileReading)
        {
            await whileReading();
        }

        return employee != Ana
            ? new DayRecord([], [], [])
            : new DayRecord(
                [
                    .. Punches.Where(punch => punchIds.Contains(punch.PunchId)).Select(punch => new PunchOfDay(
                        punch, punch.Type, punch.BreakType, punch.At, "ServerObserved", "Server", punch.ReceivedAt, "J-00000-00000", "Web", Zone, Zone)),
                ],
                [.. Corrections.Where(correction => correction.WorkdayDate == workdayDate)],
                []);
    }

    private static Instant Local(LocalDate date, int hour) => date.At(new LocalTime(hour, 0)).InZoneStrictly(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).ToInstant();

    /// <summary>The instant of the world as a <see cref="TimeProvider"/>; its timers are the ones of the system.</summary>
    private sealed class Time(WorkdayWorld world) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => world.Now.ToDateTimeOffset();
    }

    /// <summary>The legal values of <c>LFT-2026-05</c> the calculation reads, each with a fixed identifier.</summary>
    private sealed class Catalogue(WorkdayWorld world) : ILegalParameters
    {
        private static readonly string[] Keys =
        [
            LegalParameterKeys.ShiftWindowNight, LegalParameterKeys.MixedNightThresholdHours, LegalParameterKeys.DailyMaxHoursDay,
            LegalParameterKeys.DailyMaxHoursNight, LegalParameterKeys.DailyMaxHoursMixed, LegalParameterKeys.MinorsUnder16DailyMaxHours,
            LegalParameterKeys.WeekStartDay,
        ];

        private static readonly string[] Values = ["""{"from":"20:00","to":"06:00"}""", "3.5", "8", "7", "7.5", "6", "\"Monday\""];

        public Task<LegalParameterValue?> GetAsync(string key, LocalDate day, CancellationToken cancellationToken)
        {
            var index = Array.IndexOf(Keys, key);
            var value = key == LegalParameterKeys.WeekStartDay ? $"\"{world.WeekStartDayOn(day)}\"" : index < 0 ? null : Values[index];
            return Task.FromResult(value is null
                ? null
                : new LegalParameterValue(
                    Guid.Parse($"0199c000-0000-7000-8000-0000000002{index:D2}"), key, JsonDocument.Parse(value).RootElement, new LocalDate(1970, 1, 1), null,
                    LegalLevel.Fixed, ImprovementDirection.None, "LFT", "LFT-2026-05"));
        }

        public Task<LocalDate?> GetNextChangeAsync(string key, LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LegalParameterValue>> GetAllAsync(LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<WeeklyLegalValue> GetWeeklyAsync(string key, LocalDate weekStart, WeekCrossingRule rule, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<StatutoryHoliday>> GetHolidaysAsync(int year, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>The workers under 18 of Organization: none, Ana is of age.</summary>
    private sealed class Adults : IMinorWorkers
    {
        public ValueTask<IReadOnlyList<MinorWorker>> ListAsync(WorkerReach level, Guid? target, DateInterval dates, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<MinorWorker>>([]);
    }

    /// <summary>The policies and the structure of Ana while the world says she is placed.</summary>
    private sealed class Organization(WorkdayWorld world) : IOrganizationQueries
    {
        public ValueTask<WorkdayPolicies?> GetWorkdayPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
            ValueTask.FromResult(employee == Ana && world.Placed ? world.Policies : null);

        public ValueTask<CorrectionPolicies?> GetCorrectionPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<ApprovalPolicies?> GetApprovalPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public async ValueTask<TimesheetPolicies?> GetTimesheetPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken) =>
            (await GetEmployeePlacementsAsync(employee, cancellationToken))?.EmploymentOn(day) is null ? null : world.Timesheets;

        /// <summary>Her direct manager of <see cref="Managers"/> on the date of <paramref name="instant"/> in Mexico City, as Organization reads it.</summary>
        public ValueTask<DirectManagerReading> ReadDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EmployeeId?> GetDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            ValueTask.FromResult(employee == Ana && world.Placed
                ? world.Managers.LastOrDefault(period => period.Covers(instant.InZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).Date))?.Manager
                : null);

        /// <summary>Her direct manager now and the one of the date from <see cref="Managers"/>, with the rule of Organization (D63).</summary>
        public async ValueTask<EscalationRecipient> GetEscalationRecipientAsync(
            EmployeeId employee, LocalDate workdayDate, Instant instant, CancellationToken cancellationToken) =>
            Jornada.Modules.Organization.Employees.EscalationRecipients.Of(
                await GetDirectManagerAsync(employee, instant, cancellationToken),
                employee == Ana ? world.Managers.LastOrDefault(period => period.Covers(workdayDate))?.Manager : null);

        public async ValueTask<EmployeePlacements?> GetEmployeePlacementsAsync(EmployeeId employee, CancellationToken cancellationToken)
        {
            if (world.WhilePlacing is { } whilePlacing && employee == Ana)
            {
                await whilePlacing();
            }

            return employee != Ana
                ? null
                : world.Placed
                    ? new EmployeePlacements(
                        employee,
                        [
                            .. world.OtherEmployments.Where(period => period.HireDate < world.Employment.Hired),
                            new EmploymentPeriod(ScheduleVersion, Employer, world.Employment.Hired, world.Employment.Terminated),
                            .. world.OtherEmployments.Where(period => period.HireDate >= world.Employment.Hired),
                        ],
                        [new AdscriptionPeriod(Site, world.Zone, new LocalDate(2020, 1, 1), null, Department)],
                        [],
                        [],
                        world.Managers)
                    : new EmployeePlacements(employee, [], [], [], [], []);
        }

        public ValueTask<IReadOnlyList<EmployeeId>> ListEmployeesInForceAsync(DateInterval dates, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<EmployeeId>>(world.Placed ? [Ana] : []);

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

        public ValueTask<Guid?> FindAllowedIpRangeAsync(Guid workSite, LocalDate day, IPAddress address, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<GeofenceOutcome> EvaluateGeofencesAsync(
            Guid workSite, Instant at, GeofenceReading reading, int maxAccuracyM, int marginM, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<GeofenceInForce>> GetGeofencesInForceAsync(Guid workSite, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
