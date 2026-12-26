using Hangfire;
using Hangfire.Storage;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform;
using Jornada.Modules.Requests;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// Who calls the seed of the default routes of approval in the tenants that exist (BLK-F2-004 part 4h-2b-2; 06 ENT-ApprovalRoute «Rutas iniciales», §9.3):
/// a recurring fan-out of the worker enqueues one job per tenant in operation, which runs inside its tenant and inserts, as version 1 from the date the
/// tenant was created in its zone, the route of each kind that has no version of the scope <c>Tenant</c>; it never closes, rewrites or overwrites a
/// version, and running it again changes nothing.
/// </summary>
public sealed class SeedApprovalRoutesJobTests(SqlServerFixture sql)
{
    // 05:30 UTC of 1 March 2026: still 28 February in Mexico City, already 1 March in Cancún.
    private static readonly DateTime CreatedAtUtc = new(2026, 3, 1, 5, 30, 0, DateTimeKind.Utc);

    private static readonly Guid Employer = Guid.Parse("0199c200-0000-7000-8000-000000000001");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_seed_inserts_the_missing_routes_from_the_date_of_creation_in_the_zone_of_the_tenant_once_and_never_touches_a_version_of_the_tenant()
    {
        await using var database = await CreateAsync(withJobs: false);
        await TenantAsync(database, TestDatabase.TenantA, "America/Mexico_City");
        await TenantAsync(database, TestDatabase.TenantB, "Etc/GMT+6");

        // A already has two versions of its own route of vacations (the first one closed) and a route of an employer for overtime.
        await RouteAsync(database, "Vacation", null, 1, "2027-01-10", "2027-02-01");
        await RouteAsync(database, "Vacation", null, 2, "2027-02-01", null);
        await RouteAsync(database, "Overtime", Employer, 1, "2027-01-10", null);
        var before = await RoutesAsync(database, TestDatabase.TenantA);

        // Without a tenant in scope the job fails closed and writes nothing.
        await using (var scope = database.Services.CreateAsyncScope())
        {
            await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<SeedApprovalRoutesJob>().RunAsync(TestDatabase.TenantA, Token));
        }

        (await RoutesAsync(database, TestDatabase.TenantA)).ShouldBe(before);

        // In A: the eleven kinds without a route of the tenant (overtime too: a route of an employer is not one of the tenant), from the 28th, the date of
        // creation in Mexico City and not the 1st of UTC; the versions of the tenant stay as they were.
        (await SeedAsync(database, TestDatabase.TenantA)).ShouldBe(11);
        var seeded = await RoutesAsync(database, TestDatabase.TenantA);
        seeded.Where(route => !before.Contains(route)).ShouldAllBe(static route =>
            route.Scope == "Tenant" && route.Version == 1 && route.ValidFrom == new DateOnly(2026, 2, 28) && route.ValidTo == null && route.Author == null);
        seeded.Where(route => !before.Contains(route)).Select(static route => route.Kind).Order(StringComparer.Ordinal)
            .ShouldBe(RouteDefaults.All.Select(static route => route.Kind.ToString()).Where(static kind => kind != "Vacation").Order(StringComparer.Ordinal));
        before.ShouldAllBe(route => seeded.Contains(route), "a version of the tenant is never closed, rewritten or overwritten");
        foreach (var route in RouteDefaults.All.Where(static route => route.Kind != RouteSubjectKind.Vacation))
        {
            seeded.Single(row => row.Kind == route.Kind.ToString() && row.Scope == "Tenant")
                .ShouldSatisfyAllConditions(
                    row => row.Levels.ShouldBe(RouteJson.WriteLevels(route.Levels)),
                    row => row.Escalation.ShouldBe(RouteJson.WriteEscalation(route.Escalation)));
        }

        // Again: nothing changes.
        (await SeedAsync(database, TestDatabase.TenantA)).ShouldBe(0);
        (await RoutesAsync(database, TestDatabase.TenantA)).ShouldBe(seeded);

        // B, with a zone that is not of Mexico, fails closed and writes nothing; with Cancún, its twelve routes from the 1st, and A is not touched.
        await Should.ThrowAsync<InvalidOperationException>(() => SeedAsync(database, TestDatabase.TenantB));
        (await RoutesAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        await ZoneAsync(database, TestDatabase.TenantB, "America/Cancun");
        (await SeedAsync(database, TestDatabase.TenantB)).ShouldBe(12);
        (await RoutesAsync(database, TestDatabase.TenantB)).ShouldAllBe(static route => route.ValidFrom == new DateOnly(2026, 3, 1) && route.Version == 1);
        (await RoutesAsync(database, TestDatabase.TenantA)).ShouldBe(seeded);
    }

