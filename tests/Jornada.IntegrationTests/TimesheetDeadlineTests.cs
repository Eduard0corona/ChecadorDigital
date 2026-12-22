using System.Text.Json.Nodes;
using Hangfire;
using Hangfire.States;
using Hangfire.Storage;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Timesheets;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Integrity;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.WorkdayWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>TimesheetDeadlineJob</c> over SQL Server with the real chain (05 §9.2; RN-188, D14, D37; BLK-F1-028 part 28d-2). The week of Monday 8 March 2027 in
/// Mexico City is issued on the 16th at 06:00Z, and its term ends with the 21st there: the worker may answer until 05:59:59.999Z on the 22nd. From the next
/// millisecond a version still pending becomes <c>NoResponse</c>, never an acceptance, with the answer of the system, its entry <c>TimesheetAcknowledged</c>
/// and <see cref="TimesheetRespondedV1"/>, all in one transaction. A version superseded, already answered or of another tenant is left as it is, and the
/// log names no worker, week or version.
/// </summary>
public sealed class TimesheetDeadlineTests(SqlServerFixture sql)
{
    private static readonly LocalDate Monday = new(2027, 3, 8);

    private static readonly Instant Issued = Instant.FromUtc(2027, 3, 16, 6, 0);

    private static readonly Instant LastMillisecond = Instant.FromUtc(2027, 3, 22, 5, 59, 59) + Duration.FromMilliseconds(999);

