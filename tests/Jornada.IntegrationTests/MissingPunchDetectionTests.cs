using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.WorkdayWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>MissingPunchDetectionJob</c> (05 §9.2, RN-025 a; BLK-F1-017 part 17d-2) over SQL Server: an open workday whose deadline passed (the schedule of the
/// world ends at 18:00 and its grace is 2 h, so 20:00) is queued for its recalculation, which turns its missing exit into a <c>MissingPunch(ClockOut)</c>;
/// a date already queued keeps its attempts and its wait; a job of the tenant is enqueued only when a date entered or the queue has one to take now; each
/// tenant only queues its own workdays (SEC-002); the recurring job enqueues one per tenant in operation; and on a real Hangfire server the whole chain runs.
/// </summary>
public sealed class MissingPunchDetectionTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_025_a_an_open_workday_is_queued_once_its_deadline_passes_and_its_recalculation_turns_its_missing_exit_into_a_missing_punch()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(19, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var open = (await RecordsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (open.IsOpen, open.OpenUntilUtc).ShouldBe((true, (DateTime?)At(20, 0).ToDateTimeUtc()));

        // Before its deadline: nothing is queued and no job is enqueued.
        await DetectAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        jobs.Enqueued.ShouldBeEmpty();

        // At its deadline: queued with its reason, free and without attempts, and a job of the tenant.
        world.Now = At(20, 0);
        await DetectAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBe([(Wednesday.ToDateOnly(), MissingPunchDetectionJob.Reason, At(20, 0).ToDateTimeUtc(), (DateTime?)null, (short)0)]);
        jobs.Enqueued.ShouldBe([TestDatabase.TenantA]);

        // Its job closes it: incomplete, without a deadline, its exit missing, and the queue empty. The system creates no punch (P-2).
        world.Now = At(20, 1);
        await RunRecalculationAsync(database, TestDatabase.TenantA);
        var closed = (await RecordsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (closed.IsOpen, closed.IsIncomplete, closed.OpenUntilUtc, closed.LastRecalcReason).ShouldBe((false, true, (DateTime?)null, MissingPunchDetectionJob.Reason));
        var missing = (await MissingAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (missing.Id, missing.MissingType, missing.Status, missing.DetectedAtUtc)
            .ShouldBe((MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockOut, ClockIn), "ClockOut", AttendanceVocabulary.Open, At(20, 1).ToDateTimeUtc()));
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();

        // The next run finds nothing: nothing queued, nothing to take, no job.
        world.Now = At(20, 5);
        await DetectAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        jobs.Enqueued.Count.ShouldBe(1);
    }

    [Fact]
    public async Task RN_025_a_an_open_workday_without_its_deadline_is_queued_so_that_its_recalculation_writes_it()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(19, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        await RecalculateAsync(database, TestDatabase.TenantA);

        // The open workday without its deadline, as the code of the previous version writes it while both run (or as it was before the column).
        await ClearDeadlineAsync(database, TestDatabase.TenantA);
        (await RecordsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            record => record.IsOpen.ShouldBeTrue(), record => record.OpenUntilUtc.ShouldBeNull());

        // Before 20:00 it is queued anyway: no change of its inputs would recalculate it, and without a deadline no run would find it.
        world.Now = At(19, 5);
        await DetectAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBe([(Wednesday.ToDateOnly(), MissingPunchDetectionJob.Reason, At(19, 5).ToDateTimeUtc(), (DateTime?)null, (short)0)]);
        jobs.Enqueued.ShouldBe([TestDatabase.TenantA]);

        // Its recalculation writes the deadline (still open), and from then on it waits for it like any other.
        await RunRecalculationAsync(database, TestDatabase.TenantA);
        var open = (await RecordsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (open.IsOpen, open.OpenUntilUtc).ShouldBe((true, (DateTime?)At(20, 0).ToDateTimeUtc()));
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        world.Now = At(19, 10);
        await DetectAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        jobs.Enqueued.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_date_already_queued_keeps_its_attempts_and_its_wait_and_a_job_is_enqueued_only_while_the_queue_has_a_date_to_take()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(19, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        await RecalculateAsync(database, TestDatabase.TenantA);

        // A change queued it at 19:30 and its recalculation failed three times: it waits until 20:30.
        await AddEntryAsync(database, TestDatabase.TenantA, Wednesday, "PunchRecorded", At(19, 30));
        await SetEntryAsync(database, TestDatabase.TenantA, attempts: 3, lockedUntil: At(20, 30));
        var waiting = (Wednesday.ToDateOnly(), "PunchRecorded", At(19, 30).ToDateTimeUtc(), (DateTime?)At(20, 30).ToDateTimeUtc(), (short)3);

        // Its deadline passed, but the row is left as it is, and while it waits there is nothing to take.
        world.Now = At(20, 5);
        await DetectAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBe([waiting]);
        jobs.Enqueued.ShouldBeEmpty();

        // Its wait ended: still the same row, and now a job (the safety net of a job that could not be enqueued or scheduled).
        world.Now = At(20, 31);
        await DetectAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBe([waiting]);
        jobs.Enqueued.ShouldBe([TestDatabase.TenantA]);

        // It used all its attempts: it waits for a change of its inputs, and no job is enqueued for it.
        await SetEntryAsync(database, TestDatabase.TenantA, attempts: RecalcQueuePolicy.MaxAttempts, lockedUntil: null);
        await DetectAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Attempts.ShouldBe((short)RecalcQueuePolicy.MaxAttempts);
        jobs.Enqueued.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_expired_workdays_are_queued_in_batches_until_none_is_left_and_one_job_is_enqueued()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(19, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        await RecalculateAsync(database, TestDatabase.TenantA);
        await CopyRecordAsync(database, TestDatabase.TenantA, Wednesday.PlusDays(-2));
        await CopyRecordAsync(database, TestDatabase.TenantA, Wednesday.PlusDays(-1));

        world.Now = At(20, 0);
        await DetectAsync(database, TestDatabase.TenantA, batchSize: 1);

        (await QueueAsync(database, TestDatabase.TenantA)).Select(static entry => entry.Date)
            .ShouldBe([Wednesday.PlusDays(-2).ToDateOnly(), Wednesday.PlusDays(-1).ToDateOnly(), Wednesday.ToDateOnly()]);
        jobs.Enqueued.ShouldBe([TestDatabase.TenantA]);
    }

    [Fact]
    public async Task SEC_002_the_job_of_a_tenant_neither_sees_nor_queues_the_open_workdays_of_another()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(19, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        await RecalculateAsync(database, TestDatabase.TenantA);
        world.Now = At(20, 5);

        // Only tenant A has the workday: the job of B queues nothing anywhere and enqueues nothing.
        await DetectAsync(database, TestDatabase.TenantB);
        (await QueueAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        jobs.Enqueued.ShouldBeEmpty();

        // The same worker and date in B, open since 19:00 and queued by its own job: each tenant its own row and its own job.
        world.Now = At(19, 0);
        await RecalculateAsync(database, TestDatabase.TenantB);
        world.Now = At(20, 5);
        await DetectAsync(database, TestDatabase.TenantB);
        await DetectAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().Date.ShouldBe(Wednesday.ToDateOnly());
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Date.ShouldBe(Wednesday.ToDateOnly());
        jobs.Enqueued.ShouldBe([TestDatabase.TenantB, TestDatabase.TenantA]);
    }

    [Fact]
    public async Task The_recurring_job_enqueues_one_detection_per_tenant_in_operation_in_the_queue_default_each_with_its_tenant_as_argument()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true, configure: static services => services.AddLogging().AddPlatformModule());
        Guid[] tenants = [.. Enumerable.Range(1, 7).Select(static n => Guid.Parse($"0199c000-0000-7000-8000-00000000070{n}"))];
        string[] statuses = ["Trial", "Active", "Grace", "Suspended", "Cancelled", "Offboarding", "Purged"];
        foreach (var (tenant, status) in tenants.Zip(statuses))
        {
            await TestDatabase.AddTenantAsync(database.ConnectionString, tenant, status);
            await SetStatusAsync(database.ConnectionString, tenant, status);
        }

        var client = new RecordingClient();
        await using (var scope = database.Services.CreateAsyncScope())
        {
            await ActivatorUtilities.CreateInstance<MissingPunchDetectionFanOut>(scope.ServiceProvider, client).RunAsync(Token);
        }

        client.Created.Select(static created => (created.Job.Type, created.Job.Method.Name, created.Job.Queue, created.State.Name)).Distinct().ShouldBe([
            (typeof(MissingPunchDetectionJob), nameof(MissingPunchDetectionJob.RunAsync), JornadaQueues.Default, EnqueuedState.StateName),
        ]);
        client.Created.Select(static created => created.Job.Args[0]).ShouldBe([TenantId.From(tenants[0]), TenantId.From(tenants[1]), TenantId.From(tenants[2])]);
    }

    [Fact]
    [Trait("TST", "TST-051")]
    public async Task The_worker_registers_the_recurring_job_every_5_minutes_and_on_hangfire_it_runs_the_detection_of_each_tenant_inside_its_tenant()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(19, 0) };
        await using var database = await CreateAsync(world, jobs: null);
        await RecalculateAsync(database, TestDatabase.TenantA);
        world.Now = At(20, 5);

        await using (await StartJobServerAsync(database))
        {
            using var connection = database.Services.GetRequiredService<JobStorage>().GetConnection();
            var recurring = connection.GetRecurringJobs([MissingPunchDetectionSchedule.RecurringJobId]).ShouldHaveSingleItem();
            (recurring.Cron, recurring.Queue, recurring.TimeZoneId).ShouldBe(("*/5 * * * *", JornadaQueues.Default, "Etc/UTC"));
            (recurring.Job.Type, recurring.Job.Method.Name).ShouldBe((typeof(MissingPunchDetectionFanOut), nameof(MissingPunchDetectionFanOut.RunAsync)));

            var monitoring = database.Services.GetRequiredService<JobStorage>().GetMonitoringApi();
            var fanOut = ((IRecurringJobManagerV2)database.Services.GetRequiredService<IRecurringJobManager>()).TriggerJob(MissingPunchDetectionSchedule.RecurringJobId);
            (await WaitForFinalStateAsync(monitoring, fanOut)).ShouldBe("Succeeded");

            // The detection of tenant A ran in the queue default inside its tenant, and the recalculation it enqueued closed the workday.
            var detection = await WaitForJobAsync(monitoring, typeof(MissingPunchDetectionJob));
            (await WaitForFinalStateAsync(monitoring, detection)).ShouldBe("Succeeded");
            var details = monitoring.JobDetails(detection);
            details.History.Single(static state => state.StateName == EnqueuedState.StateName).Data["Queue"].ShouldBe(JornadaQueues.Default);
            details.Job.Args[0].ShouldBe(TestDatabase.TenantA);
            JobFilterProviders.Providers.GetFilters(details.Job).Select(static filter => filter.Instance).OfType<AutomaticRetryAttribute>()
                .ShouldHaveSingleItem("its own retries replace the global ones").Attempts.ShouldBe(0);

            (await WaitForFinalStateAsync(monitoring, await WaitForJobAsync(monitoring, typeof(RecalculateWorkdaysJob)))).ShouldBe("Succeeded");
        }

        (await MissingAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().MissingType.ShouldBe("ClockOut");
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
    }

    private Task<TestDatabase> CreateAsync(WorkdayWorld world, RecordingJobs? jobs) =>
        TestDatabase.CreateAsync(sql, withAttendance: true, withOutbox: true, withJobs: jobs is null, configure: services =>
        {
            services.AddLogging();
            services.AddMetrics();
            if (jobs is null)
            {
                services.AddJornadaJobServer(options =>
                {
                    options.WorkerCount = 1;
                    options.SchedulePollingInterval = TimeSpan.FromSeconds(1);
                });
            }
            else
            {
                services.AddUnusedHangfire();
                services.AddSingleton<IWorkdayRecalculationJobs>(jobs);
            }

            services.AddAttendanceModule();
            services.AddUnusedWorkdayReadServices();
            services.AddAttendanceWorker();
            services.AddOutboxDispatcher();
            services.AddSingleton<ITenantDirectory>(new FixedTenantDirectory(TestDatabase.TenantA));
            world.Register(services);
        });

    private static async Task RecalculateAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecalculateWorkdayCommand(Ana, Wednesday, "PunchRecorded"), Token);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
    }

    private static async Task DetectAsync(TestDatabase database, TenantId tenant, int? batchSize = null)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var job = batchSize is { } size
            ? new MissingPunchDetectionJob(
                scope.ServiceProvider.GetRequiredService<AttendanceDbContext>(),
                scope.ServiceProvider.GetRequiredService<IWorkdayRecalculationJobs>(),
                scope.ServiceProvider.GetRequiredService<IClock>(),
                NullLogger<MissingPunchDetectionJob>.Instance,
                scope.ServiceProvider.GetRequiredService<MissingPunchEscalator>()) { BatchSize = size }
            : scope.ServiceProvider.GetRequiredService<MissingPunchDetectionJob>();
        await job.RunAsync(tenant, Token);
    }

    private static async Task RunRecalculationAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RecalculateWorkdaysJob>().RunAsync(tenant, Token);
    }

    private static async Task<List<(DateOnly Date, string Reason, DateTime EnqueuedAt, DateTime? LockedUntil, short Attempts)>> QueueAsync(
        TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().RecalcQueue.AsNoTracking()
            .OrderBy(static entry => entry.WorkdayDate).ToListAsync(Token);
        rows.ShouldAllBe(static entry => entry.EmployeeId == Ana);
        return [.. rows.Select(static entry => (entry.WorkdayDate, entry.Reason, entry.EnqueuedAtUtc, entry.LockedUntilUtc, entry.Attempts))];
    }

    private static async Task<List<WorkdayRecord>> RecordsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().WorkdayRecords.AsNoTracking()
            .OrderBy(static row => row.WorkdayDate).ThenBy(static row => row.Ordinal).ToListAsync(Token);
    }

    private static async Task<List<MissingPunchRecord>> MissingAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().MissingPunches.AsNoTracking().ToListAsync(Token);
    }

    private static async Task AddEntryAsync(TestDatabase database, TenantId tenant, LocalDate date, string reason, Instant enqueuedAt)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        context.RecalcQueue.Add(new RecalcQueueEntry { EmployeeId = Ana, WorkdayDate = date.ToDateOnly(), Reason = reason, EnqueuedAtUtc = enqueuedAt.ToDateTimeUtc() });
        await context.SaveChangesAsync(Token);
    }

    private static async Task SetEntryAsync(TestDatabase database, TenantId tenant, short attempts, Instant? lockedUntil)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE att.RecalcQueue SET Attempts = @attempts, LockedUntilUtc = @lockedUntil;";
        command.Parameters.AddWithValue("@attempts", attempts);
        command.Parameters.Add("@lockedUntil", System.Data.SqlDbType.DateTime2).Value = lockedUntil is { } until ? until.ToDateTimeUtc() : DBNull.Value;
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>Copies the row of the workday of Wednesday of the tenant to another date, as another workday still open with the same deadline.</summary>
    private static async Task ClearDeadlineAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE att.WorkdayRecord SET OpenUntilUtc = NULL WHERE WorkdayDate = @date;";
        command.Parameters.AddWithValue("@date", Wednesday.ToDateOnly());
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static async Task CopyRecordAsync(TestDatabase database, TenantId tenant, LocalDate date)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @columns nvarchar(max) = (
                SELECT STRING_AGG(CONVERT(nvarchar(max), QUOTENAME(name)), N', ')
                FROM sys.columns
                WHERE object_id = OBJECT_ID(N'att.WorkdayRecord') AND is_computed = 0 AND system_type_id <> 189 AND name <> N'WorkdayDate');
            DECLARE @insert nvarchar(max) =
                N'INSERT INTO att.WorkdayRecord (' + @columns + N', WorkdayDate) SELECT ' + @columns + N', @to FROM att.WorkdayRecord WHERE WorkdayDate = @from;';
            EXEC sys.sp_executesql @insert, N'@from date, @to date', @from = @from, @to = @to;
            """;
        command.Parameters.AddWithValue("@from", Wednesday.ToDateOnly());
        command.Parameters.AddWithValue("@to", date.ToDateOnly());
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static async Task SetStatusAsync(string connectionString, Guid tenant, string status)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE plat.Tenant SET Status = @status WHERE Id = @id;";
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@id", tenant);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    // Only the server of Hangfire and the schedule of the recurring job: the dispatcher of the outbox, the other hosted service, is driven by the tests.
    private static async Task<IAsyncDisposable> StartJobServerAsync(TestDatabase database)
    {
        var services = database.Services.GetServices<IHostedService>().Where(static service => service is not OutboxDispatcher).ToList();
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

    /// <summary>What the detection asked of Hangfire.</summary>
    private sealed class RecordingJobs : IWorkdayRecalculationJobs
    {
        public List<TenantId> Enqueued { get; } = [];

        public void Enqueue(TenantId tenant) => Enqueued.Add(tenant);

        public void Schedule(TenantId tenant, Instant at) => throw new NotSupportedException();
    }

    /// <summary>The jobs the recurring job created, and their state.</summary>
    private sealed class RecordingClient : IBackgroundJobClient
    {
        public List<(Job Job, IState State)> Created { get; } = [];

        public string Create(Job job, IState state)
        {
            Created.Add((job, state));
            return Created.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException();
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
