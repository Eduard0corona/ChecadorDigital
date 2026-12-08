using System.Text.Json;
using Hangfire;
using Hangfire.Common;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.WorkdayWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The queue of recalculations (05 §9.2 and §11.2, 06 ENT-RecalcQueue, RN-223; BLK-F1-017 part 17c-2) over SQL Server: each
/// <see cref="WorkdayInputsChangedV1"/> queues its dates once per worker and date and enqueues a job of its tenant after its commit only when a date enters;
/// the job recalculates every date of its tenant and empties its queue, keeps a date queued again meanwhile, makes a date that fails wait longer each
/// time until it waits for a new change, frees what it did not finish when it is cut off, and never sees the queue of another tenant (SEC-002); in the
/// worker it runs on Hangfire in the queue <c>recalc</c>. Since BLK-F1-020 part 20h, an acceptance of the agreement of register
/// (<see cref="AgreementAcceptedV1"/>) queues the dates around it too.
/// </summary>
public sealed class RecalcQueueTests(SqlServerFixture sql)
{
    private static readonly LocalDate Monday = Wednesday.PlusDays(-2);

    private static readonly LocalDate Tuesday = Wednesday.PlusDays(-1);

    private static readonly LocalDate Thursday = Wednesday.PlusDays(1);

    private static readonly LocalDate Friday = Wednesday.PlusDays(2);

