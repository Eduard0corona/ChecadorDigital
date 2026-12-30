using System.Text.Json;
using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Organization;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.Modules.Platform;
using Jornada.Modules.Scheduling;
using Jornada.Modules.TimeTracking;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The consumers of the events of the corrections in the worker (BLK-F1-021 part 21e-1; 05 §10.2, ADR-011): TimeTracking adds the event to the outbox, the
/// dispatcher delivers it in the scope of its tenant, the recipients of Organization give the user of the worker and the zone of their work site, and
/// <c>notif.Notification</c> keeps one notification per event, in-app, with its push and its e-mail skipped while they are off (D58, D60). Under the
/// row-level security of each tenant; a worker who cannot read it gets none.
/// </summary>
public sealed class CorrectionNotificationsTests(SqlServerFixture sql)
{
    // 10:00 of Friday 13 November 2026 in Mexico City: the proposal of HR about the workday of Thursday 12, to answer by the end of Tuesday 17.
    internal static readonly Instant Now = Instant.FromUtc(2026, 11, 13, 16, 0);
    private static readonly LocalDate Workday = new(2026, 11, 12);
    private static readonly Instant DueAt = Instant.FromUtc(2026, 11, 18, 5, 59, 59) + Duration.FromMilliseconds(999);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task N07_N08_N10_each_event_of_a_correction_leaves_one_notification_in_app_for_the_worker_in_the_tenant_of_the_event()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        var b = await WorldAsync(database, TestDatabase.TenantB, lupitaUser: a.LupitaUser);
        await using var worker = Worker(database);
        var correction = Guid.CreateVersion7();

        // Tenant A: the proposal, its reminder of 3 days before, and the resolution without agreement; a request of the worker herself notifies no one.
        IReadOnlyList<object> events =
        [
            new CorrectionProposedV1(correction, EmployeeId.From(a.Lupita), Workday, CorrectionStatusCode.PendingEmployee),
            new CorrectionReminderDueV1(correction, EmployeeId.From(a.Lupita), Workday, 3, DueAt),
            new CorrectionResolvedV1(correction, EmployeeId.From(a.Lupita), Workday, CorrectionStatusCode.EmployerResolved),
            new CorrectionProposedV1(Guid.CreateVersion7(), EmployeeId.From(a.Lupita), Workday, CorrectionStatusCode.PendingApproval),
        ];
        await PublishAsync(worker, TestDatabase.TenantA, events);
        await DispatchAsync(worker, database);