    private static readonly Instant Expired = Instant.FromUtc(2027, 3, 22, 6, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-070")]
    public async Task RN_188_D14_a_pending_version_becomes_NoResponse_from_the_millisecond_after_its_term_with_one_answer_one_entry_and_one_event()
    {
        var (world, logs) = World();
        await using var database = await CreateAsync(world, logs);
        var v1 = await IssueAsync(database, world, TestDatabase.TenantA);

        // Its last millisecond still belongs to the worker: nothing.
        world.Now = LastMillisecond;
        await ExpireAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe("Pending");
        (await AnswersAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await EntriesAsync(database, TestDatabase.TenantA)).ShouldBe(0);

        // The next one: NoResponse, with the answer of the system over the hash of the version, for no user nor device.
        world.Now = Expired;
        await ExpireAsync(database, TestDatabase.TenantA);
        var version = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (version.Status, version.SupersededById, version.UpdatedAtUtc).ShouldBe(("NoResponse", (Guid?)null, (DateTime?)Expired.ToDateTimeUtc()));
        var answer = (await AnswersAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (answer.TimesheetId, answer.EmployeeId, answer.Response, answer.LedgerSeq, answer.RecordedAtUtc).ShouldBe((v1.Id, Ana, "NoResponse", 1L, Expired.ToDateTimeUtc()));
        answer.ContentSha256.ShouldBe(v1.ContentSha256);
        (answer.ObjectedDatesJson, answer.NoteId, answer.DeviceId, answer.IpCommitment, answer.ActorUserId, answer.ActorKind, answer.OnBehalfOfUserId)
            .ShouldBe(((string?)null, (Guid?)null, (Guid?)null, (byte[]?)null, (UserId?)null, "System", (UserId?)null));

        // Its entry: TimesheetAcknowledged with the body of 06 §5.3, its source the answer, the employer of the week; jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(database, Ana.Value);
        chain.Columns.ShouldBe([("TimesheetAcknowledged", answer.Id, Employer, Expired.ToDateTimeUtc())]);
        var body = PunchPipelineTests.BodyOf(chain.Entries[0]);
        JsonNode.DeepEquals(body, new JsonObject
        {
            ["timesheetId"] = v1.Id.ToString("D"),
            ["weekStart"] = "2027-03-08",
            ["version"] = 1,
            ["response"] = "NoResponse",
            ["contentSha256"] = Convert.ToBase64String(v1.ContentSha256).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
            ["objectedDates"] = null,
            ["deviceId"] = null,
        }).ShouldBeTrue(body.ToJsonString());
        ChainVerifier.Verify(TestDatabase.TenantA.Value, Ana.Value, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        (await RespondedAsync(database)).ShouldBe([(TestDatabase.TenantA.Value, new TimesheetRespondedV1(v1.Id, Ana, Monday, TimesheetResponseCode.NoResponse))]);
        JobLogs(logs).ShouldBe([(LogLevel.Information, Run(expired: 1, raced: 0, failed: 0))]);

        // A run an hour later: nothing new, and nothing to log.
        world.Now = Expired + Duration.FromHours(1);
        await ExpireAsync(database, TestDatabase.TenantA);
        (await AnswersAsync(database, TestDatabase.TenantA)).Count.ShouldBe(1);
        (await EntriesAsync(database, TestDatabase.TenantA)).ShouldBe(1);
        (await RespondedAsync(database)).Count.ShouldBe(1);
        JobLogs(logs).Count.ShouldBe(1);
        NamesNothing(logs, v1.Id, answer.Id);
    }

    [Fact]
    public async Task PA_028_26_a_termination_recorded_later_with_a_last_day_before_the_week_still_ends_its_term_chained_with_the_relation_that_covered_it()
    {
        // Hired on 1 March: the weeks of 1 and 8 March are issued. HR then records her last day on Friday 5 March (RF-ADM-015 accepts a past one) and a
        // rehire with another employer from 20 March, after the week: no date of the week of 8 March is placed any more, yet its version still becomes
        // NoResponse, chained with the employer of the relation that covered it, never the one before it (hired in 2020 with a third employer) nor the
        // rehire, which is the relation in force on the day the term ends (review of #501).
        var (world, logs) = World();
        world.Employment = (new LocalDate(2027, 3, 1), null);
        await using var database = await CreateAsync(world, logs);
        world.Now = Issued;
        await RunIssuingAsync(database, TestDatabase.TenantA);
        var versions = await VersionsAsync(database, TestDatabase.TenantA);
        versions.Count.ShouldBe(2);

        var before = Guid.Parse("0199c000-0000-7000-8000-0000000000e2");
        var rehire = Guid.Parse("0199c000-0000-7000-8000-0000000000e3");
        world.Employment = (new LocalDate(2027, 3, 1), new LocalDate(2027, 3, 5));
        world.OtherEmployments =
        [
            new EmploymentPeriod(Guid.Parse("0199c000-0000-7000-8000-0000000000c2"), before, new LocalDate(2020, 1, 1), new LocalDate(2027, 2, 26)),
            new EmploymentPeriod(Guid.Parse("0199c000-0000-7000-8000-0000000000c3"), rehire, new LocalDate(2027, 3, 20), null),
        ];
        world.Now = Expired;
        await ExpireAsync(database, TestDatabase.TenantA);

        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldAllBe(static version => version.Status == "NoResponse");
        var answers = await AnswersAsync(database, TestDatabase.TenantA);
        answers.Select(static answer => answer.TimesheetId).Order().ShouldBe(versions.Select(static version => version.Id).Order());
        var chain = await LedgerTests.ReadChainAsync(database, Ana.Value);
        chain.Columns.Select(static column => (column.Type, column.Employer)).ShouldBe([("TimesheetAcknowledged", Employer), ("TimesheetAcknowledged", Employer)]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, Ana.Value, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        JobLogs(logs).ShouldBe([(LogLevel.Information, Run(expired: 2, raced: 0, failed: 0))]);
        logs.Snapshot().ShouldAllBe(static log => log.Level < LogLevel.Warning);
    }

    [Fact]
    public async Task RN_188_a_version_superseded_before_its_term_ends_never_becomes_NoResponse_and_its_successor_does()
    {
        var (world, logs) = World();
        await using var database = await CreateAsync(world, logs);
        var v1 = await IssueAsync(database, world, TestDatabase.TenantA);
        world.Corrections = [new CorrectionOfDay(
            Guid.Parse("0199c000-0000-7000-8000-0000000004c1"), Wednesday, "ChangeTime", "Employee", "Accepted", null, null, null, null, null, null,
            UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000004b1")), At(20, 0), At(20, 0), null, null, [])];
        world.Now = Issued + Duration.FromHours(1);
        await RunIssuingAsync(database, TestDatabase.TenantA);

        world.Now = Expired;
        await ExpireAsync(database, TestDatabase.TenantA);
        var versions = await VersionsAsync(database, TestDatabase.TenantA);
        versions.Select(static version => (version.Version, version.Status)).ShouldBe([(1, "Superseded"), (2, "NoResponse")]);
        (versions[0].Id, versions[0].SupersededById).ShouldBe((v1.Id, (Guid?)versions[1].Id));
        (await AnswersAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().TimesheetId.ShouldBe(versions[1].Id);
        JobLogs(logs).ShouldBe([(LogLevel.Information, Run(expired: 1, raced: 0, failed: 0))]);
    }

    [Theory]
    [InlineData("Acknowledged")]
    [InlineData("Objected")]
    public async Task RN_188_a_version_the_worker_already_answered_is_left_as_it_is(string status)
    {
        var (world, logs) = World();
        await using var database = await CreateAsync(world, logs);
        var v1 = await IssueAsync(database, world, TestDatabase.TenantA);
        await SetStatusAsync(database, v1.Id, status);

        world.Now = Expired;
        await ExpireAsync(database, TestDatabase.TenantA);

        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe(status);
        (await AnswersAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await EntriesAsync(database, TestDatabase.TenantA)).ShouldBe(0);
        (await RespondedAsync(database)).ShouldBeEmpty();
        JobLogs(logs).ShouldBeEmpty();
    }

    [Fact]
    public async Task PA_028_16_an_answer_written_while_the_term_ends_wins_whole_and_the_end_of_the_term_rolls_back_whole()
    {
        // A writer that does not take the lock of the week answers after the job read the version and before it saves: the RowVersion of the version makes the
        // job lose, and its entry in the chain rolls back with its status and its answer.
        var (world, logs) = World();
        await using var database = await CreateAsync(world, logs);
        var v1 = await IssueAsync(database, world, TestDatabase.TenantA);
        var once = 1;
        world.WhilePlacing = () => Interlocked.Exchange(ref once, 0) == 1 ? SetStatusAsync(database, v1.Id, "Acknowledged") : Task.CompletedTask;

        world.Now = Expired;
        await ExpireAsync(database, TestDatabase.TenantA);

        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe("Acknowledged");
        (await AnswersAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await EntriesAsync(database, TestDatabase.TenantA)).ShouldBe(0);
        (await RespondedAsync(database)).ShouldBeEmpty();
        JobLogs(logs).ShouldBe([(LogLevel.Information, Run(expired: 0, raced: 1, failed: 0))]);
        NamesNothing(logs, v1.Id, v1.Id);
    }

    [Fact]
    public async Task Two_runs_at_once_take_turns_on_the_week_and_end_the_term_once()
    {
        var (world, logs) = World();
        await using var database = await CreateAsync(world, logs);
        var v1 = await IssueAsync(database, world, TestDatabase.TenantA);

        // Each reading of the placements waits, so both runs find the version pending unless one waits for the other on its lock.
        world.WhilePlacing = () => Task.Delay(100, Token);
        world.Now = Expired;
        await Task.WhenAll(ExpireAsync(database, TestDatabase.TenantA), ExpireAsync(database, TestDatabase.TenantA));

        (await AnswersAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().TimesheetId.ShouldBe(v1.Id);
        (await EntriesAsync(database, TestDatabase.TenantA)).ShouldBe(1);
        (await RespondedAsync(database)).Count.ShouldBe(1);
        var runs = JobLogs(logs);
        runs.Count(static run => run.Message == Run(expired: 1, raced: 0, failed: 0)).ShouldBe(1);
        runs.ShouldAllBe(static run => run.Message == Run(1, 0, 0) || run.Message == Run(0, 1, 0));
        logs.Snapshot().ShouldAllBe(static log => log.Level < LogLevel.Warning);
    }

    [Fact]
    public async Task The_end_of_a_term_waits_for_the_lock_of_the_week_that_the_issuing_takes_and_writes_nothing_while_another_holds_it()
    {
        // Another writer of the week (the issuing of a new version, from part 28e an answer) holds its lock past the wait of 10 s: the run writes nothing,
        // counts a failure by its code and the next run ends the term.
        var (world, logs) = World();
        await using var database = await CreateAsync(world, logs);
        await IssueAsync(database, world, TestDatabase.TenantA);
        world.Now = Expired;

        await using (var other = await database.OpenAsync(TestDatabase.TenantA))
        {
            await using var transaction = (Microsoft.Data.SqlClient.SqlTransaction)await other.BeginTransactionAsync(Token);
            await using var hold = other.CreateCommand();
            hold.Transaction = transaction;
            hold.CommandText = "EXEC sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction';";
            hold.Parameters.AddWithValue("@resource", TimesheetLocks.Week(TestDatabase.TenantA, Ana, Monday));
            await hold.ExecuteNonQueryAsync(Token);

            await ExpireAsync(database, TestDatabase.TenantA);
            (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe("Pending");
            (await AnswersAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
            JobLogs(logs).ShouldBe([
                (LogLevel.Warning, "The end of the term of a weekly summary failed (TimesheetExpiryBusy); the next run tries again."),
                (LogLevel.Information, Run(expired: 0, raced: 0, failed: 1)),
            ]);
        }

        world.Now += Duration.FromHours(1);
        await ExpireAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe("NoResponse");
    }

    [Fact]
    public async Task SEC_002_each_tenant_ends_only_the_terms_of_its_own_versions()
    {
        var (world, logs) = World();
        await using var database = await CreateAsync(world, logs);
        var a = await IssueAsync(database, world, TestDatabase.TenantA);
        await RunIssuingAsync(database, TestDatabase.TenantB);

        world.Now = Expired;
        await ExpireAsync(database, TestDatabase.TenantB);

        var b = (await VersionsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        (b.Status, (await AnswersAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().TimesheetId).ShouldBe(("NoResponse", b.Id));
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe("Pending");
        (await AnswersAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await EntriesAsync(database, TestDatabase.TenantA)).ShouldBe(0);
        (await RespondedAsync(database)).ShouldBe([(TestDatabase.TenantB.Value, new TimesheetRespondedV1(b.Id, Ana, Monday, TimesheetResponseCode.NoResponse))]);
        b.Id.ShouldNotBe(a.Id);
    }

    [Fact]
    public async Task A_command_that_fails_writes_nothing_is_logged_by_its_type_alone_and_the_next_run_ends_the_term()
    {
        var (world, logs) = World();
        await using var database = await CreateAsync(world, logs);
        var v1 = await IssueAsync(database, world, TestDatabase.TenantA);
        var throws = 1;
        world.WhilePlacing = () => Interlocked.Exchange(ref throws, 0) == 1 ? throw new InvalidOperationException("Ana, 2027-03-08") : Task.CompletedTask;

        world.Now = Expired;
        await ExpireAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe("Pending");
        (await AnswersAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        JobLogs(logs).ShouldBe([
            (LogLevel.Warning, "The end of the term of a weekly summary failed (InvalidOperationException); the next run tries again."),
            (LogLevel.Information, Run(expired: 0, raced: 0, failed: 1)),
        ]);
        logs.Snapshot().ShouldAllBe(static log => !log.Message.Contains("Ana") && !log.Message.Contains("2027-03-08"));

        world.Now += Duration.FromHours(1);
        await ExpireAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe("NoResponse");
        JobLogs(logs)[^1].ShouldBe((LogLevel.Information, Run(expired: 1, raced: 0, failed: 0)));
        NamesNothing(logs, v1.Id, v1.Id);
    }

    [Fact]
    public async Task A_failure_after_the_status_and_the_answer_are_saved_and_before_the_commit_leaves_the_version_pending_with_no_answer_no_entry_and_no_event()
    {
        var (world, logs) = World();
        var fault = new TimesheetIssuingTests.CommitFault();
        await using var database = await CreateAsync(world, logs, fault);
        await IssueAsync(database, world, TestDatabase.TenantA);

        world.Now = Expired;
        fault.Armed = true;
        await ExpireAsync(database, TestDatabase.TenantA);

        var version = (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (version.Status, version.UpdatedAtUtc).ShouldBe(("Pending", (DateTime?)null));
        (await AnswersAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await EntriesAsync(database, TestDatabase.TenantA)).ShouldBe(0);
        (await RespondedAsync(database)).ShouldBeEmpty();
        JobLogs(logs)[^1].ShouldBe((LogLevel.Information, Run(expired: 0, raced: 0, failed: 1)));

        fault.Armed = false;
        world.Now += Duration.FromHours(1);
        await ExpireAsync(database, TestDatabase.TenantA);
        (await VersionsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe("NoResponse");
        (await EntriesAsync(database, TestDatabase.TenantA)).ShouldBe(1);
    }

    [Fact]
    public async Task The_recurring_job_runs_every_hour_and_enqueues_one_run_per_tenant_in_operation_in_the_queue_default()
    {
        var (world, logs) = World();
        await using var database = await CreateAsync(world, logs, withJobs: true);
        await using (var scope = database.Services.CreateAsyncScope())
        {
            var client = new RecordingClient();
            var tenants = new FixedTenantDirectory(TestDatabase.TenantA, TestDatabase.TenantB);
            await ActivatorUtilities.CreateInstance<TimesheetDeadlineFanOut>(scope.ServiceProvider, tenants, client).RunAsync(Token);
            client.Created.Select(static created => (created.Job.Type, created.Job.Method.Name, created.Job.Queue, created.State.Name, created.Job.Args[0])).ShouldBe([
                (typeof(TimesheetDeadlineJob), nameof(TimesheetDeadlineJob.RunAsync), JornadaQueues.Default, EnqueuedState.StateName, (object)TestDatabase.TenantA),
                (typeof(TimesheetDeadlineJob), nameof(TimesheetDeadlineJob.RunAsync), JornadaQueues.Default, EnqueuedState.StateName, TestDatabase.TenantB),
            ]);
        }

        var schedule = database.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<TimesheetDeadlineSchedule>().ShouldHaveSingleItem();
        await schedule.StartAsync(Token);
        using var connection = database.Services.GetRequiredService<JobStorage>().GetConnection();
        var recurring = connection.GetRecurringJobs([TimesheetDeadlineSchedule.RecurringJobId]).ShouldHaveSingleItem();
        (recurring.Cron, recurring.Queue, recurring.TimeZoneId, recurring.Job.Type).ShouldBe(("0 * * * *", JornadaQueues.Default, "Etc/UTC", typeof(TimesheetDeadlineFanOut)));
    }

    private static (WorkdayWorld World, AnchorWorld.CapturedLogs Logs) World() =>
        (new WorkdayWorld
        {
            Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)],
            Employment = (Monday, null),
            Now = Issued,
        }, new AnchorWorld.CapturedLogs());

    private Task<TestDatabase> CreateAsync(WorkdayWorld world, AnchorWorld.CapturedLogs logs, TimesheetIssuingTests.CommitFault? fault = null, bool withJobs = false) =>
        TestDatabase.CreateAsync(sql, withAttendance: true, withOutbox: true, withLedger: true, withJobs: withJobs, configure: services =>
        {
            if (fault is not null)
            {
                services.AddSingleton<Jornada.Infrastructure.Persistence.ICommitParticipant>(fault);
            }

            services.AddLogging(builder => builder.AddProvider(logs));
            services.AddMetrics();
            if (withJobs)
            {
                services.AddJornadaJobServer(static options => options.WorkerCount = 1);
            }
            else
            {
                services.AddUnusedHangfire();
            }

            services.AddIntegrityModule();
            services.AddSingleton<IRegistrationRules>(new Subject());
            services.AddAttendanceModule();
            services.AddUnusedWorkdayReadServices();
            services.AddAttendanceWorker();
            services.AddOutboxDispatcher();
            services.AddSingleton<ITenantDirectory>(new FixedTenantDirectory(TestDatabase.TenantA));
            world.Register(services);
        });

    // The week of Monday 8 March issued in tenant A from the workday of Wednesday: its version 1, pending until the end of the 21st.
    private static async Task<VersionRow> IssueAsync(TestDatabase database, WorkdayWorld world, TenantId tenant)
    {
        world.Now = At(19, 0);
        using (TenantScope.Begin(tenant))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecalculateWorkdayCommand(Ana, Wednesday, "PunchRecorded"), Token);
            result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        }

        world.Now = Issued;
        await RunIssuingAsync(database, tenant);
        var v1 = (await VersionsAsync(database, tenant)).ShouldHaveSingleItem();
        v1.ResponseDueAtUtc.ShouldBe(LastMillisecond.ToDateTimeUtc());
        return v1;
    }

    private static async Task RunIssuingAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IssueTimesheetsJob>().RunAsync(tenant, Token);
    }

    private static async Task ExpireAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TimesheetDeadlineJob>().RunAsync(tenant, Token);
    }

    // What a writer that does not take the lock of the week would leave: the status of an answer of the worker.
    private static async Task SetStatusAsync(TestDatabase database, Guid version, string status)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE att.Timesheet SET Status = '{status}', UpdatedAtUtc = SYSUTCDATETIME() WHERE Id = '{version}';")).ShouldBe(1);
    }

    private static async Task<List<VersionRow>> VersionsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().Timesheets.AsNoTracking().OrderBy(static row => row.Version).ToListAsync(Token);
        return [.. rows.Select(static row => new VersionRow(row.Id, row.Version, row.ContentSha256, row.Status, row.ResponseDueAtUtc, row.SupersededById, row.UpdatedAtUtc))];
    }

    private static async Task<List<TimesheetAcknowledgementRecord>> AnswersAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().TimesheetAcknowledgements.AsNoTracking().ToListAsync(Token);
    }

    // The entries of the chains of the tenant, read through row-level security.
    private static async Task<int> EntriesAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM integ.LedgerEntry;";
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<List<(Guid Tenant, TimesheetRespondedV1 Event)>> RespondedAsync(TestDatabase database) =>
        [.. (await PunchPipelineTests.EventsAsync(database)).Where(static message => message.Type == nameof(TimesheetRespondedV1))
            .Select(static message => (message.TenantId, PunchPipelineTests.Read<TimesheetRespondedV1>(message)))];

    private static List<(LogLevel Level, string Message)> JobLogs(AnchorWorld.CapturedLogs logs) =>
        [.. logs.Snapshot().Where(static log => log.Message.Contains("TimesheetDeadlineJob", StringComparison.Ordinal) || log.Message.Contains("term of a weekly summary", StringComparison.Ordinal))];

    private static string Run(int expired, int raced, int failed) =>
        $"TimesheetDeadlineJob left {expired} weekly summaries without response (NoResponse, never an acceptance); {raced} were answered or superseded first by another writer; {failed} failed and wait for the next run.";

    // No log names the worker, the week, the version, the answer or a punch.
    private static void NamesNothing(AnchorWorld.CapturedLogs logs, Guid version, Guid answer) =>
        logs.Snapshot().ShouldAllBe(log =>
            !log.Message.Contains(Ana.Value.ToString(), StringComparison.OrdinalIgnoreCase)
            && !log.Message.Contains(version.ToString(), StringComparison.OrdinalIgnoreCase)
            && !log.Message.Contains(answer.ToString(), StringComparison.OrdinalIgnoreCase)
            && !log.Message.Contains("2027-03-08", StringComparison.Ordinal)
            && !log.Message.Contains(ClockIn.ToString(), StringComparison.OrdinalIgnoreCase));

    private sealed record VersionRow(Guid Id, int Version, byte[] ContentSha256, string Status, DateTime ResponseDueAtUtc, Guid? SupersededById, DateTime? UpdatedAtUtc);

    /// <summary>RN-241: Ana is subject to the register on every date.</summary>
    private sealed class Subject : IRegistrationRules
    {
        public Task<RegistrationObligation> GetObligationAsync(EmployerRegistrationProfile employer, LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<RegistrationSubjection> GetSubjectionAsync(
            EmployeeRegistrationProfile employee, IReadOnlyList<RegistrationExemptionRule> tenantExemptions, LocalDate day, CancellationToken cancellationToken) =>
            Task.FromResult(new RegistrationSubjection(false, [], [], []));
    }

    /// <summary>The jobs the fan-out created, and their state.</summary>
    private sealed class RecordingClient : IBackgroundJobClient
    {
        public List<(Hangfire.Common.Job Job, IState State)> Created { get; } = [];

        public string Create(Hangfire.Common.Job job, IState state)
        {
            Created.Add((job, state));
            return Created.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException();
    }
}
