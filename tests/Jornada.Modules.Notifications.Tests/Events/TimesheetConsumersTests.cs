using Jornada.Application;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;
using static Jornada.Modules.Notifications.Tests.Events.CorrectionNotificationsTests;
using static Jornada.Modules.Notifications.Tests.Events.TimesheetNotificationsTests;

namespace Jornada.Modules.Notifications.Tests.Events;

/// <summary>
/// The consumers of N-24 and N-35 (BLK-F1-028 part 28h-1) with their store and their recipients replaced: one notification per fact and recipient, in the
/// tenant of the event, by bounded pages for HR, and none, with a log that names no one, when nobody can read it or the event lacks an id. The store, the
/// recipients and the row-level security over SQL Server are in <c>tests/Jornada.IntegrationTests/TimesheetNotificationsTests.cs</c>.
/// </summary>
public sealed class TimesheetConsumersTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 11, 10, 16, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Consumers => ["N-24", "N-35"];

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task The_same_message_twice_leaves_one_notification_per_recipient(string catalogId)
    {
        var world = new World();
        var message = Guid.CreateVersion7();

        await world.Deliver(catalogId, TenantA, message);
        await world.Deliver(catalogId, TenantA, message);
        await world.Deliver(catalogId, TenantA, Guid.CreateVersion7());

        world.Store.Writes.ShouldBe(3, "control: each delivery reached the store");
        world.Store.Stored.Count.ShouldBe(1, "the key is that of the fact and the recipient");
        world.Store.Stored.Single().Value.Definition.CatalogId.ShouldBe(catalogId);
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task The_same_event_in_another_tenant_asks_for_its_recipients_there_and_is_another_notification(string catalogId)
    {
        var world = new World();

        await world.Deliver(catalogId, TenantA, Guid.CreateVersion7());
        await world.Deliver(catalogId, TenantB, Guid.CreateVersion7());

        world.Recipients.AskedIn.ShouldBe([TenantA, TenantB], "the recipients are read in the tenant of each envelope (its scope), never of the payload");
        world.Store.Stored.Count.ShouldBe(2, "the key carries the tenant");
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task Nobody_who_can_read_it_gets_nothing_and_the_log_names_no_one(string catalogId)
    {
        var world = new World();
        world.Recipients.Worker = null;
        world.Recipients.Hr = [];

        await world.Deliver(catalogId, TenantA, Guid.CreateVersion7());

        world.Store.Writes.ShouldBe(0);
        var entry = world.Log.Entries.ShouldHaveSingleItem();
        (entry.Level, entry.EventId).ShouldBe((LogLevel.Information, 2102));
        entry.Message.ShouldEndWith($": {NotCreatedReason.NoRecipient}.");
        entry.ShouldNotCarryAnyIdOrDate();
        foreach (var said in new[] { Timesheet.ToString(), ObjectionCase.ToString(), "2026-11-02", "02/11" })
        {
            entry.Message.ShouldNotContain(said, Case.Insensitive);
        }
    }

    [Theory]
    [MemberData(nameof(Consumers))]
    public async Task An_event_with_an_empty_id_asks_for_no_one_writes_nothing_and_says_why_without_ids(string catalogId)
    {
        var world = new World();

        if (catalogId == "N-24")
        {
            await world.Issued().HandleAsync(Issued with { TimesheetId = Guid.Empty }, world.Context(TenantA, Guid.CreateVersion7()), Token);
        }
        else
        {
            await world.Opened().HandleAsync(Opened with { ObjectionCaseId = Guid.Empty }, world.Context(TenantA, Guid.CreateVersion7()), Token);
        }

        (world.Recipients.AskedIn.Count, world.Store.Writes).ShouldBe((0, 0));
        var entry = world.Log.Entries.ShouldHaveSingleItem();
        entry.Message.ShouldEndWith($": {NotCreatedReason.MalformedEvent}.");
        entry.ShouldNotCarryAnyIdOrDate();
    }

    [Fact]
    public async Task N24_asks_for_the_worker_of_the_event_now_and_writes_for_their_user()
    {
        var world = new World();

        await world.Deliver("N-24", TenantA, Guid.CreateVersion7());

        world.Recipients.Asked.ShouldBe([(Worker, Now)]);
        world.Store.LastNow.ShouldBe(Now);
        var draft = world.Store.Stored.Values.ShouldHaveSingleItem();
        (draft.Recipient, draft.SubjectId, draft.Definition.Code).ShouldBe((Lupita, Timesheet, NotificationEventCode.TimesheetReady));
        world.Log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task N24_a_worker_never_placed_on_a_work_site_still_gets_it()
    {
        var world = new World();
        world.Recipients.Worker = new WorkerRecipient(Lupita, TimeZone: null);

        await world.Deliver("N-24", TenantA, Guid.CreateVersion7());

        world.Store.Stored.ShouldHaveSingleItem("its dates are those of the week: no zone is needed");
    }

    [Fact]
    public async Task N35_asks_for_HR_of_the_scope_of_the_worker_in_the_week_of_the_case_by_bounded_pages_each_page_in_one_batch()
    {
        var world = new World();
        world.Recipients.Hr = [.. Enumerable.Range(0, (2 * ObjectionCaseHrRecipients.MaxLimit) + 3).Select(static _ => UserId.From(Guid.CreateVersion7()))];

        await world.Deliver("N-35", TenantA, Guid.CreateVersion7());

        world.Recipients.Pages.ShouldBe(
            [(Worker, WeekStart, 0, ObjectionCaseHrRecipients.MaxLimit), (Worker, WeekStart, 200, ObjectionCaseHrRecipients.MaxLimit),
                (Worker, WeekStart, 400, ObjectionCaseHrRecipients.MaxLimit)],
            "the worker and the week of the event, from where the last page ended, never more than a page");
        world.Store.Batches.ShouldBe([200, 200, 3]);
        world.Store.Stored.Values.Select(static draft => draft.Recipient).ShouldBe(world.Recipients.Hr, ignoreOrder: true);
        world.Store.Stored.Values.ShouldAllBe(static draft => draft.SubjectId == ObjectionCase && draft.Definition.CatalogId == "N-35");
        world.Recipients.Asked.ShouldBeEmpty("N-35 never notifies the worker who objected");
        world.Log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task N35_a_page_without_a_user_who_reaches_the_worker_does_not_end_the_list()
    {
        var world = new World();
        world.Recipients.Hr = [HrUser];
        world.Recipients.EmptyPagesFirst = 2;

        await world.Deliver("N-35", TenantA, Guid.CreateVersion7());

        world.Recipients.Pages.Count.ShouldBe(3);
        world.Store.Batches.ShouldBe([1], "an empty page writes nothing");
        world.Store.Stored.Values.ShouldHaveSingleItem().Recipient.ShouldBe(HrUser);
        world.Log.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task N35_recipients_that_go_back_to_a_page_already_read_fail_instead_of_looping()
    {
        var world = new World();
        world.Recipients.Hr = [HrUser];
        world.Recipients.Cycle = true;

        await Should.ThrowAsync<InvalidOperationException>(() => world.Deliver("N-35", TenantA, Guid.CreateVersion7()));

        world.Recipients.Pages.Count.ShouldBe(2);
    }

    [Fact]
    public void A_page_of_HR_fits_in_one_batch_of_the_store()
    {
        ObjectionCaseHrRecipients.MaxLimit.ShouldBeLessThanOrEqualTo(NotificationWriterBatch.MaxSize);
    }

    private sealed class World
    {
        public FakeRecipients Recipients { get; } = new();

        public FakeStore Store { get; } = new();

        public RecordingLog Log { get; } = new();

        public TimesheetIssuedConsumer Issued() => new(Recipients, Store, new FixedClock(Now), Log.For<TimesheetIssuedConsumer>());

        public TimesheetObjectionCaseOpenedConsumer Opened() => new(Recipients, Store, new FixedClock(Now), Log.For<TimesheetObjectionCaseOpenedConsumer>());

        public Task Deliver(string catalogId, TenantId tenant, Guid message) => catalogId switch
        {
            "N-24" => Issued().HandleAsync(TimesheetNotificationsTests.Issued, Context(tenant, message), Token),
            "N-35" => Opened().HandleAsync(TimesheetNotificationsTests.Opened, Context(tenant, message), Token),
            _ => throw new ArgumentOutOfRangeException(nameof(catalogId)),
        };

        public IntegrationEventContext Context(TenantId tenant, Guid message)
        {
            Recipients.CurrentTenant = tenant;
            return new IntegrationEventContext(message, tenant, Now - Duration.FromMinutes(1));
        }
    }

    /// <summary>
    /// The recipients of Organization: the same worker and the same users of HR in every tenant; it records in which tenant and for which page it was asked.
    /// A page holds <see cref="ObjectionCaseHrRecipients.MaxLimit"/> role assignments read; its users are those of them who reach the worker.
    /// </summary>
    private sealed class FakeRecipients : IRecipientQueries
    {
        private readonly Dictionary<Guid, int> _cursors = [];

        public WorkerRecipient? Worker { get; set; } = new(Lupita, "America/Mexico_City");

        public IReadOnlyList<UserId> Hr { get; set; } = [HrUser];

        public int EmptyPagesFirst { get; set; }

        public bool Cycle { get; set; }

        public TenantId? CurrentTenant { get; set; }

        public List<TenantId> AskedIn { get; } = [];

        public List<(EmployeeId Employee, Instant At)> Asked { get; } = [];

        public List<(EmployeeId Employee, LocalDate WeekStart, int From, int Limit)> Pages { get; } = [];

        public ValueTask<WorkerRecipient?> FindWorkerAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken)
        {
            AskedIn.Add(CurrentTenant ?? throw new InvalidOperationException("Asked outside the tenant of an event."));
            Asked.Add((employee, at));
            return ValueTask.FromResult(Worker);
        }

        public ValueTask<ObjectionCaseHrRecipients> ListObjectionCaseHrAsync(
            EmployeeId employee, LocalDate weekStart, Guid? after, int limit, CancellationToken cancellationToken)
        {
            limit.ShouldBeInRange(1, ObjectionCaseHrRecipients.MaxLimit);
            if (after is null)
            {
                AskedIn.Add(CurrentTenant ?? throw new InvalidOperationException("Asked outside the tenant of an event."));
            }

            var from = after is { } cursor ? _cursors[cursor] : 0;
            Pages.Add((employee, weekStart, from, limit));
            var all = Enumerable.Repeat<UserId?>(null, EmptyPagesFirst * limit).Concat(Hr.Select(static user => (UserId?)user)).ToList();
            var page = all.Skip(from).Take(limit).ToList();
            Guid? next = null;
            if (Cycle)
            {
                next = Guid.Empty;
                _cursors[Guid.Empty] = 0;
            }
            else if (from + page.Count < all.Count)
            {
                next = Guid.CreateVersion7();
                _cursors[next.Value] = from + page.Count;
            }

            return ValueTask.FromResult(new ObjectionCaseHrRecipients([.. page.OfType<UserId>()], next));
        }

        public ValueTask<UserId?> FindUserOfWorkerAsync(EmployeeId employee, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A consumer notifies the recipient; the user of any account is only for the data of the worker (D56).");

        public ValueTask<EmployerWorkerRecipients> ListWorkersOfEmployerAsync(
            Guid employer, Instant at, EmployeeId? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The weekly summary notifies its worker or HR of the scope, never the workers of an employer.");

        public ValueTask<UserId?> FindEscalationManagerAsync(EmployeeId employee, LocalDate workdayDate, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The notice of an escalation has its own delivery.");

        public ValueTask<EscalationHrRecipients> ListEscalationHrAsync(
            EmployeeId employee, LocalDate workdayDate, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("N-35 reads HR with the permission of the cases (Timesheet.Manage), not that of an escalation.");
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
            drafts.Count.ShouldBeInRange(1, NotificationWriterBatch.MaxSize);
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
