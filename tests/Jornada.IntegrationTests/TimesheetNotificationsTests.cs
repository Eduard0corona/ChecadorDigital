using Jornada.Infrastructure.Outbox;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Center;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.CorrectionNotificationsTests;
using static Jornada.IntegrationTests.MissingPunchEscalationNoticeTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The consumers of N-24 and N-35 in the worker (BLK-F1-028 part 28h-1; 05 §10.2, ADR-011): Attendance adds <c>TimesheetIssuedV1</c> and
/// <c>TimesheetObjectionCaseOpenedV1</c> to the outbox, the dispatcher delivers each one in the scope of the tenant of its envelope, the recipients of
/// Organization give the user of the worker (N-24) or the users of HR who reach the worker today and in the week of the case (N-35, D63 DD-1), and
/// <c>notif.Notification</c> keeps one notification per fact and recipient, in-app, with its push and its e-mail skipped while they are off (D58, D60).
/// Organization and the accounts are those of the escalated missing punch (<see cref="MissingPunchEscalationNoticeTests.TenantAWorldAsync"/>): Beto moved
/// from Norte to Sur on Monday 16 November 2026, and today is Thursday 3 December 2026.
/// </summary>
public sealed class TimesheetNotificationsTests(SqlServerFixture sql)
{
    /// <summary>Thursday 3 December 2026, 12:00 in Mexico City.</summary>
    private static readonly Instant Today = Instant.FromUtc(2026, 12, 3, 18, 0);

    /// <summary>The week of 9 to 15 November 2026: Beto still at Norte.</summary>
    private static readonly LocalDate WeekAtNorte = new(2026, 11, 9);

    /// <summary>The week of 16 to 22 November 2026: Beto at Sur from its first date.</summary>
    private static readonly LocalDate WeekAtSur = new(2026, 11, 16);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task N24_a_version_issued_reaches_its_worker_once_in_app_with_its_week_and_nothing_personal()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = WorkerAt(database);
        var version = Guid.CreateVersion7();

        await PublishAsync(worker, TestDatabase.TenantA, [new TimesheetIssuedV1(version, EmployeeId.From(world.Ana.Employee), WeekAtSur)]);
        await DispatchAsync(worker, database);