    [Fact]
    public async Task The_worker_registers_the_seed_every_hour_and_on_hangfire_the_job_of_each_tenant_in_operation_runs_inside_its_tenant()
    {
        await using var database = await CreateAsync(withJobs: true);
        await TenantAsync(database, TestDatabase.TenantA, "America/Mexico_City");
        await TenantAsync(database, TestDatabase.TenantB, "America/Mexico_City", status: "Suspended");

        await using (await StartJobServerAsync(database))
        {
            using var connection = database.Services.GetRequiredService<JobStorage>().GetConnection();
            var recurring = connection.GetRecurringJobs([SeedApprovalRoutesSchedule.RecurringJobId]).ShouldHaveSingleItem();
            (recurring.Cron, recurring.Job.Queue, recurring.TimeZoneId).ShouldBe(("23 * * * *", JornadaQueues.Maintenance, "Etc/UTC"));
            (recurring.Job.Type, recurring.Job.Method.Name).ShouldBe((typeof(SeedApprovalRoutesFanOut), nameof(SeedApprovalRoutesFanOut.RunAsync)));

            var monitoring = database.Services.GetRequiredService<JobStorage>().GetMonitoringApi();
            var fanOut = ((IRecurringJobManagerV2)database.Services.GetRequiredService<IRecurringJobManager>()).TriggerJob(SeedApprovalRoutesSchedule.RecurringJobId);
            (await WaitForFinalStateAsync(monitoring, fanOut)).ShouldBe("Succeeded");

            // Only A is in operation: its job ran in the queue maintenance, with its tenant, and succeeded inside it.
            var seed = await WaitForJobAsync(monitoring, typeof(SeedApprovalRoutesJob));
            (await WaitForFinalStateAsync(monitoring, seed)).ShouldBe("Succeeded");
            var details = monitoring.JobDetails(seed);
            details.Job.Queue.ShouldBe(JornadaQueues.Maintenance, "Hangfire 1.8 keeps the queue in the job");
            details.Job.Args[0].ShouldBe(TestDatabase.TenantA);

            // The fan-out enqueued every job before it succeeded: in the whole storage (enqueued in any queue, processing, scheduled, succeeded or
            // failed) there is exactly one job of the seed, and it is the one of A. Without this, a job of B left in the queue when the server stops
            // would also leave B without routes.
            var jobs = SeedJobsInStorage(monitoring);
            jobs.ShouldHaveSingleItem("only the tenant in operation is enqueued").Key.ShouldBe(seed);
            jobs.Single().Value.ShouldBe(TestDatabase.TenantA);
        }

        (await RoutesAsync(database, TestDatabase.TenantA)).Count.ShouldBe(12);
        (await RoutesAsync(database, TestDatabase.TenantB)).ShouldBeEmpty("a suspended tenant is not in operation");
    }

