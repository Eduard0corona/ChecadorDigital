using System.Data.SqlTypes;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.CorrectionNotificationsTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The consumers of N-12, N-14 and N-25 in the worker (BLK-F1-021 part 21e-2; 05 §10.2, ADR-011): TimeTracking, Attendance and Compliance add their events
/// to the outbox, the dispatcher delivers each one in the scope of its tenant, the recipients of Organization give the user of the worker or, by bounded
/// pages, of each worker in force at the employer, and <c>notif.Notification</c> keeps one notification per fact and recipient, in-app, with its push and its
/// e-mail skipped while they are off (D58, D60). Under the row-level security of each tenant; whoever cannot read it gets none.
/// </summary>
public sealed class PunchAndAgreementNotificationsTests(SqlServerFixture sql)
{
    private static readonly LocalDate Workday = new(2026, 11, 12);

    /// <summary>The occurrence of a fact the outbox recorded at <see cref="CorrectionNotificationsTests.Now"/> (the clock of the worker of the test).</summary>
    private static readonly string AtNow = "2026-11-13T16:00:00Z";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task N12_N14_a_validation_and_a_missing_punch_each_leave_one_notification_in_app_for_the_worker_in_the_tenant_of_the_event()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        var b = await WorldAsync(database, TestDatabase.TenantB, lupitaUser: a.LupitaUser);
        await using var worker = Worker(database);
        var punch = Guid.CreateVersion7();
        var missing = Guid.CreateVersion7();
        var missingOfUnplaced = Guid.CreateVersion7();
        var lupita = EmployeeId.From(a.Lupita);

        // Only "Validar" (RN-170, RN-180) and each detection notify: a validation of the system, a review reopened, a correction that invalidates, a
        // signal that sends to review, and whoever cannot read it (blocked data, no account) write nothing; the message is processed all the same.
        await PublishAsync(worker, TestDatabase.TenantA,
        [
            new PunchStatusChangedV1(punch, lupita, PunchStatusCode.UnderReview, PunchStatusCode.Valid, PunchStatusChangeReasonCode.ReviewValidated),
            new PunchStatusChangedV1(Guid.CreateVersion7(), lupita, PunchStatusCode.UnderReview, PunchStatusCode.Valid, PunchStatusChangeReasonCode.AutoRevalidated),
            new PunchStatusChangedV1(Guid.CreateVersion7(), lupita, PunchStatusCode.Valid, PunchStatusCode.UnderReview, PunchStatusChangeReasonCode.ReviewReopened),
            new PunchStatusChangedV1(Guid.CreateVersion7(), lupita, PunchStatusCode.Valid, PunchStatusCode.Invalidated, PunchStatusChangeReasonCode.InvalidatedByCorrection),
            new PunchStatusChangedV1(Guid.CreateVersion7(), lupita, PunchStatusCode.Valid, PunchStatusCode.UnderReview, PunchStatusChangeReasonCode.AsyncSignalEscalation),
            new PunchStatusChangedV1(Guid.CreateVersion7(), EmployeeId.From(a.Blocked), PunchStatusCode.UnderReview, PunchStatusCode.Valid, PunchStatusChangeReasonCode.ReviewValidated),
            new MissingPunchDetectedV1(lupita, Workday, missing, MissingPunchKind.ClockOut),
            new MissingPunchDetectedV1(EmployeeId.From(a.Unplaced), Workday, missingOfUnplaced, MissingPunchKind.BreakEnd),
            new MissingPunchDetectedV1(EmployeeId.From(a.WithoutAccount), Workday, Guid.CreateVersion7(), MissingPunchKind.ClockIn),
            new MissingPunchDetectedV1(EmployeeId.From(a.Suspended), Workday, Guid.CreateVersion7(), MissingPunchKind.ClockIn),
        ]);
        await DispatchAsync(worker, database);