        var created = Now.ToDateTimeUtc();
        var expires = (Now + Duration.FromDays(90)).ToDateTimeUtc();
        var proposed = NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.CorrectionProposed, correction, UserId.From(a.LupitaUser), string.Empty);
        var reminder = NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.CorrectionReminder, correction, UserId.From(a.LupitaUser), "3|2026-11-18T05:59:59.999Z");
        var resolved = NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.CorrectionEmployerResolved, correction, UserId.From(a.LupitaUser), string.Empty);
        var link = $"/mi/correcciones/{correction:D}";
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldBe(
        [
            new(proposed, a.LupitaUser, "CorrectionProposed", false, "CorrectionProposed.v1", """{"fecha_jornada":"2026-11-12"}""", link, "PunchCorrection", correction, created, expires, created, null),
            new(reminder, a.LupitaUser, "CorrectionReminder", false, "CorrectionReminder.v1", """{"fecha_jornada":"2026-11-12","fecha_limite":"2026-11-17"}""", link, "PunchCorrection", correction, created, expires, created, null),
            new(resolved, a.LupitaUser, "CorrectionEmployerResolved", false, "CorrectionEmployerResolved.v1", """{"fecha_jornada":"2026-11-12"}""", link, "PunchCorrection", correction, created, expires, created, null),
        ],
        ignoreOrder: true);

        // Push and e-mail are off (D58, D60): each delivery is recorded skipped with its reason, never attempted; the in-app has no row of its own.
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldBe(
        [
            (proposed, "Email", "Skipped", 0, "ChannelDisabled"), (proposed, "Push", "Skipped", 0, "ChannelDisabled"),
            (reminder, "Email", "Skipped", 0, "ChannelDisabled"), (reminder, "Push", "Skipped", 0, "ChannelDisabled"),
            (resolved, "Email", "Skipped", 0, "ChannelDisabled"), (resolved, "Push", "Skipped", 0, "ChannelDisabled"),
        ],
        ignoreOrder: true);

        // The job of reminders and TimeTracking publish at least once: the same events again, in new messages, an hour later, add nothing.
        worker.GetRequiredService<FieldEncryptionTests.MutableClock>().Now = Now + Duration.FromHours(1);
        await PublishAsync(worker, TestDatabase.TenantA, events);
        await DispatchAsync(worker, database);
        (await NotificationsAsync(database, TestDatabase.TenantA)).Select(static row => (row.Id, row.CreatedAtUtc)).ShouldBe(
            [(proposed, created), (reminder, created), (resolved, created)], ignoreOrder: true);
        (await DeliveriesAsync(database, TestDatabase.TenantA)).Count.ShouldBe(6);

        // Tenant B sees none of them (row-level security), and its own proposal to the same person, of its own worker, is another notification there.
        (await NotificationsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        await PublishAsync(worker, TestDatabase.TenantB, [new CorrectionProposedV1(correction, EmployeeId.From(b.Lupita), Workday, CorrectionStatusCode.PendingEmployee)]);
        await DispatchAsync(worker, database);
        var inB = (await NotificationsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        (inB.Id, inB.RecipientUserId).ShouldBe((NotificationIds.Of(TestDatabase.TenantB, NotificationEventCode.CorrectionProposed, correction, UserId.From(a.LupitaUser), string.Empty), a.LupitaUser));
        inB.Id.ShouldNotBe(proposed);
        (await NotificationsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(3, "control: A still has its own three");
    }

    [Fact]
    public async Task The_same_message_delivered_twice_is_consumed_once_by_the_inbox()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        await using var worker = Worker(database);
        var transport = worker.GetRequiredService<IIntegrationEventTransport>();
        var envelope = Envelope(TestDatabase.TenantA, new CorrectionReminderDueV1(Guid.CreateVersion7(), EmployeeId.From(a.Lupita), Workday, 1, DueAt));

        await transport.DeliverAsync(envelope, Token);
        await transport.DeliverAsync(envelope, Token);

        (await NotificationsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(1);
        (await DeliveriesAsync(database, TestDatabase.TenantA)).Count.ShouldBe(2);
        (await InboxAsync(database, envelope.MessageId)).ShouldBe([typeof(CorrectionReminderConsumer).FullName!], "the inbox of ADR-011 recorded the one handler once");
    }

    [Fact]
    public async Task A_worker_who_cannot_read_it_gets_no_notification_and_the_message_is_still_processed()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        await using var worker = Worker(database);

        // Blocked data (PRV-023), no account, a suspended or a revoked membership, a worker of another tenant (the event of A sent in B), one that does not
        // exist; and the reminder of a worker never placed on a work site (no zone for its date). The proposal still reaches that one.
        var unplacedProposal = Guid.CreateVersion7();
        await PublishAsync(worker, TestDatabase.TenantA,
        [
            new CorrectionProposedV1(Guid.CreateVersion7(), EmployeeId.From(a.Blocked), Workday, CorrectionStatusCode.PendingEmployee),
            new CorrectionResolvedV1(Guid.CreateVersion7(), EmployeeId.From(a.WithoutAccount), Workday, CorrectionStatusCode.EmployerResolved),
            new CorrectionReminderDueV1(Guid.CreateVersion7(), EmployeeId.From(a.Suspended), Workday, 3, DueAt),
            new CorrectionProposedV1(Guid.CreateVersion7(), EmployeeId.From(a.Revoked), Workday, CorrectionStatusCode.PendingEmployee),
            new CorrectionProposedV1(Guid.CreateVersion7(), EmployeeId.From(Guid.CreateVersion7()), Workday, CorrectionStatusCode.PendingEmployee),
            new CorrectionReminderDueV1(Guid.CreateVersion7(), EmployeeId.From(a.Unplaced), Workday, 3, DueAt),
            new CorrectionProposedV1(unplacedProposal, EmployeeId.From(a.Unplaced), Workday, CorrectionStatusCode.PendingEmployee),
        ]);
        await PublishAsync(worker, TestDatabase.TenantB, [new CorrectionProposedV1(Guid.CreateVersion7(), EmployeeId.From(a.Lupita), Workday, CorrectionStatusCode.PendingEmployee)]);
        await DispatchAsync(worker, database);

        var only = (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (only.EventCode, only.RecipientUserId, only.SubjectId).ShouldBe(("CorrectionProposed", a.UnplacedUser, unplacedProposal));
        (await NotificationsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_recipient_is_the_active_account_of_the_worker_in_the_tenant_and_the_zone_that_of_the_work_site_they_were_at()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        await using var worker = Worker(database);

        // Lupita: Tijuana since 2026, Mexico City from 1 January 2027 (the zone of each date is that of its own work site).
        (await FindAsync(worker, TestDatabase.TenantA, a.Lupita, Now)).ShouldBe(new WorkerRecipient(UserId.From(a.LupitaUser), "America/Tijuana"));
        (await FindAsync(worker, TestDatabase.TenantA, a.Lupita, Instant.FromUtc(2027, 1, 1, 5, 30)))
            .ShouldBe(new WorkerRecipient(UserId.From(a.LupitaUser), "America/Tijuana"), "still 31 December in Mexico City");
        (await FindAsync(worker, TestDatabase.TenantA, a.Lupita, Instant.FromUtc(2027, 1, 1, 6, 0)))
            .ShouldBe(new WorkerRecipient(UserId.From(a.LupitaUser), "America/Mexico_City"));
        (await FindAsync(worker, TestDatabase.TenantA, a.Unplaced, Now)).ShouldBe(new WorkerRecipient(UserId.From(a.UnplacedUser), null));

        foreach (var (employee, why) in new[]
        {
            (a.Blocked, "blocked data"), (a.WithoutAccount, "no account"), (a.Suspended, "suspended"), (a.Revoked, "revoked"), (a.Invited, "invited, never activated"),
            (Guid.CreateVersion7(), "not a worker"),
        })
        {
            (await FindAsync(worker, TestDatabase.TenantA, employee, Now)).ShouldBeNull(why);
        }

        (await FindAsync(worker, TestDatabase.TenantB, a.Lupita, Now)).ShouldBeNull("a worker of tenant A is no one in tenant B");

        // The schema identity has no row-level security: an active membership of tenant B that names the suspended worker of A is not their account in A.
        await using (var connection = await database.OpenAsync())
        {
            await AddAccountAsync(connection, TestDatabase.TenantB, Guid.CreateVersion7(), a.Suspended, "Active");
        }

        (await FindAsync(worker, TestDatabase.TenantA, a.Suspended, Now)).ShouldBeNull("only the membership of the tenant of the scope counts");

        // The user the notifications of a worker went to, for the access and the suppression of their data (D56): whatever the status of the account or
        // of their data, in the tenant of the scope only.
        (await UserOfAsync(worker, TestDatabase.TenantA, a.Lupita)).ShouldBe(UserId.From(a.LupitaUser));
        (await UserOfAsync(worker, TestDatabase.TenantA, a.Suspended)).ShouldBe(UserId.From(a.SuspendedUser), "not the active membership of tenant B");
        foreach (var employee in new[] { a.Blocked, a.Revoked, a.Invited })
        {
            (await UserOfAsync(worker, TestDatabase.TenantA, employee)).ShouldNotBeNull();
        }

        (await UserOfAsync(worker, TestDatabase.TenantA, a.WithoutAccount)).ShouldBeNull("never had an account");
        (await UserOfAsync(worker, TestDatabase.TenantB, a.Lupita)).ShouldBeNull("a worker of tenant A is no one in tenant B");
    }

    private static async Task<UserId?> UserOfAsync(ServiceProvider worker, TenantId tenant, Guid employee)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IRecipientQueries>().FindUserOfWorkerAsync(EmployeeId.From(employee), Token);
    }

    private Task<TestDatabase> DatabaseAsync() =>
        TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withNotifications: true, withOutbox: true);

    /// <summary>
    /// The worker over the database (its owner, so the dispatcher can claim the outbox, unless <paramref name="connectionString"/> names another login) with
    /// what the consumers of Notifications read: Organization and the accounts of the workers; the clock of the test. The jobs of e-mail (part 21f) are
    /// registered with e-mail off and the Hangfire of the tests, which nothing reaches, unless <paramref name="configure"/> changes them.
    /// </summary>
    internal static ServiceProvider Worker(TestDatabase database, string? connectionString = null, Action<IServiceCollection>? configure = null)
    {
        var clock = new FieldEncryptionTests.MutableClock(Now);
        return TestDatabase.BuildServices(connectionString ?? database.ConnectionString, services =>
        {
            services.AddUnusedHangfire();
            services.AddJornadaTime();
            services.AddSingleton(clock);
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.AddLogging();
            services.AddMetrics();
            services.AddPlatformModule();
            services.AddOrganizationModule();
            services.AddComplianceModule();

            // The delivery of the notice of an escalated missing punch revalidates the occurrence with Attendance (part 21g-1), so the worker that consumes
            // the events of Notifications composes Attendance as the real one does; its port reads only the schema att, which only those tests create.
            services.AddSchedulingModule();
            services.AddTimeTrackingModule();
            services.AddAttendanceModule();
            services.AddNotificationsModule();
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
            services.AddOutboxDispatcher();
            services.AddNotificationsWorker();
            configure?.Invoke(services);
        });
    }

    /// <summary>Adds the events to the outbox as their module does (TimeTracking, Attendance, Compliance): in one transaction of <paramref name="tenant"/>.</summary>
    internal static async Task PublishAsync(ServiceProvider worker, TenantId tenant, IReadOnlyList<object> events)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            _ =>
            {
                foreach (var integrationEvent in events)
                {
                    switch (integrationEvent)
                    {
                        case CorrectionProposedV1 proposed:
                            outbox.Add(proposed);
                            break;
                        case CorrectionReminderDueV1 reminder:
                            outbox.Add(reminder);
                            break;
                        case CorrectionResolvedV1 resolved:
                            outbox.Add(resolved);
                            break;
                        case PunchStatusChangedV1 changed:
                            outbox.Add(changed);
                            break;
                        case MissingPunchDetectedV1 detected:
                            outbox.Add(detected);
                            break;
                        case MissingPunchEscalatedV1 escalated:
                            outbox.Add(escalated);
                            break;
                        case AgreementVersionPublishedV1 published:
                            outbox.Add(published);
                            break;
                        case TimesheetIssuedV1 issued:
                            outbox.Add(issued);
                            break;
                        case TimesheetObjectionCaseOpenedV1 opened:
                            outbox.Add(opened);
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(events));
                    }
                }

                return Task.FromResult(Result.Success(0));
            },
            Token);
        result.IsSuccess.ShouldBeTrue();
    }

    /// <summary>Dispatches the outbox until it is empty, and checks every message was delivered without an error (none retried, none poison).</summary>
    internal static async Task DispatchAsync(ServiceProvider worker, TestDatabase database)
    {
        var dispatcher = worker.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }

        (await PunchPipelineTests.EventsAsync(database)).Select(static message => (message.Type, message.ProcessedAtUtc is not null, message.LastError))
            .ShouldAllBe(static delivery => delivery.Item2 && delivery.LastError == null);
    }

    internal static OutboxEnvelope Envelope<TEvent>(TenantId tenant, TEvent integrationEvent)
        where TEvent : class =>
        new(Guid.CreateVersion7(), tenant, IntegrationEventRegistry.NameOf(typeof(TEvent)), JsonSerializer.Serialize(integrationEvent, IntegrationEventRegistry.JsonOptions), Now);

    private static async Task<WorkerRecipient?> FindAsync(ServiceProvider worker, TenantId tenant, Guid employee, Instant at)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IRecipientQueries>().FindWorkerAsync(EmployeeId.From(employee), at, Token);
    }

    /// <summary>
    /// Tenant <paramref name="tenant"/> with plain SQL, as the owner of the database through row-level security: Tijuana and Mexico City; Lupita at
    /// Tijuana since 2026 and at Mexico City from 2027, with an active account; and the workers a notification cannot reach.
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database, TenantId tenant, Guid? lupitaUser = null)
    {
        var world = new World(
            Guid.CreateVersion7(), lupitaUser ?? Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(),
            Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        await using (var connection = await database.OpenAsync(tenant))
        {
            await ExecuteAsync(
                connection,
                """
                INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
                VALUES (@tijuana, @tenant, @codeT, N'Tijuana', 'Office', N'{}', 'America/Tijuana', 'Active'),
                       (@cdmx, @tenant, @codeM, N'Centro', 'Office', N'{}', 'America/Mexico_City', 'Active');
                INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
                VALUES (@lupita, @tenant, N'Persona', N'Uno', N'Persona', 1, 0, 'Active'), (@blocked, @tenant, N'Persona', N'Dos', N'Persona', 1, 0, 'Blocked'),
                       (@withoutAccount, @tenant, N'Persona', N'Tres', N'Persona', 1, 0, 'Active'), (@suspended, @tenant, N'Persona', N'Cuatro', N'Persona', 1, 0, 'Active'),
                       (@revoked, @tenant, N'Persona', N'Cinco', N'Persona', 1, 0, 'Active'), (@invited, @tenant, N'Persona', N'Seis', N'Persona', 1, 0, 'Active'),
                       (@unplaced, @tenant, N'Persona', N'Siete', N'Persona', 1, 0, 'Active');
                INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
                VALUES (NEWID(), @tenant, @lupita, @tijuana, '2026-01-01', '2026-12-31'), (NEWID(), @tenant, @lupita, @cdmx, '2027-01-01', NULL),
                       (NEWID(), @tenant, @blocked, @cdmx, '2026-01-01', NULL), (NEWID(), @tenant, @withoutAccount, @cdmx, '2026-01-01', NULL),
                       (NEWID(), @tenant, @suspended, @cdmx, '2026-01-01', NULL), (NEWID(), @tenant, @revoked, @cdmx, '2026-01-01', NULL),
                       (NEWID(), @tenant, @invited, @cdmx, '2026-01-01', NULL);
                """,
                ("@tenant", tenant.Value), ("@tijuana", world.Tijuana), ("@cdmx", world.MexicoCity), ("@codeT", "TIJ-" + suffix[..8]), ("@codeM", "MEX-" + suffix[..8]),
                ("@lupita", world.Lupita), ("@blocked", world.Blocked), ("@withoutAccount", world.WithoutAccount), ("@suspended", world.Suspended),
                ("@revoked", world.Revoked), ("@invited", world.Invited), ("@unplaced", world.Unplaced));
        }

        // The accounts (the schema identity has no row-level security): an active one for Lupita, the blocked worker and the unplaced one; the others not.
        await using (var connection = await database.OpenAsync())
        {
            var users = new (Guid User, Guid Employee, string Status)[]
            {
                (world.LupitaUser, world.Lupita, "Active"), (Guid.CreateVersion7(), world.Blocked, "Active"), (world.SuspendedUser, world.Suspended, "Suspended"),
                (Guid.CreateVersion7(), world.Revoked, "Revoked"), (Guid.CreateVersion7(), world.Invited, "Invited"), (world.UnplacedUser, world.Unplaced, "Active"),
            };
            foreach (var (user, employee, status) in users)
            {
                await AddAccountAsync(connection, tenant, user, employee, status);
            }
        }

        return world;
    }

    /// <summary>The membership of <paramref name="user"/> in <paramref name="tenant"/>, linked to <paramref name="employee"/> (and the user, if new).</summary>
    internal static Task AddAccountAsync(SqlConnection connection, TenantId tenant, Guid user, Guid employee, string status) =>
        ExecuteAsync(
            connection,
            """
            IF NOT EXISTS (SELECT 1 FROM [identity].[User] WHERE Id = @user)
                INSERT INTO [identity].[User] (Id, DisplayName, Status, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
                VALUES (@user, N'Persona', 'Active', 0, 0, 0, 0, 0);
            INSERT INTO [identity].TenantMembership (UserId, TenantId, EmployeeId, Status, ActivatedAtUtc)
            VALUES (@user, @tenant, @employee, @status, CASE WHEN @status = 'Invited' THEN NULL ELSE '2026-01-05T16:00:00' END);
            """,
            ("@user", user), ("@tenant", tenant.Value), ("@employee", employee), ("@status", status));

    internal static async Task ExecuteAsync(SqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(Token);
    }

    internal static async Task<List<NotificationRow>> NotificationsAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, RecipientUserId, EventCode, IsCritical, TitleKey, PayloadJson, DeepLink, SubjectType, SubjectId, DeliverAfterUtc, ExpiresAtUtc, CreatedAtUtc,
                CreatedByUserId
            FROM notif.Notification;
            """;
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<NotificationRow>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(new(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetBoolean(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
                reader.GetString(7), reader.GetGuid(8), reader.GetDateTime(9), reader.GetDateTime(10), reader.GetDateTime(11), reader.IsDBNull(12) ? null : reader.GetGuid(12)));
        }

        return rows;
    }

    internal static async Task<List<(Guid Notification, string Channel, string Status, int Attempts, string? LastErrorCode)>> DeliveriesAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT NotificationId, Channel, Status, Attempts, LastErrorCode FROM notif.NotificationDelivery;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<(Guid, string, string, int, string?)>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2), Convert.ToInt32(reader.GetValue(3), System.Globalization.CultureInfo.InvariantCulture),
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        }

        return rows;
    }

    internal static async Task<List<string>> InboxAsync(TestDatabase database, Guid message)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Handler FROM outbox.InboxMessage WHERE MessageId = @message;";
        command.Parameters.AddWithValue("@message", message);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var handlers = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            handlers.Add(reader.GetString(0));
        }

        return handlers;
    }

    private sealed record World(
        Guid Lupita, Guid LupitaUser, Guid Blocked, Guid WithoutAccount, Guid Suspended, Guid Revoked, Guid Invited, Guid Unplaced, Guid Tijuana, Guid MexicoCity)
    {
        public Guid UnplacedUser { get; } = Guid.CreateVersion7();

        public Guid SuspendedUser { get; } = Guid.CreateVersion7();
    }

    internal sealed record NotificationRow(
        Guid Id, Guid RecipientUserId, string EventCode, bool IsCritical, string TitleKey, string PayloadJson, string DeepLink, string SubjectType, Guid SubjectId,
        DateTime DeliverAfterUtc, DateTime ExpiresAtUtc, DateTime CreatedAtUtc, Guid? CreatedByUserId);
}