    private static readonly LocalDate Saturday = Wednesday.PlusDays(3);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_223_a_change_queues_each_of_its_dates_and_one_more_on_each_side_once_and_enqueues_a_job_of_its_tenant_after_its_commit_only_when_a_date_enters()
    {
        var world = new WorkdayWorld { Now = At(20, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        var committed = new List<int>();
        jobs.WhileEnqueuing = tenant => committed.Add(CommittedRows(database.ConnectionString, tenant));

        // From Tuesday to Thursday: Monday and Friday too, since a punch can move its workday to or from a date that a correction gave it, two days away.
        await ChangeAsync(database, TestDatabase.TenantA, Tuesday, Thursday);

        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBe([
            Row(Monday, At(20, 0)),
            Row(Tuesday, At(20, 0)),
            Row(Wednesday, At(20, 0)),
            Row(Thursday, At(20, 0)),
            Row(Friday, At(20, 0)),
        ]);
        jobs.Enqueued.ShouldBe([TestDatabase.TenantA]);
        committed.ShouldBe([5], "the job is enqueued once the rows are committed, so it never runs before them");

        // A change that overlaps: the dates already queued are queued again (later, and with their attempts back), the new one enters and enqueues a job.
        await SetAttemptsAsync(database, TestDatabase.TenantA, Wednesday, 3);
        world.Now = At(20, 5);
        await ChangeAsync(database, TestDatabase.TenantA, Wednesday, Friday);

        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBe([
            Row(Monday, At(20, 0)),
            Row(Tuesday, At(20, 5)),
            Row(Wednesday, At(20, 5)),
            Row(Thursday, At(20, 5)),
            Row(Friday, At(20, 5)),
            Row(Saturday, At(20, 5)),
        ]);
        jobs.Enqueued.ShouldBe([TestDatabase.TenantA, TestDatabase.TenantA]);
        committed.ShouldBe([5, 6]);

        // A change of dates that are all queued, in the same millisecond: each one is queued a millisecond later, and no job is enqueued.
        await ChangeAsync(database, TestDatabase.TenantA, Thursday, Friday);

        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBe([
            Row(Monday, At(20, 0)),
            Row(Tuesday, At(20, 5)),
            Row(Wednesday, At(20, 5) + Duration.FromMilliseconds(1)),
            Row(Thursday, At(20, 5) + Duration.FromMilliseconds(1)),
            Row(Friday, At(20, 5) + Duration.FromMilliseconds(1)),
            Row(Saturday, At(20, 5) + Duration.FromMilliseconds(1)),
        ]);
        jobs.Enqueued.Count.ShouldBe(2, "a job already enqueued takes them");
    }

    [Fact]
    public async Task RN_168_an_acceptance_of_the_agreement_queues_the_dates_around_it_and_a_decline_queues_nothing()
    {
        // Wednesday at 20:00 in Mexico City is Thursday at 02:00Z: the UTC date of the acceptance and the one before (Wednesday and Thursday), with one more on
        // each side, cover the workdays whose first punch can be at or after it, whatever their zone.
        var world = new WorkdayWorld { Now = At(20, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);

        await AnswerAgreementAsync(database, TestDatabase.TenantA, AgreementActionCode.Declined);

        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty("a decline never undoes an acceptance, so no workday changes with it");
        jobs.Enqueued.ShouldBeEmpty();

        // Delivered a day after it was published (a retry of the outbox): the dates come from the instant of the event, not from the hour of the delivery.
        var delivered = At(20, 0) + Duration.FromDays(1);
        await AnswerAgreementAsync(database, TestDatabase.TenantA, AgreementActionCode.Accepted, () => world.Now = delivered);

        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBe([
            .. new[] { Tuesday, Wednesday, Thursday, Friday }.Select(date =>
                (date.ToDateOnly(), AgreementAcceptedConsumer.Reason, delivered.ToDateTimeUtc(), (DateTime?)null, (short)0)),
        ]);
        jobs.Enqueued.ShouldBe([TestDatabase.TenantA]);
    }

    [Fact]
    public async Task RN_223_the_job_recalculates_every_queued_date_of_its_tenant_and_empties_its_queue()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        await ChangeAsync(database, TestDatabase.TenantA, Tuesday, Thursday);

        world.Now = At(20, 1);
        await RunJobAsync(database, TestDatabase.TenantA);

        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        var record = (await RecordsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem("only Wednesday has punches");
        (record.WorkdayDate, record.Revision, record.LastRecalcReason, record.CalculatedAtUtc, record.EffectiveMinutes)
            .ShouldBe((Wednesday.ToDateOnly(), 1, "PunchRecorded", At(20, 1).ToDateTimeUtc(), 480));
        (await RecalculatedAsync(database)).ShouldBe([(TestDatabase.TenantA.Value, "2027-03-10", 1)]);
        jobs.Scheduled.ShouldBeEmpty("nothing failed");
    }

    [Fact]
    public async Task A_date_queued_again_while_it_is_recalculated_is_kept_and_taken_again()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        await ChangeAsync(database, TestDatabase.TenantA, Wednesday, Wednesday);
        var reads = 0;
        world.WhileReading = async () =>
        {
            // A new change of the date arrives while its first calculation runs.
            if (++reads == 1)
            {
                await ChangeAsync(database, TestDatabase.TenantA, Wednesday, Wednesday);
            }
        };

        await RunJobAsync(database, TestDatabase.TenantA);

        reads.ShouldBe(6, "the job did not delete the three dates it held (Wednesday and the day on each side), since they changed meanwhile, and took them again");
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await RecordsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Revision.ShouldBe(1, "the second calculation found the same inputs");
        jobs.Enqueued.Count.ShouldBe(1, "the change of a date already queued enqueues nothing");
    }

    [Fact]
    public async Task A_date_that_fails_waits_longer_each_time_and_after_its_last_attempt_waits_for_a_change_of_its_inputs()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        await ChangeAsync(database, TestDatabase.TenantA, Wednesday, Wednesday);
        var reads = 0;
        world.WhileReading = () =>
        {
            reads++;
            throw new InvalidOperationException("TimeTracking does not answer.");
        };

        for (var attempt = 1; attempt <= RecalcQueuePolicy.MaxAttempts; attempt++)
        {
            await RunJobAsync(database, TestDatabase.TenantA);

            // Wednesday and the day on each side, each read once per attempt.
            reads.ShouldBe(3 * attempt);
            var rows = await QueueAsync(database, TestDatabase.TenantA);
            rows.Select(static row => row.Date).ShouldBe([Tuesday.ToDateOnly(), Wednesday.ToDateOnly(), Thursday.ToDateOnly()]);
            rows.Select(static row => row.Attempts).Distinct().ShouldHaveSingleItem().ShouldBe((short)attempt);
            if (attempt < RecalcQueuePolicy.MaxAttempts)
            {
                var until = world.Now + RecalcQueuePolicy.Backoff(attempt);
                rows.Select(static row => row.LockedUntil).Distinct().ShouldHaveSingleItem().ShouldBe(until.ToDateTimeUtc());
                jobs.Scheduled[^1].ShouldBe((TestDatabase.TenantA, until), "a job of the tenant takes them when their wait ends");

                // Before their wait ends no job takes them.
                world.Now = until - Duration.FromMilliseconds(1);
                await RunJobAsync(database, TestDatabase.TenantA);
                reads.ShouldBe(3 * attempt);
                world.Now = until;
            }
            else
            {
                rows.ShouldAllBe(row => row.LockedUntil == null, "no batch takes them anyway");
            }
        }

        jobs.Scheduled.Count.ShouldBe(RecalcQueuePolicy.MaxAttempts - 1, "no job is scheduled after its last attempt");
        world.Now += Duration.FromHours(5);
        await RunJobAsync(database, TestDatabase.TenantA);
        reads.ShouldBe(3 * RecalcQueuePolicy.MaxAttempts, "hours later no job takes them either");

        // A change gives them their attempts back and, since no job would take them, enqueues one as if they entered the queue.
        world.WhileReading = null;
        await ChangeAsync(database, TestDatabase.TenantA, Wednesday, Wednesday);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldAllBe(row => row.Attempts == 0);
        jobs.Enqueued.Count.ShouldBe(2);

        await RunJobAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await RecordsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Revision.ShouldBe(1);
    }

    [Fact]
    public async Task A_date_whose_recalculation_is_rejected_waits_like_one_that_fails()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        await AddEntryAsync(database, TestDatabase.TenantA, Wednesday, "Punch Recorded", At(20, 0));

        await RunJobAsync(database, TestDatabase.TenantA);

        var row = (await QueueAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem("a reason that is not a code is rejected by the command");
        (row.Attempts, row.LockedUntil).ShouldBe(((short)1, (DateTime?)At(20, 1).ToDateTimeUtc()));
        jobs.Scheduled.ShouldBe([(TestDatabase.TenantA, At(20, 1))]);
        (await RecordsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_run_cut_off_frees_the_dates_it_did_not_finish_so_the_next_run_takes_them_at_once()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);
        await ChangeAsync(database, TestDatabase.TenantA, Tuesday, Thursday);
        using var stop = new CancellationTokenSource();
        world.WhileReading = async () => await stop.CancelAsync();

        var thrown = await Should.ThrowAsync<Exception>(() => RunJobAsync(database, TestDatabase.TenantA, stop.Token));

        thrown.ShouldBeAssignableTo<OperationCanceledException>();
        var queue = await QueueAsync(database, TestDatabase.TenantA);
        queue.Count.ShouldBe(5, "the worker stopped during the first date");
        queue.ShouldAllBe(row => row.LockedUntil == null, "no date waits for the lease of a run that ended");

        world.WhileReading = null;
        await RunJobAsync(database, TestDatabase.TenantA);
        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await RecordsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().WorkdayDate.ShouldBe(Wednesday.ToDateOnly());
    }

    [Fact]
    public async Task SEC_002_the_queue_of_a_tenant_is_neither_seen_nor_taken_by_the_job_of_another()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        var jobs = new RecordingJobs();
        await using var database = await CreateAsync(world, jobs);

        // The same worker and dates in two tenants: each change queues its own rows and enqueues the job of its own tenant.
        await ChangeAsync(database, TestDatabase.TenantA, Tuesday, Thursday);
        world.Now = At(20, 1);
        await ChangeAsync(database, TestDatabase.TenantB, Wednesday, Wednesday);
        jobs.Enqueued.ShouldBe([TestDatabase.TenantA, TestDatabase.TenantB]);
        (await QueueAsync(database, TestDatabase.TenantB)).ShouldBe([Row(Tuesday, At(20, 1)), Row(Wednesday, At(20, 1)), Row(Thursday, At(20, 1))]);

        world.Now = At(20, 2);
        await RunJobAsync(database, TestDatabase.TenantA);

        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await QueueAsync(database, TestDatabase.TenantB)).ShouldBe(
            [Row(Tuesday, At(20, 1)), Row(Wednesday, At(20, 1)), Row(Thursday, At(20, 1))], "untouched: not taken, not held, no attempt");
        (await RecordsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();

        world.Now = At(20, 3);
        await RunJobAsync(database, TestDatabase.TenantB);
        (await QueueAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        (await RecordsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().CalculatedAtUtc.ShouldBe(At(20, 3).ToDateTimeUtc());
        (await RecordsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().CalculatedAtUtc.ShouldBe(At(20, 2).ToDateTimeUtc());
    }

    [Fact]
    [Trait("TST", "TST-051")]
    public async Task The_worker_runs_the_job_on_hangfire_in_the_queue_recalc_inside_the_tenant_of_its_argument()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        await using var database = await CreateAsync(world, jobs: null);

        await ChangeAsync(database, TestDatabase.TenantA, Wednesday, Wednesday);

        var monitoring = database.Services.GetRequiredService<JobStorage>().GetMonitoringApi();
        var enqueued = monitoring.EnqueuedJobs(JornadaQueues.Recalc, 0, 10).ShouldHaveSingleItem();
        (enqueued.Value.Job.Type, enqueued.Value.Job.Method.Name).ShouldBe((typeof(RecalculateWorkdaysJob), nameof(RecalculateWorkdaysJob.RunAsync)));
        (await ArgumentsAsync(database, enqueued.Key)).ShouldContain(TestDatabase.TenantA.Value.ToString("D"), Case.Insensitive);
        JobFilterProviders.Providers.GetFilters(enqueued.Value.Job).Select(static filter => filter.Instance).OfType<AutomaticRetryAttribute>()
            .ShouldHaveSingleItem("its own retries replace the global ones").DelaysInSeconds[0].ShouldBe(180);

        await using (await StartJobServerAsync(database))
        {
            (await WaitForFinalStateAsync(monitoring, enqueued.Key)).ShouldBe("Succeeded");
        }

        (await QueueAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await RecordsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Revision.ShouldBe(1);

        // A wait is scheduled in the same queue, for its instant.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<IWorkdayRecalculationJobs>().Schedule(TestDatabase.TenantA, At(21, 0));
        }

        var scheduled = monitoring.ScheduledJobs(0, 10).ShouldHaveSingleItem();
        (scheduled.Value.Job.Queue, scheduled.Value.EnqueueAt).ShouldBe((JornadaQueues.Recalc, At(21, 0).ToDateTimeUtc()));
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
            services.AddAttendanceWorker();
            services.AddOutboxDispatcher();
            services.AddSingleton<ITenantDirectory>(new FixedTenantDirectory());
            world.Register(services);
        });

    private static (DateOnly Date, string Reason, DateTime EnqueuedAt, DateTime? LockedUntil, short Attempts) Row(LocalDate date, Instant enqueuedAt) =>
        (date.ToDateOnly(), "PunchRecorded", enqueuedAt.ToDateTimeUtc(), null, 0);

    /// <summary>Publishes a change of the punches of Ana on those dates in a transaction of the tenant, and delivers it to its consumer.</summary>
    private static async Task ChangeAsync(TestDatabase database, TenantId tenant, LocalDate from, LocalDate to)
    {
        using (TenantScope.Begin(tenant))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
            (await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                outbox.Add(new WorkdayInputsChangedV1(Ana, from, to, WorkdayInputsChange.PunchRecorded));
                return Task.FromResult(Result.Success(0));
            }, Token)).IsSuccess.ShouldBeTrue();
        }

        await database.Services.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(Token);
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        (await context.Messages.AsNoTracking().Where(static m => m.Type == nameof(WorkdayInputsChangedV1) && m.ProcessedAtUtc == null)
            .Select(static m => m.LastError).ToListAsync(Token)).ShouldBeEmpty("every change was delivered");
    }

    /// <summary>Publishes an answer of Ana to a version of the agreement of her employer in a transaction of the tenant, and delivers it to its consumer.</summary>
    /// <summary>
    /// Publishes an answer of Ana to the agreement in a transaction and delivers it; <paramref name="beforeDelivery"/> runs between the two (a later hour).
    /// </summary>
    private static async Task AnswerAgreementAsync(TestDatabase database, TenantId tenant, AgreementActionCode action, Action? beforeDelivery = null)
    {
        using (TenantScope.Begin(tenant))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
            (await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                outbox.Add(new AgreementAcceptedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), Employer, Ana.Value, action));
                return Task.FromResult(Result.Success(0));
            }, Token)).IsSuccess.ShouldBeTrue();
        }

        beforeDelivery?.Invoke();
        await database.Services.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(Token);
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        (await context.Messages.AsNoTracking().Where(static m => m.Type == nameof(AgreementAcceptedV1) && m.ProcessedAtUtc == null)
            .Select(static m => m.LastError).ToListAsync(Token)).ShouldBeEmpty("every answer was delivered");
    }

    private static async Task RunJobAsync(TestDatabase database, TenantId tenant, CancellationToken? cancellationToken = null)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RecalculateWorkdaysJob>().RunAsync(tenant, cancellationToken ?? Token);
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

    private static async Task AddEntryAsync(TestDatabase database, TenantId tenant, LocalDate date, string reason, Instant enqueuedAt)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        context.RecalcQueue.Add(new RecalcQueueEntry { EmployeeId = Ana, WorkdayDate = date.ToDateOnly(), Reason = reason, EnqueuedAtUtc = enqueuedAt.ToDateTimeUtc() });
        await context.SaveChangesAsync(Token);
    }

    private static async Task SetAttemptsAsync(TestDatabase database, TenantId tenant, LocalDate date, short attempts)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE att.RecalcQueue SET Attempts = @attempts WHERE WorkdayDate = @date;";
        command.Parameters.AddWithValue("@attempts", attempts);
        command.Parameters.AddWithValue("@date", date.ToDateOnly());
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>The rows of the queue of the tenant that another connection sees, skipping the ones a transaction that has not committed holds.</summary>
    private static int CommittedRows(string connectionString, TenantId tenant)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            SELECT COUNT(*) FROM att.RecalcQueue WITH (READPAST);
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        return (int)command.ExecuteScalar()!;
    }

    /// <summary>The tenant, the date and the revision of each <see cref="WorkdayRecalculatedV1"/> in the outbox, in the order they were added.</summary>
    private static async Task<List<(Guid Tenant, string Date, int Revision)>> RecalculatedAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        var messages = await context.Messages.AsNoTracking().Where(static m => m.Type == nameof(WorkdayRecalculatedV1)).OrderBy(static m => m.Id).ToListAsync(Token);
        return [.. messages.Select(static message =>
        {
            using var payload = JsonDocument.Parse(message.PayloadJson);
            return (message.TenantId, payload.RootElement.GetProperty("workdayDate").GetString()!, payload.RootElement.GetProperty("revision").GetInt32());
        })];
    }

    private static async Task<string> ArgumentsAsync(TestDatabase database, string jobId)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Arguments FROM hangfire.Job WHERE Id = @Id;";
        command.Parameters.AddWithValue("@Id", long.Parse(jobId, System.Globalization.CultureInfo.InvariantCulture));
        return (string)(await command.ExecuteScalarAsync(Token))!;
    }

    // Only the server of Hangfire: the dispatcher of the outbox, the other hosted service, is driven by the tests.
    private static async Task<IAsyncDisposable> StartJobServerAsync(TestDatabase database)
    {
        var services = database.Services.GetServices<IHostedService>().Where(static service => service is not OutboxDispatcher).ToList();
        foreach (var service in services)
        {
            await service.StartAsync(Token);
        }

        return new HostedServices(services);
    }

    private static async Task<string> WaitForFinalStateAsync(Hangfire.Storage.IMonitoringApi monitoring, string jobId)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(30);
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            var state = monitoring.JobDetails(jobId)?.History.FirstOrDefault()?.StateName;
            if (state is "Succeeded" or "Failed")
            {
                return state;
            }

            await Task.Delay(100, Token);
        }

        return "Timeout";
    }

    /// <summary>What the consumer and the job asked of Hangfire.</summary>
    private sealed class RecordingJobs : IWorkdayRecalculationJobs
    {
        public List<TenantId> Enqueued { get; } = [];

        public List<(TenantId Tenant, Instant At)> Scheduled { get; } = [];

        /// <summary>Runs inside each enqueue, before it is recorded.</summary>
        public Action<TenantId>? WhileEnqueuing { get; set; }

        public void Enqueue(TenantId tenant)
        {
            WhileEnqueuing?.Invoke(tenant);
            Enqueued.Add(tenant);
        }

        public void Schedule(TenantId tenant, Instant at) => Scheduled.Add((tenant, at));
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
