using Jornada.Modules.Reporting.Dashboards;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Dashboards;

/// <summary>
/// The presence live of the boards of today (BLK-F1-032 parts 32c-1 and 32c-2): one read of TimeTracking for each date of the rows, each worker on the
/// date of their row (today in their zone, or yesterday for a worker whose today has not begun), and the answers merged. Synthetic workers, no personal
/// data (11 §3.4).
/// </summary>
public sealed class DashboardRowsTests
{
    private static readonly LocalDate Today = new(2027, 3, 10);

    /// <summary>00:30 in Mexico City: already the 10th there, still the 9th in Tijuana (22:30).</summary>
    private static readonly Instant Now = At(2027, 3, 10, 0, 30);

    private static readonly TenantId Tenant = TenantId.From(new Guid("7e000000-0000-0000-0000-000000000001"));

    [Fact]
    public async Task The_presence_is_read_once_for_each_date_of_the_rows_with_the_workers_of_that_date_and_merged()
    {
        var yesterday = Today.PlusDays(-1);
        var timeTracking = new RecordingPresence(
            new EmployeePresence(Worker(0), LiveWorkStateCode.Working, Now - Duration.FromMinutes(20), PunchesUnderReview: 0),
            new EmployeePresence(Worker(1), LiveWorkStateCode.Off, FirstClockIn: null, PunchesUnderReview: 1),
            new EmployeePresence(Worker(2), LiveWorkStateCode.OnBreak, Now - Duration.FromHours(3), PunchesUnderReview: 0));
        DailyEmployeeFact[] rows =
        [
            Row(0, Today, "America/Mexico_City"),
            Row(1, Today, "America/Mexico_City"),
            Row(2, yesterday, "America/Tijuana"),
        ];

        var presence = await DashboardRows.PresenceAsync(timeTracking, rows, Now, TestContext.Current.CancellationToken);

        timeTracking.Calls.Count.ShouldBe(2);
        timeTracking.Calls.ShouldContain(call => call.Day == Today && call.Employees.SequenceEqual(new[] { Worker(0), Worker(1) }));
        timeTracking.Calls.ShouldContain(call => call.Day == yesterday && call.Employees.SequenceEqual(new[] { Worker(2) }));
        timeTracking.Calls.ShouldAllBe(call => call.AsOf == Now);
        presence.Count.ShouldBe(3);
        presence[Worker(0)].State.ShouldBe(LiveWorkStateCode.Working);
        presence[Worker(1)].PunchesUnderReview.ShouldBe(1);
        presence[Worker(2)].State.ShouldBe(LiveWorkStateCode.OnBreak);
    }

    [Fact]
    public async Task Without_rows_TimeTracking_is_not_read()
    {
        var timeTracking = new RecordingPresence();

        var presence = await DashboardRows.PresenceAsync(timeTracking, [], Now, TestContext.Current.CancellationToken);

        presence.ShouldBeEmpty();
        timeTracking.Calls.ShouldBeEmpty();
    }

    private static DailyEmployeeFact Row(int worker, LocalDate date, string zone) => new()
    {
        TenantId = Tenant,
        EmployeeId = Worker(worker),
        WorkdayDate = date.ToDateOnly(),
        EmployerId = Employer,
        WorkSiteId = Leon,
        DayKind = "Workday",
        ScheduleKind = "Fixed",
        ScheduledMinutes = 480,
        ReferenceTimeZone = zone,
        EffectiveWorkMode = "OnSite",
    };

    /// <summary>The presence of TimeTracking as a list known beforehand: it answers with the presence of the workers it is asked for and records each call.</summary>
    private sealed class RecordingPresence(params EmployeePresence[] known) : ITimeTrackingQueries
    {
        public List<(EmployeeId[] Employees, LocalDate Day, Instant AsOf)> Calls { get; } = [];

        public ValueTask<IReadOnlyList<EmployeePresence>> GetPresenceAsync(
            IReadOnlyCollection<EmployeeId> employees, LocalDate day, Instant asOf, CancellationToken cancellationToken)
        {
            Calls.Add(([.. employees], day, asOf));
            return ValueTask.FromResult<IReadOnlyList<EmployeePresence>>([.. known.Where(person => employees.Contains(person.Employee))]);
        }

        public ValueTask<IReadOnlyList<PunchInForce>> GetPunchesInForceAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<PunchEvidence>> GetPunchEvidenceAsync(
            EmployeeId employee, IReadOnlyCollection<Guid> punchIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<DayRecord> GetDayRecordAsync(
            EmployeeId employee, LocalDate workdayDate, IReadOnlyCollection<Guid> punchIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<PunchForExport>> GetPunchesForExportAsync(
            EmployeeId employee, Interval interval, bool withCoordinates, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<LocalDate, PunchCounts>> CountPunchesByDateAsync(
            EmployeeId employee, IReadOnlyDictionary<LocalDate, IReadOnlyCollection<Guid>> punchesByDate, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
