using System.Data.Common;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Dashboards;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// RNF-011 ("tableros en p95 ≤ 2 s con 2,000 trabajadores"; BLK-F1-032 part 32c-2): the boards of today of an employer with 2,000 workers, each with their
/// row of today and half of them in an open workday, read 50 times without the cache of 30 seconds (the readers, not the endpoints), against SQL Server in a
/// container. It writes the p50 and the p95 in the output of the test, asserts the p95 of 2 seconds, and counts the commands of each read with an
/// interceptor of EF: a read that grew with the number of workers (one query per worker) fails it, whatever the machine. TST-103 with k6 against the
/// endpoints is of BLK-F3-003.
/// </summary>
[Trait("TST", "TST-103")]
public sealed class TodayBoardPerformanceTests(SqlServerFixture sql)
{
    private const int Workers = 2_000;

    private const int WarmUp = 1;

    private const int Measured = 50;

    /// <summary>
    /// The most commands of a read: the scope (Organization), the rows (Reporting), the presence (TimeTracking, two per date) and, for the team, the names
    /// of a page. A query per worker would be 2,000.
    /// </summary>
    private const int MaxCommandsPerRead = 10;

    /// <summary>Noon of 3-dec-2026 in Mexico City: every worker scheduled at 09:00 is in or "sin registrar".</summary>
    private static readonly Instant Noon = Instant.FromUtc(2026, 12, 3, 18, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RNF_011_the_boards_of_today_of_2000_workers_answer_in_a_p95_of_2_seconds_without_a_query_per_worker()
    {
        var counter = new CommandCounter();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(Noon)));
            CountCommandsOfEveryContext(services, counter);
        });
        var employer = await SeedAsync(identity.Database, api);
        var scope = EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, employer));

        var board = await MeasureAsync("GET /dashboards/today", async services =>
        {
            var view = await services.GetRequiredService<TodayBoardReader>().ReadAsync(new TodayBoardRequest(scope, null, null, null), Noon, Token);
            return (view.Counters.Scheduled, view.Counters.Present, view.Counters.NotRegistered);
        });
        board.ShouldBe((Workers, Workers / 2, Workers / 2));

        var team = await MeasureAsync("GET /team/today", async services =>
        {
            var read = await services.GetRequiredService<TeamTodayReader>().ReadAsync(new TeamTodayRequest(scope, null, null, null), Noon, Token);
            var (page, _) = TeamToday.Page(read, after: null, TeamToday.DefaultLimit);
            var names = await services.GetRequiredService<IOrganizationQueries>()
                .GetEmployeeDisplayNamesAsync([.. page.Select(static entry => EmployeeId.From(entry.EmployeeId))], Token);
            names.Count.ShouldBe(TeamToday.DefaultLimit);
            return (read.Counters.Scheduled, read.Counters.Present, read.Counters.NotRegistered);
        });
        team.ShouldBe((Workers, Workers / 2, Workers / 2));

        async Task<(int Scheduled, int Present, int NotRegistered)> MeasureAsync(
            string what, Func<IServiceProvider, Task<(int, int, int)>> read)
        {
            List<TimeSpan> elapsed = [];
            (int, int, int) result = default;
            for (var index = 0; index < WarmUp + Measured; index++)
            {
                using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
                await using var services = api.Factory.Services.CreateAsyncScope();
                var commands = CommandCounter.Begin();
                var started = Stopwatch.GetTimestamp();
                result = await read(services.ServiceProvider);
                var took = Stopwatch.GetElapsedTime(started);
                commands.Value.ShouldBeInRange(1, MaxCommandsPerRead, $"{what}: the commands of a read do not grow with the workers");
                if (index >= WarmUp)
                {
                    elapsed.Add(took);
                }
            }

            elapsed.Sort();
            var p95 = Percentile(elapsed, 0.95);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"RNF-011 {what}, {Workers} workers, {Measured} reads without the cache after {WarmUp} of warm-up: p50 "
                + $"{Percentile(elapsed, 0.50).TotalMilliseconds:F0} ms, p95 {p95.TotalMilliseconds:F0} ms, max {elapsed[^1].TotalMilliseconds:F0} ms (budget 2,000 ms)");
            p95.ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(2), what);
            return result;
        }
    }

    /// <summary>
    /// Adds the counter to every context of the host (<c>ConfigureDbContext</c> after the <c>AddDbContext</c> of each module), Organization included,
    /// whose context the tests do not see.
    /// </summary>
    private static void CountCommandsOfEveryContext(IServiceCollection services, CommandCounter counter)
    {
        var configure = typeof(EntityFrameworkServiceCollectionExtensions).GetMethods().Single(static method =>
            method.Name == nameof(EntityFrameworkServiceCollectionExtensions.ConfigureDbContext)
            && method.GetParameters() is [_, var options, _]
            && options.ParameterType == typeof(Action<IServiceProvider, DbContextOptionsBuilder>));
        Action<IServiceProvider, DbContextOptionsBuilder> addCounter = (_, options) => options.AddInterceptors(counter);
        foreach (var context in services.Select(static service => service.ServiceType).Where(static type => type.IsSubclassOf(typeof(DbContext))).Distinct().ToList())
        {
            configure.MakeGenericMethod(context).Invoke(null, [services, addCounter, ServiceLifetime.Scoped]);
        }
    }

    /// <summary>
    /// An employer with a work site in Mexico City and 2,000 workers there since 2026 (Organization, with plain SQL as the owner, through RLS), each with
    /// their row of today scheduled at 09:00 (Reporting) and the even ones in an open workday (TimeTracking), in tenant A. Synthetic names.
    /// </summary>
    private static async Task<Guid> SeedAsync(TestDatabase database, ApiServer api)
    {
        var employer = Guid.CreateVersion7();
        var site = Guid.CreateVersion7();
        List<Guid> workers;
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 120;
            command.CommandText = """
                INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
                VALUES (@employer, @tenant, N'Rendimiento', 'REN990101AB1', 'Moral', 'Federal', N'{}', 'Active');
                INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
                VALUES (@site, @tenant, 'REN-01', N'Rendimiento', 'Office', N'{}', 'America/Mexico_City', 'Active');
                INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @site, @employer, '2026-01-01');
                CREATE TABLE #Worker (N int NOT NULL PRIMARY KEY, Id uniqueidentifier NOT NULL);
                INSERT INTO #Worker (N, Id)
                SELECT TOP (@workers) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)), NEWID() FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b;
                INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
                SELECT Id, @tenant, N'Persona', N'Prueba ' + CAST(N AS nvarchar(10)), N'Persona Prueba ' + CAST(N AS nvarchar(10)), 1, 0, 'Active'
                FROM #Worker;
                INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode,
                    IsTrustedPosition, PayPeriodFrequency)
                SELECT NEWID(), @tenant, Id, @employer, 'R-' + CAST(N AS varchar(10)), '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly' FROM #Worker;
                INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
                SELECT NEWID(), @tenant, Id, @site, '2026-01-01', NULL FROM #Worker;
                SELECT Id FROM #Worker ORDER BY N;
                """;
            command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
            command.Parameters.AddWithValue("@employer", employer);
            command.Parameters.AddWithValue("@site", site);
            command.Parameters.AddWithValue("@workers", Workers);
            workers = [];
            await using var reader = await command.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                workers.Add(reader.GetGuid(0));
            }
        }

        workers.Count.ShouldBe(Workers);
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var reporting = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        reporting.DailyEmployeeFacts.AddRange(workers.Select(worker => new DailyEmployeeFact
        {
            TenantId = TestDatabase.TenantA,
            EmployeeId = EmployeeId.From(worker),
            WorkdayDate = new DateOnly(2026, 12, 3),
            FactVersion = 1,
            UpdatedAtUtc = Noon.ToDateTimeUtc(),
            EmployerId = employer,
            WorkSiteId = site,
            DayKind = "Workday",
            ScheduleKind = "Fixed",
            ExpectedStartUtc = Instant.FromUtc(2026, 12, 3, 15, 0).ToDateTimeUtc(),
            ExpectedStartLocalMinute = 540,
            ShiftStartLocalMinute = 540,
            RegistrationGraceMinutes = 10,
            AgreementStatus = "Accepted",
            ReferenceTimeZone = "America/Mexico_City",
            EffectiveWorkMode = "OnSite",
            ScheduledMinutes = 480,
        }));
        await reporting.SaveChangesAsync(Token);

        var timeTracking = scope.ServiceProvider.GetRequiredService<TimeTrackingDbContext>();
        timeTracking.EmployeePunchStates.AddRange(workers.Where((_, index) => index % 2 == 0).Select(worker => new EmployeePunchState
        {
            TenantId = TestDatabase.TenantA,
            EmployeeId = EmployeeId.From(worker),
            LastPunchId = Guid.CreateVersion7(),
            LastPunchType = "ClockIn",
            LastTrustedOccurredAtUtc = Instant.FromUtc(2026, 12, 3, 14, 55).ToDateTimeUtc(),
            WorkState = "Working",
            OpenWorkdayExpiresAtUtc = Instant.FromUtc(2026, 12, 4, 6, 0).ToDateTimeUtc(),
            UpdatedAtUtc = Noon.ToDateTimeUtc(),
        }));
        await timeTracking.SaveChangesAsync(Token);
        return employer;
    }

    /// <summary>The nearest-rank percentile of sorted values: the smallest one with at least <paramref name="rank"/> of the values at or below it.</summary>
    private static TimeSpan Percentile(List<TimeSpan> sorted, double rank) => sorted[(int)Math.Ceiling(rank * sorted.Count) - 1];

    /// <summary>
    /// Counts the commands EF sends while a read of the test runs (<see cref="Begin"/>): the count lives in the flow of that read, so the work of the host in
    /// the background (the outbox, the jobs) never adds to it.
    /// </summary>
    private sealed class CommandCounter : DbCommandInterceptor
    {
        private static readonly AsyncLocal<StrongBox<int>?> Current = new();

        /// <summary>Starts counting in the current flow and returns the count.</summary>
        public static StrongBox<int> Begin()
        {
            var count = new StrongBox<int>();
            Current.Value = count;
            return count;
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result) =>
            Counted(result);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Counted(result));

        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result) =>
            Counted(result);

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Counted(result));

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result) =>
            Counted(result);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Counted(result));

        private static T Counted<T>(T result)
        {
            if (Current.Value is { } count)
            {
                Interlocked.Increment(ref count.Value);
            }

            return result;
        }
    }

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
