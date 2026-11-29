using System.Collections.Concurrent;
using Hangfire;
using Hangfire.Storage;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// Hangfire in the worker (05 §9.2, ADR-012; BLK-F0-005) against SQL Server, with a real server: a job runs inside the tenant of its <see cref="TenantId"/>
/// argument and sees only its rows (TST-051), a job without one fails before running and without retries, a platform job runs without a tenant, recurring jobs
/// keep their IANA zone, and only the worker touches the <c>hangfire</c> schema.
/// </summary>
public sealed class JobsTests(SqlServerFixture sql)
{
    [Fact]
    [Trait("TST", "TST-051")]
    public async Task SEC_002_a_job_runs_inside_the_tenant_of_its_argument_and_sees_only_the_rows_of_that_tenant()
    {
        await using var database = await CreateAsync();
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1", "a2");
        await database.AddRecordsAsync(TestDatabase.TenantB, "b1");
        await using var server = await StartServerAsync(database);
        var client = database.Services.GetRequiredService<IBackgroundJobClient>();

        var jobA = client.Enqueue<SampleJob>(job => job.SeeAsync(TestDatabase.TenantA, CancellationToken.None));
        var jobB = client.Enqueue<SampleJob>(job => job.SeeAsync(TestDatabase.TenantB, CancellationToken.None));
        (await WaitForFinalStateAsync(database, jobA)).ShouldBe("Succeeded");
        (await WaitForFinalStateAsync(database, jobB)).ShouldBe("Succeeded");

        // The job ignores the EF filter on purpose: what it sees is what row-level security lets through with the tenant of its argument.
        var log = database.Services.GetRequiredService<JobLog>();
        log.Seen.Single(seen => seen.Argument == TestDatabase.TenantA).ShouldSatisfyAllConditions(
            seen => seen.Scope.ShouldBe(TestDatabase.TenantA),
            seen => seen.TenantsSeen.ShouldBe([TestDatabase.TenantA.Value]));
        log.Seen.Single(seen => seen.Argument == TestDatabase.TenantB).TenantsSeen.ShouldBe([TestDatabase.TenantB.Value]);
        (await ArgumentsAsync(database, jobA)).ShouldContain(TestDatabase.TenantA.Value.ToString("D"), Case.Insensitive, "the TenantId argument is stored as its UUID text");
    }

    [Fact]
    [Trait("TST", "TST-051")]
    public async Task A_job_without_a_tenant_argument_fails_before_running_and_is_not_retried()
    {
        await using var database = await CreateAsync();
        await using var server = await StartServerAsync(database);
        var client = database.Services.GetRequiredService<IBackgroundJobClient>();

        var job = client.Enqueue<SampleJob>(sample => sample.WithoutTenantAsync(Guid.CreateVersion7()));

        (await WaitForFinalStateAsync(database, job)).ShouldBe("Failed");
        database.Services.GetRequiredService<JobLog>().RanWithoutTenant.ShouldBeFalse("the filter stopped the job before its body");
        var details = database.Services.GetRequiredService<JobStorage>().GetMonitoringApi().JobDetails(job);
        details.History.Select(state => state.StateName).ShouldNotContain("Scheduled", "a job without a tenant is never retried");
        details.History[0].Data["ExceptionType"].ShouldBe(typeof(JobWithoutTenantException).FullName);
    }

    [Fact]
    public async Task A_platform_job_runs_without_a_tenant()
    {
        await using var database = await CreateAsync();
        await using var server = await StartServerAsync(database);
        var client = database.Services.GetRequiredService<IBackgroundJobClient>();

        var job = client.Enqueue<SampleJob>(sample => sample.PlatformAsync());

        (await WaitForFinalStateAsync(database, job)).ShouldBe("Succeeded");
        var log = database.Services.GetRequiredService<JobLog>();
        log.PlatformRan.ShouldBeTrue();
        log.PlatformTenant.ShouldBeNull("a platform job reads only what has no row-level security and enqueues one job per tenant");
    }

