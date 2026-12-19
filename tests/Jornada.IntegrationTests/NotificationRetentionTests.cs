using System.Security.Cryptography;
using System.Text;
using Jornada.Application;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications;
using Jornada.Modules.Notifications.Templates;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The handlers of the category <c>Notifications</c> (D56; 06 §8: <c>notif.Notification</c> and <c>notif.NotificationDelivery</c>, 90 days, DELETE; 08 §4.10;
/// BLK-F1-021 part 21e-1) as the pipeline of Compliance calls them: in the scope of the tenant of the operation, inside the transaction of its unit of work,
/// under the row-level security of <c>notif</c>, in the order of the names of the stores; what a legal hold covers is reported and left untouched (D28); a
/// dry run only counts; a notification goes with its deliveries; each outcome with the SHA-256 of its items. No job of retention is scheduled yet. One case
/// runs them as the login of <c>jornada_retention_role</c> with the real recipients of Organization (part 21e-2, MINOR 4912065772 of PR #409, PA-021-19).
/// </summary>
public sealed class NotificationRetentionTests(SqlServerFixture sql)
{
    private const string Notifications = "notif.Notification";
    private const string Deliveries = "notif.NotificationDelivery";

    private static readonly Instant Now = Instant.FromUtc(2027, 3, 1, 18, 0);
    private static readonly Instant Cutoff = Now - Duration.FromDays(90);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task D28_the_term_deletes_the_notifications_older_than_the_cutoff_with_their_deliveries_skipping_those_of_a_person_on_hold()
    {
        await using var database = await DatabaseAsync(new Accounts());
        var free = Guid.CreateVersion7();
        var held = Guid.CreateVersion7();
        var oldFree = await AddAsync(database, TestDatabase.TenantA, free, Cutoff - Duration.FromDays(1));
        var oldFree2 = await AddAsync(database, TestDatabase.TenantA, free, Cutoff - Duration.FromMilliseconds(1));
        var oldHeld = await AddAsync(database, TestDatabase.TenantA, held, Cutoff - Duration.FromDays(3));
        var recent = await AddAsync(database, TestDatabase.TenantA, free, Cutoff);
        var otherTenant = await AddAsync(database, TestDatabase.TenantB, free, Cutoff - Duration.FromDays(10));
        var holds = new Holds(held);

        // The dry run counts what would be done, and touches nothing. A delivery goes with its notification, which reports it.
        var dry = await ExpireAsync(database, Notifications, dryRun: true, holds);
        Outcomes(dry).ShouldBe([(PersonalDataAction.Deleted, 2), (PersonalDataAction.HeldSkipped, 1)]);
        (await ExpireAsync(database, Deliveries, dryRun: true, holds)).Outcomes.ShouldBeEmpty();
        (await IdsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(4);
        holds.Asked.ShouldBe(
            [PersonalDataSubject.Of(UserId.From(free)), PersonalDataSubject.Of(UserId.From(held))],
            ignoreOrder: true,
            "once per recipient, by the handler that erases, with no days of their own");

        // In the order of the pipeline (the names of the stores: notif.Notification first): the same counts and digests as the dry run.
        var deleted = await ExpireAsync(database, Notifications, dryRun: false, holds);
        deleted.Outcomes.ShouldBe(dry.Outcomes);
        deleted.Outcomes[0].ShouldBe(PersonalDataOutcome.Of(PersonalDataAction.Deleted, null, [oldFree, oldFree2]), "a run is about no one in particular");
        deleted.Outcomes[0].ItemsSha256.ToArray().ShouldBe(Digest($"{oldFree:D}", $"{oldFree2:D}"));
        deleted.Outcomes[1].ItemsSha256.ToArray().ShouldBe(Digest($"{oldHeld:D}"));
        (await ExpireAsync(database, Deliveries, dryRun: false, holds)).Outcomes.ShouldBeEmpty();

        (await IdsAsync(database, TestDatabase.TenantA)).ShouldBe([oldHeld, recent], ignoreOrder: true);
        (await DeliveryCountAsync(database, TestDatabase.TenantA)).ShouldBe(4, "those of the held one and of the recent one");
        (await IdsAsync(database, TestDatabase.TenantB)).ShouldBe([otherTenant], "row-level security: a run of A never reaches B");
        (await DeliveryCountAsync(database, TestDatabase.TenantB)).ShouldBe(2);

        // Idempotent: a second run finds only what is held.
        Outcomes(await ExpireAsync(database, Notifications, dryRun: false, holds)).ShouldBe([(PersonalDataAction.HeldSkipped, 1)]);
    }

    [Fact]
    public async Task The_deletion_is_in_the_transaction_of_the_unit_of_work_so_a_rollback_of_the_pipeline_keeps_every_row()
    {
        await using var database = await DatabaseAsync(new Accounts());
        var old = await AddAsync(database, TestDatabase.TenantA, Guid.CreateVersion7(), Cutoff - Duration.FromDays(1));

        // The pipeline rolls the operation back when a handler breaks its contract or its purge log cannot be written (D28): nothing deleted survives it.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var handler = Handlers(scope)[Notifications];
            var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(
                async _ =>
                {
                    Outcomes(await handler.ExpireAsync(Retention(new RetentionSelection.RecordedBefore(Cutoff), dryRun: false, new Holds()), Token))
                        .ShouldBe([(PersonalDataAction.Deleted, 1)]);
                    return Error.Conflict("PurgeLogNotWritten", "The pipeline could not write the purge log.");
                },
                Token);
            result.IsSuccess.ShouldBeFalse();
        }

        (await IdsAsync(database, TestDatabase.TenantA)).ShouldBe([old]);
        (await DeliveryCountAsync(database, TestDatabase.TenantA)).ShouldBe(2);
    }

    [Fact]
    public async Task The_access_delivers_and_the_suppression_deletes_the_notifications_of_the_worker_of_an_ARCO_request_unless_a_hold_covers_them()
    {
        var titular = Guid.CreateVersion7();
        var employee = EmployeeId.From(Guid.CreateVersion7());
        await using var database = await DatabaseAsync(new Accounts((employee, titular)));
        var first = await AddAsync(database, TestDatabase.TenantA, titular, Now - Duration.FromDays(2));
        var second = await AddAsync(database, TestDatabase.TenantA, titular, Now - Duration.FromDays(1));
        var theirs = await AddAsync(database, TestDatabase.TenantA, Guid.CreateVersion7(), Now - Duration.FromDays(1));
        var inB = await AddAsync(database, TestDatabase.TenantB, titular, Now - Duration.FromDays(1));

        // An ARCO request names the worker (PersonalDataSubject.Of(employee)); their notifications went to the user of their account.
        var subject = PersonalDataSubject.Of(employee);
        PersonalDataContext Personal(bool dryRun, ILegalHoldFilter holds) => new(TestDatabase.TenantA, Guid.CreateVersion7(), subject, dryRun, holds);

        var access = await RunAsync(database, Notifications, handler => handler.AccessAsync(Personal(false, new Holds()), Token));
        access.Outcomes.ShouldBe([PersonalDataOutcome.Of(PersonalDataAction.Delivered, employee.Value, [first, second])]);
        var deliveries = await RunAsync(database, Deliveries, handler => handler.AccessAsync(Personal(false, new Holds(employee.Value)), Token));
        deliveries.Outcomes.ShouldBe([new PersonalDataOutcome(
            PersonalDataAction.Delivered, employee.Value, 4, Digest($"{first:D}/Email", $"{first:D}/Push", $"{second:D}/Email", $"{second:D}/Push"))], "a hold does not stop an access");

        // Held: nothing is suppressed, and it says so.
        var held = new Holds(employee.Value);
        Outcomes(await RunAsync(database, Notifications, handler => handler.SuppressAsync(Personal(false, held), Token))).ShouldBe([(PersonalDataAction.HeldSkipped, 2)]);
        held.Asked.ShouldBe([subject], "the titular as the pipeline gave them");
        (await IdsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(3);

        // Not held: the notifications of the titular with their deliveries, in the tenant of the request only.
        var suppressed = await RunAsync(database, Notifications, handler => handler.SuppressAsync(Personal(false, new Holds()), Token));
        suppressed.Outcomes.ShouldBe([PersonalDataOutcome.Of(PersonalDataAction.Deleted, employee.Value, [first, second])]);
        (await RunAsync(database, Deliveries, handler => handler.SuppressAsync(Personal(false, new Holds()), Token))).Outcomes.ShouldBeEmpty();
        (await IdsAsync(database, TestDatabase.TenantA)).ShouldBe([theirs]);
        (await DeliveryCountAsync(database, TestDatabase.TenantA)).ShouldBe(2, "those of the other person");
        (await IdsAsync(database, TestDatabase.TenantB)).ShouldBe([inB]);
        (await RunAsync(database, Notifications, handler => handler.AccessAsync(Personal(false, new Holds()), Token))).Outcomes.ShouldBeEmpty("nothing left to deliver");
    }

    [Fact]
    public async Task A_selection_by_people_deletes_the_notifications_of_a_user_and_of_the_account_of_a_worker()
    {
        var leavingWorkerUser = Guid.CreateVersion7();
        var leavingWorker = EmployeeId.From(Guid.CreateVersion7());
        await using var database = await DatabaseAsync(new Accounts((leavingWorker, leavingWorkerUser)));
        var leaving = Guid.CreateVersion7();
        var staying = Guid.CreateVersion7();
        await AddAsync(database, TestDatabase.TenantA, leaving, Now - Duration.FromDays(5));
        await AddAsync(database, TestDatabase.TenantA, leavingWorkerUser, Now - Duration.FromDays(5));
        var kept = await AddAsync(database, TestDatabase.TenantA, staying, Now - Duration.FromDays(5));
        var selection = new RetentionSelection.OfSubjects(PersonalDataSubject.Of(UserId.From(leaving)), PersonalDataSubject.Of(leavingWorker));

        Outcomes(await RunAsync(database, Notifications, handler => handler.ExpireAsync(Retention(selection, dryRun: false, new Holds()), Token)))
            .ShouldBe([(PersonalDataAction.Deleted, 2)]);
        (await IdsAsync(database, TestDatabase.TenantA)).ShouldBe([kept]);
        (await DeliveryCountAsync(database, TestDatabase.TenantA)).ShouldBe(2, "those of the one who stays");
    }

    /// <summary>
    /// The handlers as the login of <c>jornada_retention_role</c> runs them (06 §8, D56: the identity of the purge), with the real recipients of Organization:
    /// that role has DML only on the tables classed <c>Suppressible</c> (<c>PermissionScriptBuilder</c>) and nothing on <c>identity.TenantMembership</c>
    /// (<c>db/security/050_identity.sql</c>). So the term and a selection by user work, and the suppression of the worker an ARCO request names, which needs
    /// the user of their account, fails with 229 (permission denied) and deletes nothing: closed, but the right is not fulfilled. No permission is granted here;
    /// the owner decides with which identity the pipeline of personal data runs (PA-021-19).
    /// </summary>
    [Fact]
    public async Task Under_the_retention_role_the_suppression_of_a_worker_cannot_read_their_account_so_it_fails_closed_and_keeps_every_row()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withNotifications: true);
        var titular = Guid.CreateVersion7();
        var employee = EmployeeId.From(Guid.CreateVersion7());
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await CorrectionNotificationsTests.ExecuteAsync(
                connection,
                """
                INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
                VALUES (@employee, @tenant, N'Persona', N'Uno', N'Persona', 1, 0, 'Active');
                """,
                ("@employee", employee.Value), ("@tenant", TestDatabase.TenantA.Value));
        }

        await using (var connection = await database.OpenAsync())
        {
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, titular, employee.Value, "Active");
        }

        var first = await AddAsync(database, TestDatabase.TenantA, titular, Now - Duration.FromDays(2));
        var second = await AddAsync(database, TestDatabase.TenantA, titular, Now - Duration.FromDays(1));
        var old = await AddAsync(database, TestDatabase.TenantA, Guid.CreateVersion7(), Cutoff - Duration.FromDays(1));
        await using var retention = CorrectionNotificationsTests.Worker(database, await LoginAsync(database, "jornada_retention_role"));
        PersonalDataContext Personal(PersonalDataSubject subject) => new(TestDatabase.TenantA, Guid.CreateVersion7(), subject, false, new Holds());

        // The ARCO request names the worker: the handler asks Organization for the user of their account, which the role cannot read.
        var denied = await Should.ThrowAsync<Exception>(() => RunAsync(retention, Notifications, handler => handler.SuppressAsync(Personal(PersonalDataSubject.Of(employee)), Token)));
        var sqlError = Chain(denied).OfType<SqlException>().FirstOrDefault().ShouldNotBeNull(denied.ToString());
        sqlError.Number.ShouldBe(229, "permission denied, not another failure");
        sqlError.Message.ShouldContain("TenantMembership");
        (await IdsAsync(database, TestDatabase.TenantA)).ShouldBe([first, second, old], ignoreOrder: true, "fails closed: the transaction of the pipeline deletes nothing");
        (await DeliveryCountAsync(database, TestDatabase.TenantA)).ShouldBe(6);

        // What does not need the account works under the role: the same titular by the user (a selection by people), and the term of 90 days.
        Outcomes(await RunAsync(retention, Notifications, handler => handler.SuppressAsync(Personal(PersonalDataSubject.Of(UserId.From(titular))), Token)))
            .ShouldBe([(PersonalDataAction.Deleted, 2)]);
        Outcomes(await RunAsync(retention, Notifications, handler => handler.ExpireAsync(Retention(new RetentionSelection.RecordedBefore(Cutoff), dryRun: false, new Holds()), Token)))
            .ShouldBe([(PersonalDataAction.Deleted, 1)]);
        (await IdsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await DeliveryCountAsync(database, TestDatabase.TenantA)).ShouldBe(0);
    }

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }

    /// <summary>A login of <paramref name="role"/> in the database of the test, and its connection string (as <c>PublicVerificationRecordTests</c>).</summary>
    private static async Task<string> LoginAsync(TestDatabase database, string role)
    {
        var login = "ntf_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE {role} ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }

    private Task<TestDatabase> DatabaseAsync(Accounts accounts) => TestDatabase.CreateAsync(
        sql,
        withNotifications: true,
        configure: services => services.AddLogging().AddNotificationsModule().AddSingleton<IRecipientQueries>(accounts));

    /// <summary>The two handlers of the category, as the container gives them to the pipeline, in the scope of the operation, by store.</summary>
    private static Dictionary<string, IPersonalDataHandler> Handlers(AsyncServiceScope scope)
    {
        var handlers = scope.ServiceProvider.GetServices<IPersonalDataHandler>()
            .Where(static handler => handler.Category == DataCategory.Notifications)
            .ToDictionary(static handler => handler.Store.Name);
        handlers.Keys.ShouldBe([Deliveries, Notifications], ignoreOrder: true);
        return handlers;
    }

    /// <summary>One call of a handler as the pipeline makes it: in the tenant of A, in the transaction of the unit of work of its scope, committed.</summary>
    private static Task<PersonalDataResult> RunAsync(TestDatabase database, string store, Func<IPersonalDataHandler, Task<PersonalDataResult>> call) =>
        RunAsync(database.Services, store, call);

    private static async Task<PersonalDataResult> RunAsync(IServiceProvider services, string store, Func<IPersonalDataHandler, Task<PersonalDataResult>> call)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        var handler = Handlers(scope)[store];
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(
            async _ => await call(handler),
            Token);
        return result.Value;
    }

    private static Task<PersonalDataResult> ExpireAsync(TestDatabase database, string store, bool dryRun, ILegalHoldFilter holds) =>
        RunAsync(database, store, handler => handler.ExpireAsync(Retention(new RetentionSelection.RecordedBefore(Cutoff), dryRun, holds), Token));

    private static RetentionContext Retention(RetentionSelection selection, bool dryRun, ILegalHoldFilter holds) =>
        new(TestDatabase.TenantA, Guid.CreateVersion7(), RetentionMeasure.Delete, selection, dryRun, holds);

    private static List<(PersonalDataAction Action, int Count)> Outcomes(PersonalDataResult result) =>
        [.. result.Outcomes.Select(static outcome => (outcome.Action, outcome.ItemCount))];

    /// <summary>The SHA-256 of the JCS array of the ids in ordinal order (the version 1 of 33c-2), written here by hand.</summary>
    private static byte[] Digest(params string[] items) =>
        SHA256.HashData(Encoding.UTF8.GetBytes("[" + string.Join(',', items.Order(StringComparer.Ordinal).Select(static item => $"\"{item}\"")) + "]"));

    /// <summary>A notification N-07 of <paramref name="recipient"/> created at <paramref name="createdAt"/>, with its push and its e-mail skipped, as 21e-1 writes it.</summary>
    private static async Task<Guid> AddAsync(TestDatabase database, TenantId tenant, Guid recipient, Instant createdAt)
    {
        var id = Guid.CreateVersion7();
        await NotificationCenterTests.InsertAsync(database, tenant.Value, recipient, id, createdAt, NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2026-11-12"}""");
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO notif.NotificationDelivery (TenantId, NotificationId, Channel, Status, Attempts, LastErrorCode)
            VALUES (@tenant, @id, 'Push', 'Skipped', 0, 'ChannelDisabled'), (@tenant, @id, 'Email', 'Skipped', 0, 'ChannelDisabled');
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@id", id);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(2);
        return id;
    }

    private static async Task<List<Guid>> IdsAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id FROM notif.Notification;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(Token))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    private static async Task<int> DeliveryCountAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM notif.NotificationDelivery;";
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    /// <summary>The accounts of the workers (Organization, <c>Recipients</c>): the user of each worker given, in any tenant.</summary>
    private sealed class Accounts(params (EmployeeId Employee, Guid User)[] accounts) : IRecipientQueries
    {
        public ValueTask<WorkerRecipient?> FindWorkerAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for a recipient to notify.");

        public ValueTask<UserId?> FindUserOfWorkerAsync(EmployeeId employee, CancellationToken cancellationToken) =>
            ValueTask.FromResult(accounts.Where(account => account.Employee == employee).Select(static account => (UserId?)UserId.From(account.User)).FirstOrDefault());

        public ValueTask<EmployerWorkerRecipients> ListWorkersOfEmployerAsync(
            Guid employer, Instant at, EmployeeId? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");

        public ValueTask<UserId?> FindEscalationManagerAsync(EmployeeId employee, LocalDate workdayDate, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");

        public ValueTask<EscalationHrRecipients> ListEscalationHrAsync(
            EmployeeId employee, LocalDate workdayDate, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");
    }

    /// <summary>
    /// The filter of legal holds the pipeline binds to the tenant and the category: it holds the people given (by their user or their worker), and records whom
    /// it was asked about.
    /// </summary>
    private sealed class Holds(params Guid[] heldPeople) : ILegalHoldFilter
    {
        public List<PersonalDataSubject> Asked { get; } = [];

        public ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken)
        {
            dataDays.ShouldBeNull("the date a notification is about lives in its payload: any period of a hold covers it");
            Asked.Add(subject);
            var held = heldPeople.Any(person => subject.User?.Value == person || subject.Employee?.Value == person);
            return ValueTask.FromResult(held ? LegalHoldVerdict.CoveredBy(Guid.CreateVersion7()) : LegalHoldVerdict.NotHeld);
        }
    }
}
