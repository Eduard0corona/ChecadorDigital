using System.Security.Cryptography;
using System.Text;
using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Notifications.Retention;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Retention;

/// <summary>
/// The category <c>Notifications</c> against the contract of BLK-F1-033 (part 33c-1; BLK-F1-021 part 21e-1), in what is decided before any row is read: its
/// two stores, the rights 08 §4.10 does not apply to it, the only measure 06 §8 gives it, how it finds a titular and the canonical form of its digest. What
/// they select, keep and delete in SQL Server, under the row-level security and the legal holds, is in
/// <c>tests/Jornada.IntegrationTests/NotificationRetentionTests.cs</c>.
/// </summary>
public sealed class NotificationHandlersTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a001"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Stores => ["notif.Notification", "notif.NotificationDelivery"];

    [Fact]
    public void The_category_lives_in_the_two_tables_of_notif_each_with_its_own_handler()
    {
        using var context = Context();
        IPersonalDataHandler[] handlers = [Handler("notif.Notification", context), Handler("notif.NotificationDelivery", context)];

        handlers.ShouldAllBe(static handler => handler.Category == DataCategory.Notifications);
        handlers.Select(static handler => handler.Store)
            .ShouldBe([PersonalDataStore.Table("notif.Notification"), PersonalDataStore.Table("notif.NotificationDelivery")], "06 §8: both, 90 days, DELETE");
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task Rectifying_or_blocking_a_notification_does_not_apply_and_is_declared(string store)
    {
        using var context = Context();
        var handler = Handler(store, context);

        handler.Rectification.ShouldBe(PersonalDataRectification.NotApplicable(PersonalDataGround.RightNotApplicableToCategory), "08 §4.10: \"No aplica\"");
        var block = await handler.BlockAsync(new(Tenant, Guid.CreateVersion7(), PersonalDataSubject.Of(UserId.From(Guid.CreateVersion7())), false, new NoHolds()), Token);
        (block.Applies, block.NotApplicableGround, block.Outcomes.Count).ShouldBe((false, PersonalDataGround.RightNotApplicableToCategory, 0));
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task A_notification_is_only_deleted_never_blocked_or_dissociated(string store)
    {
        using var context = Context();
        var handler = Handler(store, context);

        foreach (var measure in new[] { RetentionMeasure.Block, RetentionMeasure.Dissociate })
        {
            var expire = new RetentionContext(Tenant, Guid.CreateVersion7(), measure, new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 9, 1, 0, 0)), true, new NoHolds());
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.ExpireAsync(expire, Token), $"{measure}: 06 §8 says DELETE"))
                .Message.ShouldContain("06 §8 deletes the notifications", Case.Sensitive, "refused for its measure, before the boundary is asked");
        }
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task A_worker_who_never_had_an_account_has_no_notification_to_deliver_and_nothing_is_read_or_asked(string store)
    {
        // A notification belongs to a user (RecipientUserId): an ARCO request names a worker, whose user is that of their account (PA-021-18). With none,
        // there is nothing of theirs, and the context, which never connects, is not queried.
        using var context = Context();
        var accounts = new Accounts();
        var handler = Handler(store, context, accounts);
        var employee = EmployeeId.From(Guid.CreateVersion7());
        var worker = PersonalDataSubject.Of(employee);
        var holds = new NoHolds();

        var delivery = new Delivery();
        (await handler.AccessAsync(new(Tenant, Guid.CreateVersion7(), worker, false, holds), Token)).Outcomes.ShouldBeEmpty();
        (await handler.DeliverAsync(new(Tenant, Guid.CreateVersion7(), worker, false, holds), delivery, Token)).Outcomes.ShouldBeEmpty();
        holds.Asked.ShouldBe(0, "an access asks no hold");
        delivery.Written.ShouldBeEmpty("nothing of theirs to deliver (part 33i-1a)");
        accounts.Asked.ShouldBe([employee, employee]);
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task PA_120_the_suppression_and_the_term_go_to_the_signed_boundary_before_any_account_hold_or_row_and_never_answer_a_result(string store)
    {
        // BLK-F1-033 part 33g-1f-2b (open question 120): both stores ask retention.usp_SuppressNotifications first, dry run included, before the account of
        // the worker (the current link that open question 116 rejects), a legal hold or a row. Outside a command there is no transaction to call it in, so
        // it fails closed right there: no Deleted, no count and no empty result. What it answers inside a command is in NotificationRetentionTests.
        using var context = Context();
        var accounts = new Accounts();
        var handler = Handler(store, context, accounts);
        var holds = new NoHolds();
        foreach (var dryRun in new[] { true, false })
        {
            foreach (var subject in new[] { PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), PersonalDataSubject.Of(UserId.From(Guid.CreateVersion7())) })
            {
                (await Should.ThrowAsync<InvalidOperationException>(() => handler.SuppressAsync(new(Tenant, Guid.CreateVersion7(), subject, dryRun, holds), Token)))
                    .Message.ShouldContain("inside the transaction of a command", Case.Sensitive, $"suppression, dry run {dryRun}");
                (await Should.ThrowAsync<InvalidOperationException>(() => handler.ExpireAsync(
                        new(Tenant, Guid.CreateVersion7(), RetentionMeasure.Delete, new RetentionSelection.OfSubjects(subject), dryRun, holds), Token)))
                    .Message.ShouldContain("inside the transaction of a command", Case.Sensitive, $"term by people, dry run {dryRun}");
            }

            (await Should.ThrowAsync<InvalidOperationException>(() => handler.ExpireAsync(
                    new(Tenant, Guid.CreateVersion7(), RetentionMeasure.Delete, new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 9, 1, 0, 0)), dryRun, holds), Token)))
                .Message.ShouldContain("inside the transaction of a command", Case.Sensitive, $"term by age, dry run {dryRun}");
        }

        accounts.Asked.ShouldBeEmpty("the current link of the account is never read to suppress");
        holds.Asked.ShouldBe(0, "nothing is erased, so no hold is asked");
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public async Task An_operation_for_a_tenant_other_than_the_one_of_the_flow_is_refused_before_anything_is_read_or_asked(string store)
    {
        // 05 §4.3: one tenant per flow. Each operation opens the scope of the tenant of its context, which refuses a flow already in another one, before it
        // asks for an account or a hold, or reads a row (the context never connects).
        using var context = Context();
        var accounts = new Accounts();
        var handler = Handler(store, context, accounts);
        var worker = PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()));
        var holds = new NoHolds();
        var expire = new RetentionContext(
            Tenant, Guid.CreateVersion7(), RetentionMeasure.Delete, new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 9, 1, 0, 0)), false, holds);

        using (TenantScope.Begin(TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000b002"))))
        {
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.ExpireAsync(expire, Token))).Message.ShouldContain("another tenant");
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.AccessAsync(new(Tenant, Guid.CreateVersion7(), worker, false, holds), Token)))
                .Message.ShouldContain("another tenant");
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.SuppressAsync(new(Tenant, Guid.CreateVersion7(), worker, false, holds), Token)))
                .Message.ShouldContain("another tenant");
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.DeliverAsync(new(Tenant, Guid.CreateVersion7(), worker, false, holds), new Delivery(), Token)))
                .Message.ShouldContain("another tenant");
        }

        accounts.Asked.ShouldBeEmpty();
        holds.Asked.ShouldBe(0);
    }

    [Fact]
    public void The_digest_is_the_sha256_of_the_JCS_array_of_the_distinct_ids_in_ordinal_order()
    {
        // The version 1 that the pipeline of 33c-2 proposes for ItemsSha256: ["…","…"], with no spaces, in UTF-8.
        string[] items = ["0199c000-0000-7000-8000-0000000000b2/Email", "0199c000-0000-7000-8000-0000000000a1/Push", "0199c000-0000-7000-8000-0000000000b2/Push"];

        var digest = NotificationStoreHandler.Digest(items);

        digest.ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes(
            """["0199c000-0000-7000-8000-0000000000a1/Push","0199c000-0000-7000-8000-0000000000b2/Email","0199c000-0000-7000-8000-0000000000b2/Push"]""")));
        NotificationStoreHandler.Digest(items.Reverse()).ShouldBe(digest, "the order the rows are read in does not change it");
        NotificationStoreHandler.Digest([.. items, items[0]]).ShouldBe(digest, "an id counts once");
        NotificationStoreHandler.Canonical([.. items, items[0]]).Count.ShouldBe(3);
        NotificationStoreHandler.Digest(items.Take(2)).ShouldNotBe(digest);
        NotificationStoreHandler.Digest(["A"]).ShouldNotBe(NotificationStoreHandler.Digest(["a"]), "ordinal: ids are compared as written");
        NotificationStoreHandler.Digest([]).ShouldBe(SHA256.HashData("[]"u8.ToArray()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0199c000-0000-7000-8000-0000000000a1\"]")]
    [InlineData("0199c000 0000")]
    [InlineData("año")]
    public void An_item_is_never_written_into_the_digest_unless_it_is_an_id(string item)
    {
        Should.Throw<ArgumentException>(() => NotificationStoreHandler.Digest([item]));
    }

    private static IPersonalDataHandler Handler(string store, NotificationsDbContext context, Accounts? accounts = null) => store switch
    {
        "notif.Notification" => new NotificationRecordsHandler(context, accounts ?? new Accounts(), Boundary()),
        "notif.NotificationDelivery" => new NotificationDeliveriesHandler(context, accounts ?? new Accounts(), Boundary()),
        _ => throw new ArgumentOutOfRangeException(nameof(store)),
    };

    /// <summary>The signed boundary over a unit of work that never connects and has no command in progress.</summary>
    private static SignedNotificationSuppressionReader Boundary() => new(new UnitOfWorkConnection(static () => "Server=unreachable.invalid;Connect Timeout=1"));

    /// <summary>A context that never connects: what these tests check is decided before any query.</summary>
    private static NotificationsDbContext Context() =>
        new(new DbContextOptionsBuilder<NotificationsDbContext>().UseSqlServer("Server=unreachable.invalid;Connect Timeout=1").Options, new NoTenant());

    private sealed class NoTenant : ITenantContext
    {
        public TenantId? TenantId => null;
    }

    /// <summary>The accounts of the workers: none, and it records whom it was asked about.</summary>
    private sealed class Accounts : IRecipientQueries
    {
        public List<EmployeeId> Asked { get; } = [];

        public ValueTask<WorkerRecipient?> FindWorkerAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for a recipient to notify.");

        public ValueTask<UserId?> FindUserOfWorkerAsync(EmployeeId employee, CancellationToken cancellationToken)
        {
            Asked.Add(employee);
            return ValueTask.FromResult<UserId?>(null);
        }

        public ValueTask<EmployerWorkerRecipients> ListWorkersOfEmployerAsync(
            Guid employer, Instant at, EmployeeId? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");

        public ValueTask<UserId?> FindEscalationManagerAsync(EmployeeId employee, LocalDate workdayDate, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");

        public ValueTask<EscalationHrRecipients> ListEscalationHrAsync(
            EmployeeId employee, LocalDate workdayDate, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");

        public ValueTask<ObjectionCaseHrRecipients> ListObjectionCaseHrAsync(
            EmployeeId employee, LocalDate weekStart, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");
    }

    /// <summary>The package of an access: what a handler wrote to it.</summary>
    private sealed class Delivery : IPersonalDataDelivery
    {
        public List<PersonalDataRecord> Written { get; } = [];

        public void Write(PersonalDataRecord record) => Written.Add(record);
    }

    private sealed class NoHolds : ILegalHoldFilter
    {
        public int Asked { get; private set; }

        public ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken)
        {
            Asked++;
            return ValueTask.FromResult(LegalHoldVerdict.NotHeld);
        }
    }
}
