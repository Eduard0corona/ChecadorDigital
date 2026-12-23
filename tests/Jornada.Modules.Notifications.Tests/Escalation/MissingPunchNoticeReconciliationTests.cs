using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Escalation;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Escalation;

/// <summary>
/// The pure parts of the reconciliation of the notices of escalated missing punches (BLK-F1-021 part 21g-2; RN-025 "Conciliación", D59): its checkpoints,
/// the windows of its three parts, its switch and limits, its schedule and its fan-out. The runs over SQL Server are in
/// <c>Jornada.IntegrationTests.MissingPunchNoticeReconciliationTests</c>.
/// </summary>
public sealed class MissingPunchNoticeReconciliationTests
{
    private static readonly TenantId TenantA = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a1"));
    private static readonly TenantId TenantB = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000b2"));
    private static readonly Guid Occurrence = Guid.Parse("0199c000-0000-7000-8000-0000000000e3");
    private static readonly Instant Cutoff = Instant.FromUtc(2026, 12, 3, 18, 0);
    private static readonly Duration Margin = Duration.FromMinutes(15);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void A_checkpoint_is_exactly_the_instant_and_the_occurrence_of_the_last_one_processed()
    {
        var position = new EscalatedOccurrenceCursor(Instant.FromUtc(2026, 12, 3, 17, 59, 59) + Duration.FromMilliseconds(123), Occurrence);

        var json = ReconciliationCheckpoint.Write(position);

        json.ShouldBe("""{"escalatedAt":"2026-12-03T17:59:59.123Z","occurrenceId":"0199c000-0000-7000-8000-0000000000e3"}""");
        json.Length.ShouldBeLessThanOrEqualTo(NotificationsVocabulary.CheckpointMaxLength);
        ReconciliationCheckpoint.Read(json).ShouldBe(position);
        ReconciliationCheckpoint.Read(null).ShouldBeNull("no checkpoint: the part starts at the start of its window");
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{"escalatedAt":"2026-12-03T17:59:59Z"}""")]
    [InlineData("""{"escalatedAt":"2026-12-03T17:59:59Z","occurrenceId":"0199c000-0000-7000-8000-0000000000e3","employeeId":"x"}""")]
    [InlineData("""{"escalatedAt":"yesterday","occurrenceId":"0199c000-0000-7000-8000-0000000000e3"}""")]
    [InlineData("""{"escalatedAt":"2026-12-03T17:59:59Z","occurrenceId":"Ana"}""")]
    [InlineData("""{"escalatedAt":1,"occurrenceId":"0199c000-0000-7000-8000-0000000000e3"}""")]
    [InlineData("""not json""")]
    public void A_checkpoint_that_is_anything_else_is_refused(string json) =>
        Should.Throw<FormatException>(() => ReconciliationCheckpoint.Read(json));

    [Fact]
    public void The_initial_part_reads_everything_before_the_cutoff_and_the_periodic_part_from_a_margin_before_it_to_a_margin_before_now()
    {
        ReconciliationWindows.Initial(Cutoff).ShouldBe(new Interval(null, Cutoff));

        ReconciliationWindows.Periodic(Cutoff, Cutoff, Margin).ShouldBeNull("at the cutoff, now − margin is not after cutoff − margin");
        ReconciliationWindows.Periodic(Cutoff, Cutoff + Duration.FromMilliseconds(1), Margin)
            .ShouldBe(new Interval(Cutoff - Margin, Cutoff - Margin + Duration.FromMilliseconds(1)));
        ReconciliationWindows.Periodic(Cutoff, Cutoff + Duration.FromHours(1), Margin)
            .ShouldBe(new Interval(Cutoff - Margin, Cutoff + Duration.FromMinutes(45)));
        ReconciliationWindows.Periodic(Cutoff, Cutoff - Duration.FromHours(1), Margin).ShouldBeNull("a clock behind the cutoff reads nothing");
    }

    [Fact]
    public void A_pass_of_the_backup_has_no_lower_bound_and_ends_at_the_end_of_the_previous_pass_or_at_the_cutoff()
    {
        ReconciliationWindows.Backup(Cutoff, null).ShouldBe(new Interval(null, Cutoff));
        var previous = Cutoff + Duration.FromHours(5);
        ReconciliationWindows.Backup(Cutoff, previous).ShouldBe(new Interval(null, previous));
        ReconciliationWindows.Backup(Cutoff, previous).HasStart.ShouldBeFalse();
    }

    [Fact]
    public void The_reconciliation_is_off_without_configuration_with_a_margin_of_15_minutes_and_its_limits()
    {
        var options = Bound(null);

        (options.Enabled, options.Margin, options.PageSize, options.PeriodicPagesPerRun, options.BackupPagesPerRun, options.RetriesPerRun)
            .ShouldBe((false, TimeSpan.FromMinutes(15), 100, 10, 10, 100));
        options.MarginDuration.ShouldBe(Margin);
    }

    [Fact]
    public void Its_settings_bind_from_the_section()
    {
        var options = Bound(new()
        {
            ["Notifications:MissingPunchReconciliation:Enabled"] = "true",
            ["Notifications:MissingPunchReconciliation:Margin"] = "00:30:00",
            ["Notifications:MissingPunchReconciliation:PageSize"] = "200",
            ["Notifications:MissingPunchReconciliation:PeriodicPagesPerRun"] = "3",
            ["Notifications:MissingPunchReconciliation:BackupPagesPerRun"] = "4",
            ["Notifications:MissingPunchReconciliation:RetriesPerRun"] = "50",
        });

        (options.Enabled, options.Margin, options.PageSize, options.PeriodicPagesPerRun, options.BackupPagesPerRun, options.RetriesPerRun)
            .ShouldBe((true, TimeSpan.FromMinutes(30), 200, 3, 4, 50));
    }

    [Theory]
    [InlineData("Margin", "00:00:30")]
    [InlineData("Margin", "1.00:00:01")]
    [InlineData("Margin", "-00:15:00")]
    [InlineData("PageSize", "-7")]
    [InlineData("PageSize", "201")]
    [InlineData("PeriodicPagesPerRun", "-7")]
    [InlineData("BackupPagesPerRun", "1001")]
    [InlineData("RetriesPerRun", "10001")]
    public void A_wrong_setting_stops_the_worker_on_or_off_and_its_message_names_the_setting_and_never_its_value(string key, string value)
    {
        foreach (var enabled in new[] { "true", "false" })
        {
            var refused = Should.Throw<OptionsValidationException>(
                () => Bound(new()
                {
                    ["Notifications:MissingPunchReconciliation:Enabled"] = enabled,
                    [$"Notifications:MissingPunchReconciliation:{key}"] = value,
                }),
                "ValidateOnStart: the worker does not start");

            refused.Message.ShouldContain($"Notifications:MissingPunchReconciliation:{key}");
            refused.Message.ShouldNotContain(value);
        }
    }

    [Fact]
    public async Task Off_the_worker_removes_the_recurring_job_and_on_it_registers_it_hourly_in_utc_in_the_queue_notifications_and_runs_it_once_at_start()
    {
        var off = new RecordingRecurringJobs();
        await new MissingPunchNoticeReconciliationSchedule(off, Options.Create(new MissingPunchReconciliationOptions()),
            NullLogger<MissingPunchNoticeReconciliationSchedule>.Instance).StartAsync(Token);
        off.Removed.ShouldBe([MissingPunchNoticeReconciliationSchedule.RecurringJobId], "an earlier start with the switch on may have registered it");
        off.Added.ShouldBeEmpty();
        off.Triggered.ShouldBeEmpty();

        var on = new RecordingRecurringJobs();
        await new MissingPunchNoticeReconciliationSchedule(on, Options.Create(new MissingPunchReconciliationOptions { Enabled = true }),
            NullLogger<MissingPunchNoticeReconciliationSchedule>.Instance).StartAsync(Token);
        var (id, job, cron, options) = on.Added.ShouldHaveSingleItem();
        (id, cron, options.TimeZone.Id, job.Queue)
            .ShouldBe((MissingPunchNoticeReconciliationSchedule.RecurringJobId, "0 * * * *", "Etc/UTC", JornadaQueues.Notifications));
        (job.Type, job.Method.Name).ShouldBe((typeof(MissingPunchNoticeReconciliationFanOut), nameof(MissingPunchNoticeReconciliationFanOut.RunAsync)));
        on.Triggered.ShouldBe([MissingPunchNoticeReconciliationSchedule.RecurringJobId], "as soon as possible after the deployment");
        on.Removed.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_fan_out_enqueues_one_run_per_tenant_in_operation_with_its_tenant_in_the_queue_notifications_and_none_with_the_switch_off()
    {
        var client = new RecordingClient();
        (await new MissingPunchNoticeReconciliationFanOut(new Tenants(TenantA, TenantB), client,
            Options.Create(new MissingPunchReconciliationOptions { Enabled = true })).RunAsync(Token)).ShouldBe(2);
        client.Created.Select(static created => (created.Job.Type, created.Job.Args[0], created.Job.Queue)).ShouldBe(
        [
            (typeof(MissingPunchNoticeReconciliationJob), TenantA, JornadaQueues.Notifications),
            (typeof(MissingPunchNoticeReconciliationJob), TenantB, JornadaQueues.Notifications),
        ]);
        client.Created.ShouldAllBe(static created => created.State is EnqueuedState);

        var off = new RecordingClient();
        (await new MissingPunchNoticeReconciliationFanOut(new Tenants(TenantA), off,
            Options.Create(new MissingPunchReconciliationOptions())).RunAsync(Token)).ShouldBe(0);
        off.Created.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_run_enqueued_before_the_switch_was_turned_off_reads_and_writes_nothing()
    {
        var job = new MissingPunchNoticeReconciliationJob(
            UnreachableContext(),
            new NoUnitOfWork(),
            new NoAttendance(),
            new NoDelivery(),
            new FixedClock(Cutoff),
            Options.Create(new MissingPunchReconciliationOptions()),
            NullLogger<MissingPunchNoticeReconciliationJob>.Instance);

        (await job.RunAsync(TenantA, Token)).ShouldBe(ReconciliationRun.NotRun);
    }

    [Fact]
    public void The_code_of_a_failed_run_is_the_name_of_the_type_of_its_exception_never_its_message()
    {
        MissingPunchNoticeReconciliationJob.ErrorCode(new InvalidOperationException("Ana Pérez, server sql-1")).ShouldBe("InvalidOperationException");
        MissingPunchNoticeReconciliationJob.ErrorCode(new DbUpdateConcurrencyException("x")).ShouldBe("DbUpdateConcurrencyException");
        MissingPunchNoticeReconciliationJob.ErrorCode(new FailureOfAVeryLongNameThatGoesOnAndOnBeyondTheSixtyFourCharactersOfTheColumnException())
            .ShouldSatisfyAllConditions(
                static code => code.Length.ShouldBe(NotificationsVocabulary.LastErrorCodeLength),
                static code => code.ShouldStartWith("FailureOfAVeryLongName"),
                static code => code.ShouldAllBe(static character => char.IsAsciiLetterOrDigit(character)));
    }

    [Fact]
    public void A_tally_counts_what_each_delivery_did_and_adds_up_the_parts()
    {
        var tally = (ReconciliationTally.None with { Read = 5 })
            .With(EscalationDeliveryOutcome.Delivered)
            .With(EscalationDeliveryOutcome.Unroutable)
            .With(EscalationDeliveryOutcome.Closed)
            .With(EscalationDeliveryOutcome.Unchanged)
            .WithFailure();

        tally.ShouldBe(new ReconciliationTally(Read: 5, Delivered: 1, Unroutable: 1, Closed: 1, Failed: 1));
        tally.Plus(tally).ShouldBe(new ReconciliationTally(10, 2, 2, 2, 2));
        new ReconciliationRun(ReconciliationStatus.Ran, tally, tally, ReconciliationTally.None, tally, false, false).Total.ShouldBe(new ReconciliationTally(15, 3, 3, 3, 3));
    }

    [Fact]
    public void An_occurrence_the_reconciliation_read_becomes_the_notice_of_its_event_with_the_category_it_gives()
    {
        var occurrence = new EscalatedOccurrence(
            Guid.CreateVersion7(), Occurrence, EmployeeId.From(Guid.CreateVersion7()), new LocalDate(2026, 11, 12), MissingPunchKind.ClockOut,
            Instant.FromUtc(2026, 11, 13, 4, 0), Instant.FromUtc(2026, 11, 15, 4, 0));

        EscalatedMissingPunch.Of(occurrence, MissingPunchRecipient.Hr).ShouldBe(new EscalatedMissingPunch(
            occurrence.OccurrenceId, occurrence.MissingPunchId, occurrence.EmployeeId, occurrence.WorkdayDate, occurrence.Kind, MissingPunchRecipient.Hr));
    }

    private static MissingPunchReconciliationOptions Bound(Dictionary<string, string?>? configuration)
    {
        var services = new ServiceCollection();
        if (configuration is not null)
        {
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
        }

        services.AddNotificationsWorker();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<MissingPunchReconciliationOptions>>().Value;
    }

    private static NotificationsDbContext UnreachableContext() =>
        new(new DbContextOptionsBuilder<NotificationsDbContext>().UseSqlServer("Server=unreachable.invalid;Connect Timeout=1").Options, new NoTenant());

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }

    private sealed class NoTenant : ITenantContext
    {
        public TenantId? TenantId => null;
    }

    private sealed class NoUnitOfWork : IUnitOfWork
    {
        public Task<Result<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<Result<T>>> action, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A run with the switch off opens no transaction.");
    }

    private sealed class NoAttendance : IAttendanceQueries
    {
        public ValueTask<IReadOnlyList<AttendanceDay>> GetAttendanceDaysAsync(EmployeeId employee, DateInterval dates, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<WorkdayForExport>> GetWorkdaysForExportAsync(EmployeeId employee, DateInterval dates, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EscalatedOccurrencePage> ListEscalatedOccurrencesAsync(
            Interval escalated, EscalatedOccurrenceCursor? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A run with the switch off reads no occurrence.");

        public ValueTask<EscalatedOccurrenceState> GetEscalatedOccurrenceAsync(Guid occurrence, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class NoDelivery : IEscalationNoticeDelivery
    {
        public Task<EscalationDeliveryOutcome> DeliverAsync(EscalatedMissingPunch occurrence, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<EscalationDeliveryOutcome> DeliverRecoveredAsync(EscalatedOccurrence occurrence, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A run with the switch off delivers nothing.");

        public Task<EscalationDeliveryOutcome> RetryAsync(Guid occurrence, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A run with the switch off retries nothing.");
    }

    private sealed class Tenants(params TenantId[] tenants) : ITenantDirectory
    {
        public Task<IReadOnlyList<TenantId>> ListOperatingAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TenantId>>(tenants);

        public Task<IReadOnlyList<OperatingTenant>> ListOperatingWithZonesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<TenantId>> ListWithLedgerAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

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

    private sealed class RecordingRecurringJobs : IRecurringJobManager
    {
        public List<(string Id, Job Job, string Cron, RecurringJobOptions Options)> Added { get; } = [];

        public List<string> Removed { get; } = [];

        public List<string> Triggered { get; } = [];

        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options) => Added.Add((recurringJobId, job, cronExpression, options));

        public void Trigger(string recurringJobId) => Triggered.Add(recurringJobId);

        public void RemoveIfExists(string recurringJobId) => Removed.Add(recurringJobId);
    }

    private sealed class FailureOfAVeryLongNameThatGoesOnAndOnBeyondTheSixtyFourCharactersOfTheColumnException : Exception;
}