    [Fact]
    public async Task A_recurring_job_keeps_its_iana_zone_and_queue_and_a_zone_that_is_not_iana_is_refused()
    {
        await using var database = await CreateAsync();
        var manager = database.Services.GetRequiredService<IRecurringJobManager>();

        manager.AddOrUpdateInZone<SampleJob>("sample-retention", job => job.PlatformAsync(), "0 3 * * *", "America/Mexico_City", JornadaQueues.Maintenance);

        using var connection = database.Services.GetRequiredService<JobStorage>().GetConnection();
        var recurring = connection.GetRecurringJobs().Single(job => job.Id == "sample-retention");
        recurring.TimeZoneId.ShouldBe("America/Mexico_City");
        recurring.Job.Queue.ShouldBe(JornadaQueues.Maintenance, "Hangfire 1.8 keeps the queue in the job (the queue argument of AddOrUpdate)");
        recurring.Cron.ShouldBe("0 3 * * *");

        Should.Throw<ArgumentException>(() => manager.AddOrUpdateInZone<SampleJob>("sample-bad", job => job.PlatformAsync(), "0 3 * * *", "Central Standard Time (Mexico)"))
            .ParamName.ShouldBe("ianaTimeZone");
    }

    [Fact]
    public async Task SEC_004_only_the_worker_role_touches_the_hangfire_schema()
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_worker", "jornada_worker_role");

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_worker"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE hangfire.Job SET StateName = StateName WHERE 1 = 0;")).ShouldBe(0, "the worker runs the jobs");
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) Id FROM hangfire.Job;"))).Number
                .ShouldBe(229, "the API does not enqueue jobs yet");
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_worker"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "CREATE TABLE hangfire.Tampered (Id int);"))).Number
                .ShouldBe(262, "no DDL: the migrator installs the schema (SEC-004)");

            // CREATE TABLE needs a database permission no host has, so it says nothing of the schema: DDL on objects that exist does.
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "ALTER TABLE hangfire.Job ADD Tampered int NULL;"))).Number
                .ShouldBe(1088, "no ALTER on the schema");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DROP TABLE hangfire.Job;"))).Number
                .ShouldBe(3701, "no CONTROL on the schema");
            (await ScalarAsync(connection, "SELECT HAS_PERMS_BY_NAME(N'hangfire', N'SCHEMA', N'ALTER');")).ShouldBe(0);
        }
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sqlText)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        return Convert.ToInt32(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }

    private Task<TestDatabase> CreateAsync() =>
        TestDatabase.CreateAsync(sql, withJobs: true, configure: services =>
        {
            services.AddLogging();
            services.AddSingleton<JobLog>();
            services.AddJornadaJobServer(options =>
            {
                options.WorkerCount = 2;
                options.SchedulePollingInterval = TimeSpan.FromSeconds(1);
            });
        });

    private static async Task<IAsyncDisposable> StartServerAsync(TestDatabase database)
    {
        var services = database.Services.GetServices<IHostedService>().ToList();
        foreach (var service in services)
        {
            await service.StartAsync(TestContext.Current.CancellationToken);
        }

        return new HostedServices(services);
    }

    private static async Task<string> WaitForFinalStateAsync(TestDatabase database, string jobId)
    {
        var monitoring = database.Services.GetRequiredService<JobStorage>().GetMonitoringApi();
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(30);
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            var state = monitoring.JobDetails(jobId)?.History.FirstOrDefault()?.StateName;
            if (state is "Succeeded" or "Failed")
            {
                return state;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        return "Timeout";
    }

    private static async Task<string> ArgumentsAsync(TestDatabase database, string jobId)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Arguments FROM hangfire.Job WHERE Id = @Id;";
        command.Parameters.AddWithValue("@Id", long.Parse(jobId, System.Globalization.CultureInfo.InvariantCulture));
        return (string)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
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

/// <summary>What the sample jobs saw, for the assertions.</summary>
public sealed class JobLog
{
    public ConcurrentQueue<(TenantId Argument, TenantId? Scope, List<Guid> TenantsSeen)> Seen { get; } = new();

    public bool RanWithoutTenant { get; set; }

    public bool PlatformRan { get; set; }

    public TenantId? PlatformTenant { get; set; }
}

/// <summary>Sample jobs: one per tenant, one without a tenant argument (refused) and one platform job.</summary>
public sealed class SampleJob(SampleDbContext samples, JobLog log)
{
    public async Task SeeAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        var tenants = await samples.Records.IgnoreQueryFilters([TenantDbContext.TenantFilterName])
            .Select(record => record.TenantId)
            .Distinct()
            .ToListAsync(cancellationToken);
        log.Seen.Enqueue((tenantId, TenantScope.Current, [.. tenants.Select(tenant => tenant.Value)]));
    }

    public Task WithoutTenantAsync(Guid notATenant)
    {
        log.RanWithoutTenant = notATenant != Guid.Empty;
        return Task.CompletedTask;
    }

    [PlatformJob]
    public Task PlatformAsync()
    {
        log.PlatformRan = true;
        log.PlatformTenant = TenantScope.Current;
        return Task.CompletedTask;
    }
}