        var created = Now.ToDateTimeUtc();
        var expires = (Now + Duration.FromDays(90)).ToDateTimeUtc();
        var reviewed = NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.PunchReviewed, punch, UserId.From(a.LupitaUser), AtNow);
        var detected = NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.MissingPunchDetected, missing, UserId.From(a.LupitaUser), AtNow);
        var detectedOfUnplaced = NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.MissingPunchDetected, missingOfUnplaced, UserId.From(a.UnplacedUser), AtNow);
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldBe(
        [
            new(reviewed, a.LupitaUser, "PunchReviewed", false, "PunchReviewed.v1", "{}", "/mi", "Punch", punch, created, expires, created, null),
            new(detected, a.LupitaUser, "MissingPunchDetected", false, "MissingPunchDetected.v1", """{"fecha_jornada":"2026-11-12","tipo_registro":"ClockOut"}""", "/mi",
                "MissingPunch", missing, created, expires, created, null),
            new(detectedOfUnplaced, a.UnplacedUser, "MissingPunchDetected", false, "MissingPunchDetected.v1", """{"fecha_jornada":"2026-11-12","tipo_registro":"BreakEnd"}""",
                "/mi", "MissingPunch", missingOfUnplaced, created, expires, created, null),
        ],
        ignoreOrder: true);

        // Push and e-mail are off (D58, D60): each delivery is recorded skipped with its reason, never attempted.
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldBe(
        [
            (reviewed, "Email", "Skipped", 0, "ChannelDisabled"), (reviewed, "Push", "Skipped", 0, "ChannelDisabled"),
            (detected, "Email", "Skipped", 0, "ChannelDisabled"), (detected, "Push", "Skipped", 0, "ChannelDisabled"),
            (detectedOfUnplaced, "Email", "Skipped", 0, "ChannelDisabled"), (detectedOfUnplaced, "Push", "Skipped", 0, "ChannelDisabled"),
        ],
        ignoreOrder: true);

        // An hour later the review is reopened and the punch validated again, and the same missing punch is opened again (its punch no longer counts):
        // two new facts, two new notifications; the reopening itself tells no one.
        worker.GetRequiredService<FieldEncryptionTests.MutableClock>().Now = Now + Duration.FromHours(1);
        await PublishAsync(worker, TestDatabase.TenantA,
        [
            new PunchStatusChangedV1(punch, lupita, PunchStatusCode.Valid, PunchStatusCode.UnderReview, PunchStatusChangeReasonCode.ReviewReopened),
            new PunchStatusChangedV1(punch, lupita, PunchStatusCode.UnderReview, PunchStatusCode.Valid, PunchStatusChangeReasonCode.ReviewValidated),
            new MissingPunchDetectedV1(lupita, Workday, missing, MissingPunchKind.ClockOut),
        ]);
        await DispatchAsync(worker, database);
        var later = (await NotificationsAsync(database, TestDatabase.TenantA)).Where(static row => row.CreatedAtUtc > Now.ToDateTimeUtc()).ToList();
        later.Select(static row => (row.EventCode, row.SubjectId)).ShouldBe([("PunchReviewed", punch), ("MissingPunchDetected", missing)], ignoreOrder: true);
        later.Select(static row => row.Id).ShouldBe(
            [
                NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.PunchReviewed, punch, UserId.From(a.LupitaUser), "2026-11-13T17:00:00Z"),
                NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.MissingPunchDetected, missing, UserId.From(a.LupitaUser), "2026-11-13T17:00:00Z"),
            ],
            ignoreOrder: true);

        // Tenant B sees none of them (row-level security); the event of a worker of A sent in B reaches no one there, and B's own worker gets B's own.
        (await NotificationsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        await PublishAsync(worker, TestDatabase.TenantB,
        [
            new MissingPunchDetectedV1(lupita, Workday, Guid.CreateVersion7(), MissingPunchKind.ClockOut),
            new PunchStatusChangedV1(punch, EmployeeId.From(b.Lupita), PunchStatusCode.UnderReview, PunchStatusCode.Valid, PunchStatusChangeReasonCode.ReviewValidated),
        ]);
        await DispatchAsync(worker, database);
        var inB = (await NotificationsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        (inB.EventCode, inB.RecipientUserId, inB.SubjectId).ShouldBe(("PunchReviewed", a.LupitaUser, punch), "the same person, by their account in B");
        inB.Id.ShouldNotBe(reviewed, "the key carries the tenant");
        (await NotificationsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(5, "control: A still has its own five");
    }

    [Fact]
    public async Task N25_a_version_to_accept_reaches_each_worker_in_force_at_the_employer_who_can_read_it_once_per_version()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        var b = await WorldAsync(database, TestDatabase.TenantB);
        await using var worker = Worker(database);
        var agreement = Guid.CreateVersion7();
        var v1 = new AgreementVersionPublishedV1(Guid.CreateVersion7(), agreement, a.Alfa, 1, IsSubstantial: true);
        var v2 = new AgreementVersionPublishedV1(Guid.CreateVersion7(), agreement, a.Alfa, 2, IsSubstantial: false);
        var v3 = new AgreementVersionPublishedV1(Guid.CreateVersion7(), agreement, a.Alfa, 3, IsSubstantial: true);

        // The first version: every worker in force at Alfa today (10:00 of 13 November in Mexico City) who can read it; the relation that ends today is still
        // in force. Not the one terminated yesterday, the one hired tomorrow, the blocked one, the one without an account, the suspended one, nor the worker
        // of Beta.
        await PublishAsync(worker, TestDatabase.TenantA, [v1]);
        await DispatchAsync(worker, database);

        var created = Now.ToDateTimeUtc();
        var expires = (Now + Duration.FromDays(90)).ToDateTimeUtc();
        Guid IdOf(Guid version, Guid user) => NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.AgreementPending, version, UserId.From(user), string.Empty);
        NotificationRow Row(Guid version, Guid user) =>
            new(IdOf(version, user), user, "AgreementPending", false, "AgreementPending.v1", "{}", "/mi/documentos", "TimeRecordingAgreementVersion", version, created,
                expires, created, null);
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldBe(
            [Row(v1.AgreementVersionId, a.LupitaUser), Row(v1.AgreementVersionId, a.UnplacedUser), Row(v1.AgreementVersionId, a.LastDayUser)], ignoreOrder: true);
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldAllBe(static delivery => delivery.Status == "Skipped" && delivery.LastErrorCode == "ChannelDisabled");
        (await DeliveriesAsync(database, TestDatabase.TenantA)).Count.ShouldBe(6, "push and its fallback e-mail of each one");

        // A minor version asks nobody for an answer who answered the one before (PA-021-20); a substantial one asks everyone again (PRV-007, UX-097),
        // including whoever accepted the first. The first version again, in a new message, adds nothing: one per version and worker.
        await PublishAsync(worker, TestDatabase.TenantA, [v2, v3, v1]);
        await DispatchAsync(worker, database);
        (await NotificationsAsync(database, TestDatabase.TenantA)).Select(static row => (row.SubjectId, row.RecipientUserId)).ShouldBe(
            [
                (v1.AgreementVersionId, a.LupitaUser), (v1.AgreementVersionId, a.UnplacedUser), (v1.AgreementVersionId, a.LastDayUser),
                (v3.AgreementVersionId, a.LupitaUser), (v3.AgreementVersionId, a.UnplacedUser), (v3.AgreementVersionId, a.LastDayUser),
            ],
            ignoreOrder: true);

        // Tenant B: the employer of A is no one there, so its event in B reaches no one; B's own employer reaches B's workers, and A sees none of them.
        await PublishAsync(worker, TestDatabase.TenantB, [v1, new AgreementVersionPublishedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), b.Alfa, 1, IsSubstantial: true)]);
        await DispatchAsync(worker, database);
        (await NotificationsAsync(database, TestDatabase.TenantB)).Select(static row => row.RecipientUserId)
            .ShouldBe([b.LupitaUser, b.UnplacedUser, b.LastDayUser], ignoreOrder: true);
        (await NotificationsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(6);
    }

    [Fact]
    public async Task N25_an_employer_with_more_workers_than_a_page_notifies_each_of_them_once()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        var crowd = await CrowdAsync(database, TestDatabase.TenantA, a.Beta, (2 * EmployerWorkerRecipients.MaxLimit) + 5);
        await using var worker = Worker(database);
        var version = new AgreementVersionPublishedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), a.Beta, 1, IsSubstantial: true);

        await PublishAsync(worker, TestDatabase.TenantA, [version]);
        await DispatchAsync(worker, database);
        await PublishAsync(worker, TestDatabase.TenantA, [version]);
        await DispatchAsync(worker, database);

        var rows = await NotificationsAsync(database, TestDatabase.TenantA);
        rows.Select(static row => row.RecipientUserId).ShouldBe([.. crowd, a.BetaWorkerUser], ignoreOrder: true, "three pages of the employer, each worker once, also when published again");
        rows.ShouldAllBe(row => row.SubjectId == version.AgreementVersionId && row.EventCode == "AgreementPending");
        (await DeliveriesAsync(database, TestDatabase.TenantA)).Count.ShouldBe(2 * rows.Count);
    }

    [Fact]
    public async Task The_same_fact_delivered_again_leaves_one_notification_per_recipient()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        await using var worker = Worker(database);
        var transport = worker.GetRequiredService<IIntegrationEventTransport>();
        OutboxEnvelope[] envelopes =
        [
            Envelope(TestDatabase.TenantA, new PunchStatusChangedV1(
                Guid.CreateVersion7(), EmployeeId.From(a.Lupita), PunchStatusCode.UnderReview, PunchStatusCode.Valid, PunchStatusChangeReasonCode.ReviewValidated)),
            Envelope(TestDatabase.TenantA, new MissingPunchDetectedV1(EmployeeId.From(a.Lupita), Workday, Guid.CreateVersion7(), MissingPunchKind.ClockIn)),
            Envelope(TestDatabase.TenantA, new AgreementVersionPublishedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), a.Alfa, 1, IsSubstantial: true)),
        ];

        foreach (var envelope in envelopes)
        {
            // The same message twice: the inbox of ADR-011 runs each handler once. The same fact in another message (a replay of the outbox, its inbox row
            // gone) finds the same ids, since its occurrence is the instant the outbox recorded.
            await transport.DeliverAsync(envelope, Token);
            await transport.DeliverAsync(envelope, Token);
            await transport.DeliverAsync(envelope with { MessageId = Guid.CreateVersion7() }, Token);
            (await InboxAsync(database, envelope.MessageId)).ShouldContain(
                envelope.Type switch
                {
                    nameof(PunchStatusChangedV1) => typeof(PunchReviewedConsumer).FullName!,
                    nameof(MissingPunchDetectedV1) => typeof(MissingPunchDetectedConsumer).FullName!,
                    _ => typeof(AgreementPublishedConsumer).FullName!,
                });
        }

        (await NotificationsAsync(database, TestDatabase.TenantA)).Select(static row => row.EventCode)
            .ShouldBe(["PunchReviewed", "MissingPunchDetected", "AgreementPending", "AgreementPending", "AgreementPending"], ignoreOrder: true);
        (await DeliveriesAsync(database, TestDatabase.TenantA)).Count.ShouldBe(10);
    }

    [Fact]
    public async Task The_workers_of_an_employer_come_by_pages_in_the_order_of_their_ids_in_the_tenant_of_the_scope_and_on_the_date_in_Mexico_City()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        await using var worker = Worker(database);

        // In force today with their data in use, in the order of SQL Server: the pages are cut among them, whether or not each one can read it.
        List<Guid> read = [.. new[] { a.Lupita, a.Unplaced, a.WithoutAccount, a.Suspended, a.LastDay }.OrderBy(static id => new SqlGuid(id))];
        var pages = await PagesAsync(worker, TestDatabase.TenantA, a.Alfa, Now, limit: 2);
        pages.Select(static page => page.Next?.Value).ShouldBe([read[1], read[3], null]);
        pages.SelectMany(static page => page.Users).Select(static user => user.Value).ShouldBe(
            [.. read.Where(id => id == a.Lupita || id == a.Unplaced || id == a.LastDay).Select(id => a.UserOf(id))]);
        (await PagesAsync(worker, TestDatabase.TenantA, a.Alfa, Now, limit: 5)).Select(static page => page.Users.Count).ShouldBe([3, 0], "a full page asks for the next one");

        // The date is that of Mexico City (both ends of a relation included): at 23:59:59 of the 13th the relation that ends that day still counts; at the
        // start of the 14th it does not, and the one hired on the 14th does.
        Guid[] Users(IEnumerable<EmployerWorkerRecipients> all) => [.. all.SelectMany(static page => page.Users).Select(static user => user.Value)];
        Users(await PagesAsync(worker, TestDatabase.TenantA, a.Alfa, Instant.FromUtc(2026, 11, 14, 5, 59, 59), limit: 200))
            .ShouldBe([a.LupitaUser, a.UnplacedUser, a.LastDayUser], ignoreOrder: true);
        Users(await PagesAsync(worker, TestDatabase.TenantA, a.Alfa, Instant.FromUtc(2026, 11, 14, 6, 0), limit: 200))
            .ShouldBe([a.LupitaUser, a.UnplacedUser, a.FutureUser], ignoreOrder: true);

        // The schema identity has no row-level security: an active membership of tenant B that names the suspended worker of A is not their account in A.
        await using (var connection = await database.OpenAsync())
        {
            await AddAccountAsync(connection, TestDatabase.TenantB, Guid.CreateVersion7(), a.Suspended, "Active");
        }

        Users(await PagesAsync(worker, TestDatabase.TenantA, a.Alfa, Now, limit: 200)).ShouldBe([a.LupitaUser, a.UnplacedUser, a.LastDayUser], ignoreOrder: true);

        // Another tenant sees no worker of the employer of A; a page is never empty of bounds.
        var inB = (await PagesAsync(worker, TestDatabase.TenantB, a.Alfa, Now, limit: 200)).ShouldHaveSingleItem();
        inB.Users.ShouldBeEmpty();
        inB.Next.ShouldBeNull();
        foreach (var limit in new[] { 0, EmployerWorkerRecipients.MaxLimit + 1 })
        {
            await Should.ThrowAsync<ArgumentOutOfRangeException>(() => PagesAsync(worker, TestDatabase.TenantA, a.Alfa, Now, limit));
        }
    }

    private Task<TestDatabase> DatabaseAsync() =>
        TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withNotifications: true, withOutbox: true, withDataKeys: true);

    /// <summary>Every page of the workers of <paramref name="employer"/>, asked as the consumer asks, in the scope of <paramref name="tenant"/>.</summary>
    private static async Task<List<EmployerWorkerRecipients>> PagesAsync(ServiceProvider worker, TenantId tenant, Guid employer, Instant at, int limit)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        var recipients = scope.ServiceProvider.GetRequiredService<IRecipientQueries>();
        var pages = new List<EmployerWorkerRecipients>();
        EmployeeId? after = null;
        do
        {
            var page = await recipients.ListWorkersOfEmployerAsync(employer, at, after, limit, Token);
            pages.Add(page);
            after = page.Next;
        }
        while (after is not null && pages.Count < 50);

        return pages;
    }

    /// <summary>
    /// Tenant <paramref name="tenant"/> with plain SQL, as the owner of the database through row-level security: the employers Alfa and Beta, and the workers
    /// of Alfa that a notification can and cannot reach; their accounts in <c>identity</c>.
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database, TenantId tenant, Guid? lupitaUser = null)
    {
        var world = new World(lupitaUser ?? Guid.CreateVersion7());
        var suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        await using (var connection = await database.OpenAsync(tenant))
        {
            await ExecuteAsync(
                connection,
                """
                INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
                VALUES (@alfa, @tenant, N'Alfa', @rfcA, 'Moral', 'Federal', N'{}', 'Active'), (@beta, @tenant, N'Beta', @rfcB, 'Moral', 'Federal', N'{}', 'Active');
                INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
                VALUES (@site, @tenant, @code, N'Centro', 'Office', N'{}', 'America/Mexico_City', 'Active');
                INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
                VALUES (@lupita, @tenant, N'Persona', N'Uno', N'Persona', 1, 0, 'Active'), (@unplaced, @tenant, N'Persona', N'Dos', N'Persona', 1, 0, 'Active'),
                       (@blocked, @tenant, N'Persona', N'Tres', N'Persona', 1, 0, 'Blocked'), (@withoutAccount, @tenant, N'Persona', N'Cuatro', N'Persona', 1, 0, 'Active'),
                       (@suspended, @tenant, N'Persona', N'Cinco', N'Persona', 1, 0, 'Active'), (@terminated, @tenant, N'Persona', N'Seis', N'Persona', 1, 0, 'Active'),
                       (@lastDay, @tenant, N'Persona', N'Siete', N'Persona', 1, 0, 'Active'), (@future, @tenant, N'Persona', N'Ocho', N'Persona', 1, 0, 'Active'),
                       (@betaWorker, @tenant, N'Persona', N'Nueve', N'Persona', 1, 0, 'Active');
                INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
                VALUES (NEWID(), @tenant, @lupita, @alfa, 'A-1', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                       (NEWID(), @tenant, @unplaced, @alfa, 'A-2', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                       (NEWID(), @tenant, @blocked, @alfa, 'A-3', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                       (NEWID(), @tenant, @withoutAccount, @alfa, 'A-4', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                       (NEWID(), @tenant, @suspended, @alfa, 'A-5', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                       (NEWID(), @tenant, @terminated, @alfa, 'A-6', '2026-01-01', '2026-01-01', '2026-11-12', 'Resignation', 0, 'Weekly'),
                       (NEWID(), @tenant, @lastDay, @alfa, 'A-7', '2026-01-01', '2026-01-01', '2026-11-13', 'Resignation', 0, 'Weekly'),
                       (NEWID(), @tenant, @future, @alfa, 'A-8', '2026-11-14', '2026-11-14', NULL, NULL, 0, 'Weekly'),
                       (NEWID(), @tenant, @betaWorker, @beta, 'B-1', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly');
                INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
                VALUES (NEWID(), @tenant, @lupita, @site, '2026-01-01', NULL);
                """,
                ("@tenant", tenant.Value), ("@alfa", world.Alfa), ("@beta", world.Beta), ("@rfcA", "ALF990101" + suffix[..3]), ("@rfcB", "BET990101" + suffix[3..6]),
                ("@site", Guid.CreateVersion7()), ("@code", "MEX-" + suffix[..8]), ("@lupita", world.Lupita), ("@unplaced", world.Unplaced), ("@blocked", world.Blocked),
                ("@withoutAccount", world.WithoutAccount), ("@suspended", world.Suspended), ("@terminated", world.Terminated), ("@lastDay", world.LastDay),
                ("@future", world.Future), ("@betaWorker", world.BetaWorker));
        }

        // The accounts (the schema identity has no row-level security): active for every worker but the one without an account and the suspended one.
        await using (var connection = await database.OpenAsync())
        {
            foreach (var (employee, user, status) in world.Accounts)
            {
                await AddAccountAsync(connection, tenant, user, employee, status);
            }
        }

        return world;
    }

    /// <summary><paramref name="count"/> workers of <paramref name="employer"/> in force, each with an active account; their users.</summary>
    private static async Task<List<Guid>> CrowdAsync(TestDatabase database, TenantId tenant, Guid employer, int count)
    {
        var crowd = Enumerable.Range(1, count).Select(static number => (Number: number, Employee: Guid.CreateVersion7(), User: Guid.CreateVersion7())).ToList();
        await using (var connection = await database.OpenAsync(tenant))
        {
            foreach (var chunk in crowd.Chunk(100))
            {
                await using var command = connection.CreateCommand();
                command.CommandText =
                    "INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState) VALUES "
                    + string.Join(", ", chunk.Select(static person => $"(@e{person.Number}, @tenant, N'Persona', N'Lote', N'Persona', 1, 0, 'Active')"))
                    + "; INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, "
                    + "IsTrustedPosition, PayPeriodFrequency) VALUES "
                    + string.Join(", ", chunk.Select(static person => $"(NEWID(), @tenant, @e{person.Number}, @employer, 'L-{person.Number}', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly')"))
                    + ";";
                command.Parameters.AddWithValue("@tenant", tenant.Value);
                command.Parameters.AddWithValue("@employer", employer);
                foreach (var person in chunk)
                {
                    command.Parameters.AddWithValue($"@e{person.Number}", person.Employee);
                }

                await command.ExecuteNonQueryAsync(Token);
            }
        }

        await using (var connection = await database.OpenAsync())
        {
            foreach (var chunk in crowd.Chunk(100))
            {
                await using var command = connection.CreateCommand();
                command.CommandText =
                    "INSERT INTO [identity].[User] (Id, DisplayName, Status, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount) VALUES "
                    + string.Join(", ", chunk.Select(static person => $"(@u{person.Number}, N'Persona', 'Active', 0, 0, 0, 0, 0)"))
                    + "; INSERT INTO [identity].TenantMembership (UserId, TenantId, EmployeeId, Status, ActivatedAtUtc) VALUES "
                    + string.Join(", ", chunk.Select(static person => $"(@u{person.Number}, @tenant, @e{person.Number}, 'Active', '2026-01-05T16:00:00')"))
                    + ";";
                command.Parameters.AddWithValue("@tenant", tenant.Value);
                foreach (var person in chunk)
                {
                    command.Parameters.AddWithValue($"@u{person.Number}", person.User);
                    command.Parameters.AddWithValue($"@e{person.Number}", person.Employee);
                }

                await command.ExecuteNonQueryAsync(Token);
            }
        }

        return [.. crowd.Select(static person => person.User)];
    }

    private sealed record World(Guid LupitaUser)
    {
        public Guid Alfa { get; } = Guid.CreateVersion7();

        public Guid Beta { get; } = Guid.CreateVersion7();

        public Guid Lupita { get; } = Guid.CreateVersion7();

        public Guid Unplaced { get; } = Guid.CreateVersion7();

        public Guid UnplacedUser { get; } = Guid.CreateVersion7();

        public Guid Blocked { get; } = Guid.CreateVersion7();

        public Guid WithoutAccount { get; } = Guid.CreateVersion7();

        public Guid Suspended { get; } = Guid.CreateVersion7();

        public Guid Terminated { get; } = Guid.CreateVersion7();

        public Guid LastDay { get; } = Guid.CreateVersion7();

        public Guid LastDayUser { get; } = Guid.CreateVersion7();

        public Guid Future { get; } = Guid.CreateVersion7();

        public Guid FutureUser { get; } = Guid.CreateVersion7();

        public Guid BetaWorker { get; } = Guid.CreateVersion7();

        public Guid BetaWorkerUser { get; } = Guid.CreateVersion7();

        public Guid BlockedUser { get; } = Guid.CreateVersion7();

        public Guid SuspendedUser { get; } = Guid.CreateVersion7();

        public Guid TerminatedUser { get; } = Guid.CreateVersion7();

        /// <summary>The accounts: every worker but the one without an account; the suspended one's is suspended.</summary>
        public IReadOnlyList<(Guid Employee, Guid User, string Status)> Accounts =>
        [
            (Lupita, LupitaUser, "Active"), (Unplaced, UnplacedUser, "Active"), (Blocked, BlockedUser, "Active"), (Suspended, SuspendedUser, "Suspended"),
            (Terminated, TerminatedUser, "Active"), (LastDay, LastDayUser, "Active"), (Future, FutureUser, "Active"), (BetaWorker, BetaWorkerUser, "Active"),
        ];

        public Guid UserOf(Guid employee) => Accounts.Single(account => account.Employee == employee).User;
    }
}
