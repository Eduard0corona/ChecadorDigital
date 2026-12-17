using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Jornada.Application;
using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Notifications.Email;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Email;

/// <summary>
/// The jobs of e-mail around the flag (D58; BLK-F1-021 part 21f): off, nothing is registered, enqueued, read or sent; on, the fan-out enqueues one run per
/// tenant in the queue <c>notifications</c> every minute. And the metric of the latency of a delivery (05 §10.2 step 6; RNF-021; TST-115). What the run does
/// in SQL is in <c>tests/Jornada.IntegrationTests/EmailDeliveryJobTests.cs</c>.
/// </summary>
public sealed class EmailDeliveryJobsTests
{
    private static readonly TenantId TenantA = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a1"));
    private static readonly TenantId TenantB = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000b2"));

    private static readonly EmailDeliveryOptions On = new()
    {
        Enabled = true,
        Endpoint = new Uri("https://acs.example.com"),
        SenderAddress = "no-responder@example.com",
        WebOrigin = new Uri("https://app.example.mx"),
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Off_the_worker_removes_the_recurring_job_and_on_it_registers_it_every_minute_in_utc_in_the_queue_notifications()
    {
        var off = new RecordingRecurringJobs();
        await new EmailDeliverySchedule(off, Options.Create(new EmailDeliveryOptions()), NullLogger<EmailDeliverySchedule>.Instance).StartAsync(Token);
        off.Removed.ShouldBe([EmailDeliverySchedule.RecurringJobId], "an earlier start with e-mail on may have registered it");
        off.Added.ShouldBeEmpty();

        var on = new RecordingRecurringJobs();
        await new EmailDeliverySchedule(on, Options.Create(On), NullLogger<EmailDeliverySchedule>.Instance).StartAsync(Token);
        var (id, job, cron, options) = on.Added.ShouldHaveSingleItem();
        (id, cron, options.TimeZone.Id, job.Queue).ShouldBe((EmailDeliverySchedule.RecurringJobId, "* * * * *", "Etc/UTC", JornadaQueues.Notifications));
        (job.Type, job.Method.Name).ShouldBe((typeof(EmailDeliveryFanOut), nameof(EmailDeliveryFanOut.RunAsync)));
        on.Removed.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_fan_out_enqueues_one_run_per_tenant_in_operation_with_its_tenant_in_the_queue_notifications_and_none_with_email_off()
    {
        var client = new RecordingClient();
        (await new EmailDeliveryFanOut(new Tenants(TenantA, TenantB), client, Options.Create(On)).RunAsync(Token)).ShouldBe(2);
        client.Created.Select(static created => (created.Job.Type, created.Job.Args[0], created.Job.Queue))
            .ShouldBe([(typeof(EmailDeliveryJob), TenantA, JornadaQueues.Notifications), (typeof(EmailDeliveryJob), TenantB, JornadaQueues.Notifications)]);
        client.Created.ShouldAllBe(static created => created.State is EnqueuedState);

        var off = new RecordingClient();
        (await new EmailDeliveryFanOut(new Tenants(TenantA), off, Options.Create(new EmailDeliveryOptions())).RunAsync(Token)).ShouldBe(0);
        off.Created.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_run_enqueued_before_email_was_turned_off_reads_nothing_and_sends_nothing()
    {
        var sender = new CountingSender();
        var job = new EmailDeliveryJob(
            UnreachableContext(),
            new NoAddresses(),
            sender,
            new FixedClock(Instant.FromUtc(2026, 12, 14, 18, 0)),
            Options.Create(new EmailDeliveryOptions()),
            NullLogger<EmailDeliveryJob>.Instance);

        (await job.RunAsync(TenantA, Token)).ShouldBe(EmailRun.NotRun);
        sender.Sent.ShouldBe(0);
    }

    [Fact]
    [Trait("TST", "TST-115")]
    public void The_latency_of_a_delivery_is_measured_by_channel_and_event_from_its_delivery_to_its_acceptance_and_carries_nothing_else()
    {
        using var latency = new MetricCollector<double>(JornadaTelemetry.Meter, NotificationDeliveryMetrics.LatencyName);
        var delivered = Instant.FromUtc(2026, 12, 14, 18, 0);

        NotificationDeliveryMetrics.RecordEmail("CorrectionProposed", delivered, delivered + Duration.FromMilliseconds(1_250));

        var measurement = latency.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Value.ShouldBe(1_250d);
        measurement.Tags.ToDictionary(static tag => tag.Key, static tag => tag.Value)
            .ShouldBe(new Dictionary<string, object?> { ["channel"] = "email", ["notification.event"] = "CorrectionProposed" });
        measurement.Tags.Keys.ShouldAllBe(static key => JornadaTelemetry.AllowedTagNames.Contains(key));
        latency.Instrument!.Unit.ShouldBe("ms");
    }

    /// <summary>A context that never connects: a run with e-mail off never opens it.</summary>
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

    private sealed class NoAddresses : IAccountEmailAddresses
    {
        public ValueTask<IReadOnlyDictionary<UserId, string>> FindConfirmedAsync(IReadOnlyCollection<UserId> users, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A run with e-mail off reads no address.");
    }

    private sealed class CountingSender : IEmailSender
    {
        public int Sent { get; private set; }

        public Task<EmailReceipt> SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
        {
            Sent++;
            return Task.FromResult(new EmailReceipt(Domain.Delivery.EmailOutcome.Accepted, "id"));
        }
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

        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options) => Added.Add((recurringJobId, job, cronExpression, options));

        public void Trigger(string recurringJobId) => throw new NotSupportedException();

        public void RemoveIfExists(string recurringJobId) => Removed.Add(recurringJobId);
    }
}