    // The schemas plat and req (and Hangfire), and the services of the seed: Platform for the zone and the date of creation of the tenant, and the job, its
    // fan-out and its schedule as AddRequestsWorker registers them.
    private Task<TestDatabase> CreateAsync(bool withJobs) =>
        TestDatabase.CreateAsync(sql, withOutbox: true, withPlatform: true, withRequests: true, withJobs: withJobs, configure: services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.TryAddSingleton(TimeProvider.System);
            services.AddPlatformModule();
            services.AddTenantDbContext<RequestsDbContext>(RequestsModule.Schema);
            services.AddScoped<ApprovalRouteCatalog>();
            services.AddScoped<TenantCalendar>();
            services.AddScoped<SeedApprovalRoutesJob>();
            services.AddScoped<IApprovalRoutesReadiness, ApprovalRoutesReadiness>();
            services.AddScoped<SeedApprovalRoutesFanOut>();
            if (withJobs)
            {
                services.AddHostedService<SeedApprovalRoutesSchedule>();
                services.AddJornadaJobServer(options =>
                {
                    options.WorkerCount = 1;
                    options.SchedulePollingInterval = TimeSpan.FromSeconds(1);
                });
            }
            else
            {
                services.AddUnusedHangfire();
            }
        });

    // The job inside the tenant, as TenantJobFilter runs it.
    private static async Task<int> SeedAsync(TestDatabase database, TenantId tenant)
    {
        using (TenantScope.Begin(tenant))
        {
            await using var scope = database.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<SeedApprovalRoutesJob>().SeedAsync(Token);
        }
    }

    private static async Task TenantAsync(TestDatabase database, TenantId tenant, string zone, string status = "Active")
    {
        await TestDatabase.AddTenantAsync(database.ConnectionString, tenant.Value, "Tenant " + tenant.Value.ToString("N")[^4..]);
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE plat.Tenant SET DefaultTimeZone = @zone, Status = @status, CreatedAtUtc = @created WHERE Id = @id;";
        command.Parameters.AddWithValue("@zone", zone);
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@created", CreatedAtUtc);
        command.Parameters.AddWithValue("@id", tenant.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static async Task ZoneAsync(TestDatabase database, TenantId tenant, string zone)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE plat.Tenant SET DefaultTimeZone = @zone WHERE Id = @id;";
        command.Parameters.AddWithValue("@zone", zone);
        command.Parameters.AddWithValue("@id", tenant.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static async Task RouteAsync(TestDatabase database, string kind, Guid? employer, int version, string from, string? to)
    {
        var route = RouteDefaults.All.Single(route => route.Kind.ToString() == kind);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalRoute (Id, TenantId, SubjectKind, ScopeType, ScopeId, LevelsJson, EscalationJson, Version, ValidFrom, ValidTo, UpdatedAtUtc)
            VALUES (NEWID(), @tenant, @kind, @scope, @scopeId, @levels, @escalation, @version, @from, @to, CASE WHEN @to IS NULL THEN NULL ELSE SYSUTCDATETIME() END);
            """;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@scope", employer is null ? "Tenant" : "Employer");
        command.Parameters.AddWithValue("@scopeId", (object?)employer ?? DBNull.Value);
        command.Parameters.AddWithValue("@levels", RouteJson.WriteLevels(route.Levels));
        command.Parameters.AddWithValue("@escalation", """{"mode":"Escalation","window":"PT24H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""");
        command.Parameters.AddWithValue("@version", version);
        command.Parameters.AddWithValue("@from", DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.Add(new SqlParameter("@to", System.Data.SqlDbType.Date) { Value = to is null ? DBNull.Value : DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture) });
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private sealed record StoredRoute(
        Guid Id, string Kind, string Scope, Guid? ScopeId, int Version, DateOnly ValidFrom, DateOnly? ValidTo, string Levels, string Escalation, DateTime? Updated, Guid? Author);

    // Every version of the tenant, read through row-level security, in the order of its id.
    private static async Task<List<StoredRoute>> RoutesAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, SubjectKind, ScopeType, ScopeId, Version, ValidFrom, ValidTo, LevelsJson, EscalationJson, UpdatedAtUtc, CreatedByUserId
            FROM req.ApprovalRoute ORDER BY Id;
            """;
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<StoredRoute> routes = [];
        while (await reader.ReadAsync(Token))
        {
            routes.Add(new StoredRoute(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetGuid(3),
                reader.GetInt32(4),
                DateOnly.FromDateTime(reader.GetDateTime(5)),
                reader.IsDBNull(6) ? null : DateOnly.FromDateTime(reader.GetDateTime(6)),
                reader.GetString(7),
                reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetDateTime(9),
                reader.IsDBNull(10) ? null : reader.GetGuid(10)));
        }

        return routes;
    }

    // Only the server of Hangfire and the schedule of the seed.
    private static async Task<IAsyncDisposable> StartJobServerAsync(TestDatabase database)
    {
        var services = database.Services.GetServices<IHostedService>().ToList();
        foreach (var service in services)
        {
            await service.StartAsync(Token);
        }

        return new HostedServices(services);
    }

    private static async Task<string> WaitForJobAsync(IMonitoringApi monitoring, Type type)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(30);
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            var found = monitoring.SucceededJobs(0, 50).Select(static job => (job.Key, job.Value.Job?.Type))
                .Concat(monitoring.FailedJobs(0, 50).Select(static job => (job.Key, job.Value.Job?.Type)))
                .Concat(monitoring.ProcessingJobs(0, 50).Select(static job => (job.Key, job.Value.Job?.Type)))
                .FirstOrDefault(job => job.Type == type);
            if (found.Key is not null)
            {
                return found.Key;
            }

            await Task.Delay(100, Token);
        }

        throw new TimeoutException($"No job of {type.Name} ran.");
    }

    // Every job of SeedApprovalRoutesJob that Hangfire keeps, in any state but deleted, with its argument of tenant (distinct by id: a job can move between
    // states while it is read).
    private static Dictionary<string, object?> SeedJobsInStorage(IMonitoringApi monitoring)
    {
        var enqueued = monitoring.Queues().SelectMany(queue => monitoring.EnqueuedJobs(queue.Name, 0, 1000).Select(static job => (job.Key, job.Value.Job))
            .Concat(monitoring.FetchedJobs(queue.Name, 0, 1000).Select(static job => (job.Key, job.Value.Job))));
        return enqueued
            .Concat(monitoring.ProcessingJobs(0, 1000).Select(static job => (job.Key, job.Value.Job)))
            .Concat(monitoring.ScheduledJobs(0, 1000).Select(static job => (job.Key, job.Value.Job)))
            .Concat(monitoring.SucceededJobs(0, 1000).Select(static job => (job.Key, job.Value.Job)))
            .Concat(monitoring.FailedJobs(0, 1000).Select(static job => (job.Key, job.Value.Job)))
            .Where(static job => job.Job?.Type == typeof(SeedApprovalRoutesJob))
            .DistinctBy(static job => job.Key)
            .ToDictionary(static job => job.Key, static object? (job) => job.Job!.Args[0]);
    }

    private static async Task<string> WaitForFinalStateAsync(IMonitoringApi monitoring, string jobId)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(30);
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            var state = monitoring.JobDetails(jobId)?.History.FirstOrDefault()?.StateName;
            if (state is "Succeeded" or "Failed" or "Deleted")
            {
                return state;
            }

            await Task.Delay(100, Token);
        }

        return "Timeout";
    }

    private sealed class HostedServices(List<IHostedService> services) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            foreach (var service in Enumerable.Reverse(services))
            {
                await service.StopAsync(CancellationToken.None);
            }
        }
    }
}
