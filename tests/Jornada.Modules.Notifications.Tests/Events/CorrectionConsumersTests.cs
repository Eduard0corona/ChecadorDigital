using Jornada.Application;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;
using static Jornada.Modules.Notifications.Tests.Events.CorrectionNotificationsTests;

namespace Jornada.Modules.Notifications.Tests.Events;

/// <summary>
/// The consumers of the events of the corrections (BLK-F1-021 part 21e-1) with their store and their recipients replaced: one notification per event
/// consumed, in the tenant of the event, and none, with a log that names no one, when the worker cannot read it. The store and the row-level security
/// over SQL Server are in <c>tests/Jornada.IntegrationTests/CorrectionNotificationsTests.cs</c>.
/// </summary>
public sealed class CorrectionConsumersTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 11, 13, 16, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Consumers => ["N-07", "N-08", "N-10"];

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task The_same_event_twice_leaves_one_notification(string catalogId)
    {
        var world = new World();
        var deliver = world.ConsumerOf(catalogId);

        await deliver(TenantA, Guid.CreateVersion7());
        await deliver(TenantA, Guid.CreateVersion7());

        world.Store.Writes.ShouldBe(2, "control: each delivery reached the store");
        world.Store.Stored.Count.ShouldBe(1, "the key of the notification is that of the event");
        world.Store.Stored.Single().Value.Definition.CatalogId.ShouldBe(catalogId);
        world.Store.Stored.Single().Value.Recipient.ShouldBe(Lupita);
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task The_same_event_in_another_tenant_is_another_notification_and_asks_for_its_recipient_there(string catalogId)
    {
        var world = new World();
        var deliver = world.ConsumerOf(catalogId);

        await deliver(TenantA, Guid.CreateVersion7());
        await deliver(TenantB, Guid.CreateVersion7());

        world.Store.Stored.Count.ShouldBe(2, "each tenant keeps its own (the key carries the tenant)");
        world.Recipients.AskedIn.ShouldBe([TenantA, TenantB], "the recipient is read in the tenant of each event (its scope)");
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task A_worker_who_cannot_read_it_gets_no_notification_and_the_log_names_no_one(string catalogId)
    {
        var world = new World { Recipient = null };

        await world.ConsumerOf(catalogId)(TenantA, Guid.CreateVersion7());

        world.Store.Writes.ShouldBe(0);
        var entry = world.Log.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Information);
        entry.EventId.ShouldBe(2102);
        entry.Message.ShouldEndWith($": {NotCreatedReason.NoRecipient}.");
        entry.ShouldNotCarryAnyIdOrDate();
    }

    [Fact]
    public async Task N08_a_worker_never_placed_on_a_work_site_gets_no_reminder_and_the_log_names_no_one()
    {
        var world = new World { Recipient = new WorkerRecipient(Lupita, TimeZone: null) };

        await world.ConsumerOf("N-08")(TenantA, Guid.CreateVersion7());

        world.Store.Writes.ShouldBe(0);
        var entry = world.Log.Entries.ShouldHaveSingleItem();
        entry.Message.ShouldEndWith($": {NotCreatedReason.NoTimeZone}.");
        entry.ShouldNotCarryAnyIdOrDate();

        world.Recipient = new WorkerRecipient(Lupita, "Mars/Olympus_Mons");
        await world.ConsumerOf("N-08")(TenantA, Guid.CreateVersion7());
        world.Store.Writes.ShouldBe(0, "a zone the database of zones does not know");
    }

    [Theory]
    [InlineData(CorrectionStatusCode.PendingApproval)]
    [InlineData(CorrectionStatusCode.Accepted)]
    public async Task A_correction_that_does_not_notify_the_worker_asks_for_no_one_and_writes_nothing(CorrectionStatusCode status)
    {
        var world = new World();
        var context = new IntegrationEventContext(Guid.CreateVersion7(), TenantA, Now);

        await new CorrectionProposedConsumer(world.Recipients, world.Store, world.Clock, world.Log.For<CorrectionProposedConsumer>())
            .HandleAsync(new(Correction, Worker, Workday, status), context, Token);
        await new CorrectionResolvedConsumer(world.Recipients, world.Store, world.Clock, world.Log.For<CorrectionResolvedConsumer>())
            .HandleAsync(new(Correction, Worker, Workday, status), context, Token);

        (world.Recipients.AskedIn.Count, world.Store.Writes, world.Log.Entries.Count).ShouldBe((0, 0, 0));
    }

    [Fact]
    public async Task The_notification_is_created_at_the_instant_of_the_clock_for_the_user_of_the_worker()
    {
        var world = new World();

        await world.ConsumerOf("N-07")(TenantA, Guid.CreateVersion7());

        world.Recipients.Asked.ShouldBe([(Worker, Now)], "the worker of the event, now");
        world.Store.LastNow.ShouldBe(Now);
    }

    /// <summary>The consumers of one test, with their store, their recipients, their clock and their log.</summary>
    private sealed class World
    {
        public FakeRecipients Recipients { get; } = new();

        public FakeStore Store { get; } = new();

        public RecordingLog Log { get; } = new();

        public IClock Clock { get; } = new FixedClock(Now);

        public WorkerRecipient? Recipient
        {
            get => Recipients.Answer;
            set => Recipients.Answer = value;
        }

        /// <summary>Delivers the event of <paramref name="catalogId"/> about the same correction, as a message of a tenant.</summary>
        public Func<TenantId, Guid, Task> ConsumerOf(string catalogId) => catalogId switch
        {
            "N-07" => (tenant, message) => new CorrectionProposedConsumer(Recipients, Store, Clock, Log.For<CorrectionProposedConsumer>())
                .HandleAsync(new(Correction, Worker, Workday, CorrectionStatusCode.PendingEmployee), Context(tenant, message), Token),
            "N-08" => (tenant, message) => new CorrectionReminderConsumer(Recipients, Store, Clock, Log.For<CorrectionReminderConsumer>())
                .HandleAsync(new(Correction, Worker, Workday, 3, DueAt), Context(tenant, message), Token),
            "N-10" => (tenant, message) => new CorrectionResolvedConsumer(Recipients, Store, Clock, Log.For<CorrectionResolvedConsumer>())
                .HandleAsync(new(Correction, Worker, Workday, CorrectionStatusCode.EmployerResolved), Context(tenant, message), Token),
            _ => throw new ArgumentOutOfRangeException(nameof(catalogId)),
        };

        private IntegrationEventContext Context(TenantId tenant, Guid message)
        {
            Recipients.CurrentTenant = tenant;
            return new IntegrationEventContext(message, tenant, Now);
        }
    }

    /// <summary>The recipients of Organization: the same worker in every tenant, or none; it records in which tenant it was asked.</summary>
    private sealed class FakeRecipients : IRecipientQueries
    {
        public WorkerRecipient? Answer { get; set; } = new(Lupita, "America/Mexico_City");

        public TenantId? CurrentTenant { get; set; }

        public List<TenantId> AskedIn { get; } = [];

        public List<(EmployeeId Employee, Instant At)> Asked { get; } = [];

        public ValueTask<WorkerRecipient?> FindWorkerAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken)
        {
            AskedIn.Add(CurrentTenant ?? throw new InvalidOperationException("Asked outside the tenant of an event."));
            Asked.Add((employee, at));
            return ValueTask.FromResult(Answer);
        }

        public ValueTask<UserId?> FindUserOfWorkerAsync(EmployeeId employee, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A consumer notifies the recipient; the user of any account is only for the data of the worker (D56).");

        public ValueTask<EmployerWorkerRecipients> ListWorkersOfEmployerAsync(
            Guid employer, Instant at, EmployeeId? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A consumer of the events of a correction notifies its worker, not those of an employer.");

        public ValueTask<UserId?> FindEscalationManagerAsync(EmployeeId employee, LocalDate workdayDate, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A consumer of the events of a correction notifies its worker, not a manager or HR.");

        public ValueTask<EscalationHrRecipients> ListEscalationHrAsync(
            EmployeeId employee, LocalDate workdayDate, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A consumer of the events of a correction notifies its worker, not a manager or HR.");

        public ValueTask<ObjectionCaseHrRecipients> ListObjectionCaseHrAsync(
            EmployeeId employee, LocalDate weekStart, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A consumer of the events of a correction notifies its worker, not HR of a case of objection.");
    }

    /// <summary>The store with the key of <c>notif.Notification</c>: a notification whose id exists is not written again.</summary>
    private sealed class FakeStore : INotificationWriter
    {
        public Dictionary<Guid, NotificationDraft> Stored { get; } = [];

        public int Writes { get; private set; }

        public Instant? LastNow { get; private set; }

        public Task<bool> WriteAsync(NotificationDraft draft, Instant now, CancellationToken cancellationToken)
        {
            Writes++;
            LastNow = now;
            return Task.FromResult(Stored.TryAdd(draft.Id, draft));
        }

        public Task<int> WriteAllAsync(IReadOnlyCollection<NotificationDraft> drafts, Instant now, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A notification of a correction has one recipient.");
    }

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}

/// <summary>A log that keeps what each entry says and the values it was given (its state), so a test can look for an id or a date in either.</summary>
internal sealed class RecordingLog
{
    public List<LogEntry> Entries { get; } = [];

    public ILogger<T> For<T>() => new Logger<T>(this);

    internal sealed record LogEntry(LogLevel Level, int EventId, string Message, IReadOnlyList<KeyValuePair<string, object?>> State)
    {
        /// <summary>Neither the text nor any value of the state is an id or a date of the event (SEC-047, PRV-029).</summary>
        public void ShouldNotCarryAnyIdOrDate()
        {
            var said = string.Join("\n", State.Select(static pair => $"{pair.Key}={pair.Value}").Prepend(Message));
            foreach (var value in new[] { Worker.Value.ToString(), Correction.ToString(), Lupita.Value.ToString(), "2026-11-12", "12/11", "17/11" })
            {
                said.ShouldNotContain(value, Case.Insensitive);
            }

            State.Where(static pair => pair.Key != "{OriginalFormat}").Select(static pair => pair.Value).ShouldAllBe(static value => value is Enum);
        }
    }

    private sealed class Logger<T>(RecordingLog log) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            IReadOnlyList<KeyValuePair<string, object?>> values = state is IReadOnlyList<KeyValuePair<string, object?>> pairs ? [.. pairs] : [];
            log.Entries.Add(new(logLevel, eventId.Id, formatter(state, exception), values));
        }
    }
}