        var created = Today.ToDateTimeUtc();
        var expires = (Today + Duration.FromDays(90)).ToDateTimeUtc();
        var id = NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.TimesheetReady, version, UserId.From(world.Ana.User), string.Empty);
        var row = (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        row.ShouldBe(new NotificationRow(
            id, world.Ana.User, "TimesheetReady", false, "TimesheetReady.v1", """{"semana_fin":"2026-11-22","semana_inicio":"2026-11-16"}""",
            $"/mi/semana/{version:D}", "Timesheet", version, created, expires, created, null));
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldBe(
            [(id, "Email", "Skipped", 0, "ChannelDisabled"), (id, "Push", "Skipped", 0, "ChannelDisabled")], ignoreOrder: true);

        var text = NotificationTexts.Read(row.TitleKey, row.PayloadJson);
        (text.Title, text.Body).ShouldBe((
            "Resumen semanal listo",
            "Tu resumen de la semana del lun 16/11 al dom 22/11 está listo. Revísalo y responde si estás de acuerdo; el plazo para responder está en el detalle."));
        ShouldNameNoOne(row, text, world.Ana.Employee);
    }

    [Fact]
    public async Task N24_and_N35_delivered_again_in_the_same_or_another_message_leave_one_notification_per_recipient()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = WorkerAt(database);
        var transport = worker.GetRequiredService<IIntegrationEventTransport>();
        var issued = new TimesheetIssuedV1(Guid.CreateVersion7(), EmployeeId.From(world.Ana.Employee), WeekAtSur);
        var opened = new TimesheetObjectionCaseOpenedV1(Guid.CreateVersion7(), issued.TimesheetId, EmployeeId.From(world.Ana.Employee), WeekAtSur);
        var issuedEnvelope = Envelope(TestDatabase.TenantA, issued);
        var openedEnvelope = Envelope(TestDatabase.TenantA, opened);

        await transport.DeliverAsync(issuedEnvelope, Token);
        await transport.DeliverAsync(openedEnvelope, Token);
        var first = await NotificationsAsync(database, TestDatabase.TenantA);

        // The same message again (the inbox keeps one delivery) and the same facts in new messages (the id keeps one notification).
        await transport.DeliverAsync(issuedEnvelope, Token);
        await transport.DeliverAsync(openedEnvelope, Token);
        await PublishAsync(worker, TestDatabase.TenantA, [issued, opened]);
        await DispatchAsync(worker, database);

        var rows = await NotificationsAsync(database, TestDatabase.TenantA);
        rows.Select(static row => row.Id).ShouldBe(first.Select(static row => row.Id), ignoreOrder: true);
        rows.Select(static row => (row.EventCode, row.RecipientUserId)).ShouldBe(
            [("TimesheetReady", world.Ana.User), ("TimesheetObjectionCaseOpened", world.Hugo.User), ("TimesheetObjectionCaseOpened", world.Elena.User),
                ("TimesheetObjectionCaseOpened", world.Eva.User)],
            ignoreOrder: true);
        (await DeliveriesAsync(database, TestDatabase.TenantA)).Count.ShouldBe(2 + 3, "push and e-mail of N-24, e-mail of each N-35");
        (await InboxAsync(database, issuedEnvelope.MessageId)).ShouldBe([typeof(TimesheetIssuedConsumer).FullName!], "the inbox recorded the one handler once");
    }

    [Fact]
    public async Task N35_reaches_only_HR_who_reach_the_worker_today_and_in_the_week_of_the_case_never_the_worker_nor_an_administrator_without_HR()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = WorkerAt(database);
        var beto = EmployeeId.From(world.Beto.Employee);
        var atNorte = new TimesheetObjectionCaseOpenedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), beto, WeekAtNorte);
        var atSur = new TimesheetObjectionCaseOpenedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), beto, WeekAtSur);
        var ofHugo = new TimesheetObjectionCaseOpenedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), EmployeeId.From(world.Hugo.Employee), WeekAtSur);

        // A week that crosses the transfer (10/11 to 16/11): only its last day is at Sur, so a query that looked at one date only (the first) would miss it.
        var acrossTransfer = new TimesheetObjectionCaseOpenedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), beto, new LocalDate(2026, 11, 10));

        await PublishAsync(worker, TestDatabase.TenantA, [atNorte, atSur, ofHugo, acrossTransfer]);
        await DispatchAsync(worker, database);

        var rows = await NotificationsAsync(database, TestDatabase.TenantA);
        Guid[] RecipientsOf(Guid objectionCase) => [.. rows.Where(row => row.SubjectId == objectionCase).Select(static row => row.RecipientUserId)];

        // D63 DD-1: HR of Norte no longer reaches Beto today, and HR of Sur did not reach him in the week at Norte; the tenant and the employer reach both.
        RecipientsOf(atNorte.ObjectionCaseId).ShouldBe([world.Elena.User, world.Eva.User], ignoreOrder: true);
        RecipientsOf(atSur.ObjectionCaseId).ShouldBe([world.Sara.User, world.Elena.User, world.Eva.User], ignoreOrder: true);

        // Any date of the week counts (D63 DD-1): HR of Sur reaches Beto today and on 16/11, though the first day was at Norte; HR of Norte reached the
        // first six days but not today, so it is left out.
        RecipientsOf(acrossTransfer.ObjectionCaseId).ShouldBe([world.Sara.User, world.Elena.User, world.Eva.User], ignoreOrder: true);
        RecipientsOf(acrossTransfer.ObjectionCaseId).ShouldNotContain(world.Hugo.User);

        // The case of a person of HR reaches the others of their scope, never themselves (the conflict of interest of 28a).
        RecipientsOf(ofHugo.ObjectionCaseId).ShouldBe([world.Elena.User, world.Eva.User], ignoreOrder: true);

        rows.ShouldAllBe(static row => row.EventCode == "TimesheetObjectionCaseOpened" && row.SubjectType == "TimesheetObjectionCase"
            && row.TitleKey == "TimesheetObjectionCaseOpened.v1");
        rows.ShouldNotContain(row => row.RecipientUserId == world.Adan.User, "a tenant administrator without HR is not \"RH del alcance\"");
        rows.ShouldNotContain(row => row.RecipientUserId == world.Beto.User, "the worker who objected");
        rows.ShouldNotContain(row => row.RecipientUserId == world.Mario.User || row.RecipientUserId == world.Nora.User, "managers are not HR");
        foreach (var row in rows)
        {
            row.DeepLink.ShouldBe($"/asistencia/casos-objecion/{row.SubjectId:D}");
            var text = NotificationTexts.Read(row.TitleKey, row.PayloadJson);
            text.Title.ShouldBe("Caso de objeción por revisar");
            ShouldNameNoOne(row, text, world.Beto.Employee);
        }

        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldAllBe(static delivery => delivery.Channel == "Email" && delivery.Status == "Skipped"
            && delivery.LastErrorCode == "ChannelDisabled");
    }

    [Fact]
    public async Task An_event_whose_worker_is_not_of_the_tenant_of_its_envelope_writes_nothing_in_either_tenant()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        var zoe = await TenantBWorldAsync(database);
        var uma = await AddTenantHrAsync(database, TestDatabase.TenantB);
        await using var worker = WorkerAt(database);
        var ana = EmployeeId.From(world.Ana.Employee);

        // A payload of a worker of A in an envelope of B: the recipients are read in B (row-level security and the filter of EF), where Ana is no one, so
        // neither her nor the HR of A is notified, and B's own HR of the whole tenant is not either.
        await PublishAsync(worker, TestDatabase.TenantB,
        [
            new TimesheetIssuedV1(Guid.CreateVersion7(), ana, WeekAtSur),
            new TimesheetObjectionCaseOpenedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), ana, WeekAtSur),
        ]);
        await DispatchAsync(worker, database);
        (await NotificationsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();

        // Control: B's own worker and case reach B's own people, and A still sees none of them.
        var zoeCase = new TimesheetObjectionCaseOpenedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), EmployeeId.From(zoe.Employee), WeekAtSur);
        await PublishAsync(worker, TestDatabase.TenantB, [new TimesheetIssuedV1(Guid.CreateVersion7(), EmployeeId.From(zoe.Employee), WeekAtSur), zoeCase]);
        await DispatchAsync(worker, database);
        (await NotificationsAsync(database, TestDatabase.TenantB)).Select(static row => (row.EventCode, row.RecipientUserId))
            .ShouldBe([("TimesheetReady", zoe.User), ("TimesheetObjectionCaseOpened", uma.User)], ignoreOrder: true);
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
    }

    [Fact]
    public async Task N24_a_worker_who_cannot_read_it_gets_nothing_and_N35_skips_blocked_data_but_not_a_suspended_account()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await ExecuteAsync(connection, "UPDATE org.Employee SET DataLifecycleState = 'Blocked' WHERE Id = @ciro;", ("@ciro", world.Ciro.Employee));
        }

        await using (var connection = await database.OpenAsync())
        {
            await ExecuteAsync(
                connection, "UPDATE [identity].TenantMembership SET Status = 'Suspended' WHERE UserId = @dina AND TenantId = @tenant;",
                ("@dina", world.Dina.User), ("@tenant", TestDatabase.TenantA.Value));
        }

        await using var worker = WorkerAt(database);

        // The preferences of RF-NOT-004 do not exist yet (BLK-F2-007; N-24 is mandatory): whoever cannot read it is the worker whose data is blocked
        // (PRV-023) or whose account is suspended. Neither gets N-24, and the case of the blocked worker notifies no HR either (as the escalated N-14).
        var ciroCase = new TimesheetObjectionCaseOpenedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), EmployeeId.From(world.Ciro.Employee), WeekAtNorte);
        var dinaCase = new TimesheetObjectionCaseOpenedV1(Guid.CreateVersion7(), Guid.CreateVersion7(), EmployeeId.From(world.Dina.Employee), WeekAtNorte);
        await PublishAsync(worker, TestDatabase.TenantA,
        [
            new TimesheetIssuedV1(Guid.CreateVersion7(), EmployeeId.From(world.Ciro.Employee), WeekAtNorte),
            new TimesheetIssuedV1(Guid.CreateVersion7(), EmployeeId.From(world.Dina.Employee), WeekAtNorte),
            ciroCase,
            dinaCase,
        ]);
        await DispatchAsync(worker, database);

        // A suspended account is not blocked data (PRV-024): Dina reads no N-24, but her case is valid and her data are in use, so HR who reach her attend
        // it (recomendación técnica del asistente autorizado por Eduardo, comentario 8205607110). Blocked Ciro gets nothing and notifies no one.
        var rows = await NotificationsAsync(database, TestDatabase.TenantA);
        rows.ShouldNotContain(static row => row.EventCode == "TimesheetReady", "a blocked worker and a suspended account read no N-24");
        rows.ShouldNotContain(row => row.SubjectId == ciroCase.ObjectionCaseId, "a blocked worker is out of every ordinary use (PRV-023), also as the subject of a notice to HR");
        rows.Where(row => row.SubjectId == dinaCase.ObjectionCaseId).Select(static row => row.RecipientUserId)
            .ShouldBe([world.Hugo.User, world.Elena.User, world.Eva.User], ignoreOrder: true, "HR of Norte, of the tenant and of Alfa reach Dina today and in the week of the case");
        rows.ShouldNotContain(row => row.RecipientUserId == world.Dina.User);
    }

    private static void ShouldNameNoOne(NotificationRow row, InAppText text, Guid employee)
    {
        text.Unreadable.ShouldBeNull();
        var stored = string.Join("\n", row.TitleKey, row.PayloadJson, row.DeepLink, text.Title, text.Body);
        foreach (var said in new[] { employee.ToString(), row.RecipientUserId.ToString(), "Persona Prueba", "Prueba", "Alfa", "Norte", "Sur" })
        {
            stored.ShouldNotContain(said, Case.Insensitive, "no name, id of a person, employer or work site in what is stored (D26, PRV-029)");
        }

        // The given and display name of the world is the common word "Persona", which the generic text of N-35 says in lower case ("Una persona a tu
        // cargo"): the name is looked for as written (capitalized), so the template does not fail the check and a name that leaked still would.
        stored.ShouldNotContain("Persona", Case.Sensitive, "no name of the worker in what is stored (D26, PRV-029)");
    }

    private Task<TestDatabase> DatabaseAsync() =>
        TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withNotifications: true, withOutbox: true);

    private static ServiceProvider WorkerAt(TestDatabase database)
    {
        var worker = Worker(database);
        worker.GetRequiredService<FieldEncryptionTests.MutableClock>().Now = Today;
        return worker;
    }
}
