using Jornada.Application;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Templates;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;
using static Jornada.Modules.Notifications.Tests.Events.CorrectionNotificationsTests;
using static Jornada.Modules.Notifications.Tests.Events.RecordNotificationsTests;

namespace Jornada.Modules.Notifications.Tests.Events;

/// <summary>
/// The consumers of N-12, N-14 and N-25 (BLK-F1-021 part 21e-2) with their store and their recipients replaced: one notification per fact and recipient, in
/// the tenant of the event, by bounded pages for the workers of an employer, and none, with a log that names no one, when nobody can read it. The store, the
/// recipients and the row-level security over SQL Server are in <c>tests/Jornada.IntegrationTests/PunchAndAgreementNotificationsTests.cs</c>.
/// </summary>
public sealed class RecordConsumersTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 11, 13, 16, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The events, by their id in 09 §7.2; "N-12 invalidado" is the punch under review invalidated by a correction (RF-MAR-012 CA2).</summary>
    public static TheoryData<string> Consumers => ["N-12", "N-12 invalidado", "N-14", "N-25"];

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task The_same_message_twice_leaves_one_notification(string catalogId)
    {
        var world = new World();
        var message = Guid.CreateVersion7();

        await world.Deliver(catalogId, TenantA, message);
        await world.Deliver(catalogId, TenantA, message);

        world.Store.Writes.ShouldBe(2, "control: each delivery reached the store");
        world.Store.Stored.Count.ShouldBe(1, "the key of the notification is that of the fact and the recipient");
        world.Store.Stored.Single().Value.Definition.CatalogId.ShouldBe(catalogId.Split(' ')[0]);
        world.Store.Stored.Single().Value.Recipient.ShouldBe(Lupita);
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task The_same_event_in_another_tenant_is_another_notification_and_asks_for_its_recipients_there(string catalogId)
    {
        var world = new World();

        await world.Deliver(catalogId, TenantA, Guid.CreateVersion7());
        await world.Deliver(catalogId, TenantB, Guid.CreateVersion7());

        world.Store.Stored.Count.ShouldBe(2, "each tenant keeps its own (the key carries the tenant)");
        world.Recipients.AskedIn.ShouldBe([TenantA, TenantB], "the recipients are read in the tenant of each event (its scope)");
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task Nobody_who_can_read_it_gets_no_notification_and_the_log_names_no_one(string catalogId)
    {
        var world = new World();
        world.Recipients.Worker = null;
        world.Recipients.Workers = [];

        await world.Deliver(catalogId, TenantA, Guid.CreateVersion7());

        world.Store.Stored.ShouldBeEmpty();
        var entry = world.Log.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Information);
        entry.EventId.ShouldBe(2102);
        entry.Message.ShouldEndWith($": {NotCreatedReason.NoRecipient}.");
        entry.ShouldNotCarryAnyIdOrDate();
        foreach (var id in new[] { Punch, MissingPunchRow, Employer, AgreementVersion })
        {
            entry.Message.ShouldNotContain(id.ToString(), Case.Insensitive);
        }
    }

    [Fact]
    public async Task A_change_of_status_other_than_a_validation_by_a_review_or_an_invalidation_of_a_punch_under_review_asks_for_no_one_and_writes_nothing()
    {
        var world = new World();
        foreach (var from in Enum.GetValues<PunchStatusCode>())
        {
            foreach (var to in Enum.GetValues<PunchStatusCode>())
            {
                foreach (var reason in Enum.GetValues<PunchStatusChangeReasonCode>())
                {
                    var changed = new PunchStatusChangedV1(Punch, Worker, from, to, reason);
                    if (PunchNotifications.NotifiesReview(changed) || PunchNotifications.NotifiesInvalidation(changed))
                    {
                        continue;
                    }

                    await world.PunchReviewed().HandleAsync(changed, world.Context(TenantA, Guid.CreateVersion7()), Token);
                }
            }
        }

        (world.Recipients.AskedIn.Count, world.Store.Writes, world.Log.Entries.Count)
            .ShouldBe((0, 0, 0), "RN-180: \"Validar\" and RF-MAR-012 CA2: a punch under review invalidated tell the worker; nothing else does");
    }

    [Fact]
    public async Task N12_a_validation_and_an_invalidation_of_the_same_punch_under_review_are_two_notifications_each_with_its_text()
    {
        var world = new World();

        await world.Deliver("N-12", TenantA, Guid.CreateVersion7());
        await world.Deliver("N-12 invalidado", TenantA, Guid.CreateVersion7());

        world.Store.Stored.Values.Select(static draft => (draft.Definition, draft.SubjectId, draft.Recipient)).ShouldBe(
            [(NotificationCatalog.PunchReviewed, Punch, Lupita), (NotificationCatalog.PunchInvalidated, Punch, Lupita)],
            ignoreOrder: true,
            "the same punch and occurrence: the key carries the event (a punch is never both, but the ids must not collide)");
        world.Log.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("N-12", nameof(NotificationEventCode.PunchReviewed))]
    [InlineData("N-12 invalidado", nameof(NotificationEventCode.PunchInvalidated))]
    public async Task N12_without_a_recipient_the_log_names_the_event_that_was_not_created(string catalogId, string eventCode)
    {
        var world = new World();
        world.Recipients.Worker = null;

        await world.Deliver(catalogId, TenantA, Guid.CreateVersion7());

        world.Log.Entries.ShouldHaveSingleItem().Message.ShouldStartWith($"No notification {eventCode} was created");
    }

    [Fact]
    public async Task A_minor_version_of_the_agreement_asks_for_no_one_and_writes_nothing()
    {
        var world = new World();

        await world.AgreementPublished().HandleAsync(Published(2, substantial: false), world.Context(TenantA, Guid.CreateVersion7()), Token);

        (world.Recipients.AskedIn.Count, world.Store.Writes, world.Log.Entries.Count).ShouldBe((0, 0, 0), "PA-021-20");
    }

    [Fact]
    public async Task N12_and_N14_are_created_at_the_instant_of_the_clock_for_the_user_of_the_worker_of_the_event()
    {
        var world = new World();

        await world.Deliver("N-12", TenantA, Guid.CreateVersion7());
        await world.Deliver("N-14", TenantA, Guid.CreateVersion7());

        world.Recipients.Asked.ShouldBe([(Worker, Now), (Worker, Now)], "the worker of the event, now");
        world.Store.LastNow.ShouldBe(Now);
        world.Store.Stored.Values.Select(static draft => draft.SubjectId).ShouldBe([Punch, MissingPunchRow], ignoreOrder: true);
    }

    [Fact]
    public async Task N14_a_worker_never_placed_on_a_work_site_still_gets_it()
    {
        var world = new World();
        world.Recipients.Worker = new WorkerRecipient(Lupita, TimeZone: null);

        await world.Deliver("N-14", TenantA, Guid.CreateVersion7());

        world.Store.Stored.ShouldHaveSingleItem("its date is that of the workday: no zone is needed");
        world.Log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task N25_reaches_every_worker_of_the_employer_by_bounded_pages_each_page_in_one_batch()
    {
        var world = new World();
        world.Recipients.Workers = [.. Enumerable.Range(0, (2 * EmployerWorkerRecipients.MaxLimit) + 3).Select(static _ => UserId.From(Guid.CreateVersion7()))];

        await world.Deliver("N-25", TenantA, Guid.CreateVersion7());

        world.Recipients.Pages.ShouldBe(
            [(Employer, Now, 0, EmployerWorkerRecipients.MaxLimit), (Employer, Now, 200, EmployerWorkerRecipients.MaxLimit), (Employer, Now, 400, EmployerWorkerRecipients.MaxLimit)],
            "the employer of the event, now, from where the last page ended, never more than a page");
        world.Store.Batches.ShouldBe([200, 200, 3], "one batch of the store per page");
        world.Store.Stored.Values.Select(static draft => draft.Recipient).ShouldBe(world.Recipients.Workers, ignoreOrder: true);
        world.Store.Stored.Values.ShouldAllBe(static draft => draft.SubjectId == AgreementVersion && draft.Definition.CatalogId == "N-25");
        world.Log.Entries.ShouldBeEmpty();

        await world.Deliver("N-25", TenantA, Guid.CreateVersion7());
        world.Store.Stored.Count.ShouldBe(403, "the same version in another message: one per version and worker");
    }

    [Fact]
    public async Task N25_a_page_without_a_worker_who_can_read_it_does_not_end_the_list()
    {
        var world = new World();
        world.Recipients.Workers = [Lupita];
        world.Recipients.EmptyPagesFirst = 2;

        await world.Deliver("N-25", TenantA, Guid.CreateVersion7());

        world.Recipients.Pages.Count.ShouldBe(3);
        world.Store.Batches.ShouldBe([1], "an empty page writes nothing");
        world.Store.Stored.Values.ShouldHaveSingleItem().Recipient.ShouldBe(Lupita);
        world.Log.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task N25_recipients_that_go_back_to_a_page_already_read_fail_instead_of_looping(int cycle)
    {
        var world = new World();
        world.Recipients.Workers = [Lupita];
        world.Recipients.Cycle = cycle;

        await Should.ThrowAsync<InvalidOperationException>(() => world.Deliver("N-25", TenantA, Guid.CreateVersion7()));

        world.Recipients.Pages.Count.ShouldBe(cycle + 1, "it stops at the first page that starts where another one did");
    }

    [Fact]
    public void A_page_of_recipients_fits_in_one_batch_of_the_store()
    {
        EmployerWorkerRecipients.MaxLimit.ShouldBeLessThanOrEqualTo(NotificationWriterBatch.MaxSize);
    }

    /// <summary>The consumers of one test, with their store, their recipients, their clock and their log.</summary>
    private sealed class World
    {
        public FakeRecipients Recipients { get; } = new();

        public FakeStore Store { get; } = new();

        public RecordingLog Log { get; } = new();

        public IClock Clock { get; } = new FixedClock(Now);

        public PunchReviewedConsumer PunchReviewed() => new(Recipients, Store, Clock, Log.For<PunchReviewedConsumer>());

        public MissingPunchDetectedConsumer MissingPunchDetected() => new(Recipients, Store, Clock, Log.For<MissingPunchDetectedConsumer>());

        public AgreementPublishedConsumer AgreementPublished() => new(Recipients, Store, Clock, Log.For<AgreementPublishedConsumer>());

        /// <summary>Delivers the event of <paramref name="catalogId"/> about the same fact, as a message of a tenant.</summary>
        public Task Deliver(string catalogId, TenantId tenant, Guid message) => catalogId switch
        {
            "N-12" => PunchReviewed().HandleAsync(Validated, Context(tenant, message), Token),
            "N-12 invalidado" => PunchReviewed().HandleAsync(InvalidatedUnderReview, Context(tenant, message), Token),
            "N-14" => MissingPunchDetected().HandleAsync(MissingClockOut, Context(tenant, message), Token),
            "N-25" => AgreementPublished().HandleAsync(Published(1, substantial: true), Context(tenant, message), Token),
            _ => throw new ArgumentOutOfRangeException(nameof(catalogId)),
        };

        /// <summary>The context of a message of <paramref name="tenant"/>; the fact happened at <see cref="RecordNotificationsTests.OccurredAt"/>.</summary>
        public IntegrationEventContext Context(TenantId tenant, Guid message)
        {
            Recipients.CurrentTenant = tenant;
            return new IntegrationEventContext(message, tenant, OccurredAt);
        }
    }

    /// <summary>
    /// The recipients of Organization: the same worker, and the same workers of the employer, in every tenant; it records in which tenant and for which page
    /// it was asked. A page holds <see cref="EmployerWorkerRecipients.MaxLimit"/> workers read; its users are those of them who can read it.
    /// </summary>
    private sealed class FakeRecipients : IRecipientQueries
    {
        public WorkerRecipient? Worker { get; set; } = new(Lupita, "America/Mexico_City");

        public IReadOnlyList<UserId> Workers { get; set; } = [Lupita];

        /// <summary>How many full pages of workers who cannot read it come before <see cref="Workers"/>.</summary>
        public int EmptyPagesFirst { get; set; }

        /// <summary>When set, the pages say the next one starts at one of this many cursors, in turn, forever (a list that goes back).</summary>
        public int Cycle { get; set; }

        public TenantId? CurrentTenant { get; set; }

        public List<TenantId> AskedIn { get; } = [];

        public List<(EmployeeId Employee, Instant At)> Asked { get; } = [];

        public List<(Guid Employer, Instant At, int From, int Limit)> Pages { get; } = [];

        private readonly Dictionary<EmployeeId, int> _cursors = [];

        private readonly List<EmployeeId> _cycle = [];

        public ValueTask<WorkerRecipient?> FindWorkerAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken)
        {
            AskedIn.Add(CurrentTenant ?? throw new InvalidOperationException("Asked outside the tenant of an event."));
            Asked.Add((employee, at));
            return ValueTask.FromResult(Worker);
        }

        public ValueTask<UserId?> FindUserOfWorkerAsync(EmployeeId employee, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A consumer notifies the recipient; the user of any account is only for the data of the worker (D56).");

        public ValueTask<EmployerWorkerRecipients> ListWorkersOfEmployerAsync(
            Guid employer, Instant at, EmployeeId? after, int limit, CancellationToken cancellationToken)
        {
            limit.ShouldBeInRange(1, EmployerWorkerRecipients.MaxLimit);
            if (after is null)
            {
                AskedIn.Add(CurrentTenant ?? throw new InvalidOperationException("Asked outside the tenant of an event."));
            }

            var from = after is { } cursor ? _cursors[cursor] : 0;
            Pages.Add((employer, at, from, limit));
            var read = EmptyPagesFirst * limit;
            var all = Enumerable.Repeat<UserId?>(null, read).Concat(Workers.Select(static user => (UserId?)user)).ToList();
            var page = all.Skip(from).Take(limit).ToList();
            EmployeeId? next = null;
            if (Cycle > 0)
            {
                if (_cycle.Count < Cycle)
                {
                    _cycle.Add(EmployeeId.From(Guid.CreateVersion7()));
                }

                next = _cycle[(Pages.Count - 1) % Cycle];
                _cursors[next.Value] = 0;
            }
            else if (from + page.Count < all.Count)
            {
                next = EmployeeId.From(Guid.CreateVersion7());
                _cursors[next.Value] = from + page.Count;
            }

            return ValueTask.FromResult(new EmployerWorkerRecipients([.. page.OfType<UserId>()], next));
        }

        public ValueTask<UserId?> FindEscalationManagerAsync(EmployeeId employee, LocalDate workdayDate, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The consumers of N-12, N-14 and N-25 notify workers; the notice of an escalation has its own delivery.");

        public ValueTask<EscalationHrRecipients> ListEscalationHrAsync(
            EmployeeId employee, LocalDate workdayDate, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The consumers of N-12, N-14 and N-25 notify workers; the notice of an escalation has its own delivery.");

        public ValueTask<ObjectionCaseHrRecipients> ListObjectionCaseHrAsync(
            EmployeeId employee, LocalDate weekStart, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The consumers of N-12, N-14 and N-25 notify workers, not HR of a case of objection.");
    }

    /// <summary>The store with the key of <c>notif.Notification</c>: a notification whose id exists is not written again.</summary>
    private sealed class FakeStore : INotificationWriter
    {
        public Dictionary<Guid, NotificationDraft> Stored { get; } = [];

        public List<int> Batches { get; } = [];

        public int Writes { get; private set; }

        public Instant? LastNow { get; private set; }

        public Task<bool> WriteAsync(NotificationDraft draft, Instant now, CancellationToken cancellationToken)
        {
            Writes++;
            LastNow = now;
            return Task.FromResult(Stored.TryAdd(draft.Id, draft));
        }

        public Task<int> WriteAllAsync(IReadOnlyCollection<NotificationDraft> drafts, Instant now, CancellationToken cancellationToken)
        {
            drafts.Count.ShouldBeInRange(1, NotificationWriterBatch.MaxSize, "the consumer sends no empty batch and none larger than the store takes");
            drafts.Select(static draft => draft.Id).ShouldBeUnique();
            Writes++;
            LastNow = now;
            Batches.Add(drafts.Count);
            return Task.FromResult(drafts.Count(draft => Stored.TryAdd(draft.Id, draft)));
        }
    }

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
