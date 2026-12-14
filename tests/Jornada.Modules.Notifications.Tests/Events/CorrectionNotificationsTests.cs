using System.Text.RegularExpressions;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Templates;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Events;

/// <summary>
/// The notifications of the corrections to the worker as their consumers decide them (BLK-F1-021 part 21e-1; 09 §7.2): N-07 for a proposal of the employer,
/// N-08 for its reminder with the last day to answer, N-10 for a resolution without agreement; one per event, in-app only while push and e-mail are off.
/// </summary>
public sealed partial class CorrectionNotificationsTests
{
    internal static readonly TenantId TenantA = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a001"));
    internal static readonly TenantId TenantB = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000b001"));
    internal static readonly UserId Lupita = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000c1"));
    internal static readonly EmployeeId Worker = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000e1"));
    internal static readonly Guid Correction = Guid.Parse("0199c000-0000-7000-8000-0000000000f1");

    /// <summary>Thursday 12 November 2026, the workday the correction changes.</summary>
    internal static readonly LocalDate Workday = new(2026, 11, 12);

    /// <summary>The last instant of Tuesday 17 November 2026 in Mexico City (UTC−6): the deadline of 09 §7.2 N-08 (its example writes "lun 17/11").</summary>
    internal static readonly Instant DueAt = Instant.FromUtc(2026, 11, 18, 5, 59, 59) + Duration.FromMilliseconds(999);

    private static readonly DateTimeZone MexicoCity = JornadaTzdb.Provider["America/Mexico_City"];

    [Fact]
    public void A_proposal_of_the_employer_notifies_the_worker_and_a_request_of_their_own_does_not()
    {
        CorrectionNotifications.NotifiesProposal(CorrectionStatusCode.PendingEmployee).ShouldBeTrue();
        foreach (var status in Enum.GetValues<CorrectionStatusCode>().Where(static status => status != CorrectionStatusCode.PendingEmployee))
        {
            CorrectionNotifications.NotifiesProposal(status).ShouldBeFalse($"{status}: N-07 is the proposal that waits for the worker");
            Should.Throw<ArgumentException>(() => CorrectionNotifications.Proposed(TenantA, new(Correction, Worker, Workday, status), Lupita));
        }
    }

    [Fact]
    public void Only_a_correction_applied_without_the_agreement_of_the_worker_notifies_its_resolution()
    {
        CorrectionNotifications.NotifiesResolution(CorrectionStatusCode.EmployerResolved).ShouldBeTrue();
        foreach (var status in Enum.GetValues<CorrectionStatusCode>().Where(static status => status != CorrectionStatusCode.EmployerResolved))
        {
            CorrectionNotifications.NotifiesResolution(status).ShouldBeFalse($"{status}: N-10 is the dispute of RN-164");
            Should.Throw<ArgumentException>(() => CorrectionNotifications.Resolved(TenantA, new(Correction, Worker, Workday, status), Lupita));
        }
    }

    [Fact]
    public void N07_a_proposal_reaches_the_worker_in_app_with_the_date_of_the_workday_and_opens_their_correction()
    {
        var draft = CorrectionNotifications.Proposed(TenantA, new(Correction, Worker, Workday, CorrectionStatusCode.PendingEmployee), Lupita);

        draft.Definition.ShouldBeSameAs(NotificationCatalog.CorrectionProposed);
        (draft.Recipient, draft.SubjectId).ShouldBe((Lupita, Correction));
        draft.PayloadJson.ShouldBe("""{"fecha_jornada":"2026-11-12"}""", "the raw value, in-app only (PA-021-10)");
        draft.DeepLink.ShouldBe($"/mi/correcciones/{Correction:D}", "09 §3.2, UX-023 (PA-021-16)");
        InApp(draft).Body.ShouldBe("Hay un cambio propuesto en tu registro del jue 12/11. Revísalo y responde si estás de acuerdo.");
        draft.PlanFor(ChannelSwitches.Off).Deliveries.ShouldBe(
            [new(NotificationChannel.Push, false, SkipReason.ChannelDisabled), new(NotificationChannel.Email, false, SkipReason.ChannelDisabled)],
            "push and e-mail are off (D58, D60): it arrives in-app, and the record of deliveries says why");
        draft.PlanFor(ChannelSwitches.Off).Attempted.ShouldBe([NotificationChannel.InApp]);
    }

    [Fact]
    public void N10_a_resolution_without_agreement_reaches_the_worker_in_app_with_the_date_of_the_workday()
    {
        var draft = CorrectionNotifications.Resolved(TenantA, new(Correction, Worker, Workday, CorrectionStatusCode.EmployerResolved), Lupita);

        draft.Definition.ShouldBeSameAs(NotificationCatalog.CorrectionEmployerResolved);
        draft.PayloadJson.ShouldBe("""{"fecha_jornada":"2026-11-12"}""");
        draft.DeepLink.ShouldBe($"/mi/correcciones/{Correction:D}");
        InApp(draft).Body.ShouldStartWith("Se aplicó un cambio en tu registro del jue 12/11 sin tu acuerdo.");
        draft.PlanFor(ChannelSwitches.Off).Attempted.ShouldBe([NotificationChannel.InApp]);
    }

    [Fact]
    public void N08_a_reminder_reaches_the_worker_in_app_with_the_last_day_to_answer_in_their_zone()
    {
        var draft = CorrectionNotifications.Reminder(TenantA, new(Correction, Worker, Workday, 3, DueAt), Lupita, MexicoCity);

        draft.Definition.ShouldBeSameAs(NotificationCatalog.CorrectionReminder);
        draft.PayloadJson.ShouldBe("""{"fecha_jornada":"2026-11-12","fecha_limite":"2026-11-17"}""");
        InApp(draft).Body.ShouldBe("El cambio propuesto en tu registro del jue 12/11 vence pronto. Responde a más tardar el mar 17/11.");
        draft.PlanFor(ChannelSwitches.Off).Deliveries.ShouldBe([new(NotificationChannel.Push, false, SkipReason.ChannelDisabled), new(NotificationChannel.Email, true, SkipReason.ChannelDisabled)]);
    }

    [Theory]
    [InlineData("America/Mexico_City", "America/Mexico_City")]
    [InlineData("America/Mexico_City", "America/Cancun")]
    [InlineData("America/Mexico_City", "America/Tijuana")]
    [InlineData("America/Cancun", "America/Tijuana")]
    [InlineData("America/Tijuana", "America/Cancun")]
    [InlineData("America/Mazatlan", "America/Merida")]
    public void N08_the_last_day_to_answer_is_the_day_the_deadline_ends_wherever_the_worker_is_in_Mexico(string zoneOfTheCorrection, string zoneOfTheWorker)
    {
        // CorrectionDeadline.ResponseDue: the last millisecond of a day in the zone of the correction. Summer and winter: Tijuana changes its offset.
        foreach (var day in new[] { new LocalDate(2026, 11, 17), new LocalDate(2027, 7, 19) })
        {
            var dueAt = day.PlusDays(1).AtStartOfDayInZone(JornadaTzdb.Provider[zoneOfTheCorrection]).ToInstant() - Duration.FromMilliseconds(1);

            CorrectionNotifications.LastDayToAnswer(dueAt, JornadaTzdb.Provider[zoneOfTheWorker])
                .ShouldBe(day, $"{zoneOfTheCorrection} → {zoneOfTheWorker}: never a day more than the worker has, never a day less");
        }
    }

    [Fact]
    public void One_notification_per_event_the_same_event_again_has_the_same_id_and_another_tenant_recipient_or_correction_another()
    {
        var proposed = new CorrectionProposedV1(Correction, Worker, Workday, CorrectionStatusCode.PendingEmployee);
        var id = CorrectionNotifications.Proposed(TenantA, proposed, Lupita).Id;

        CorrectionNotifications.Proposed(TenantA, proposed, Lupita).Id.ShouldBe(id, "a second delivery of the event finds the same notification");
        id.ShouldBe(NotificationIds.Of(TenantA, NotificationEventCode.CorrectionProposed, Correction, Lupita, string.Empty));
        id.Version.ShouldBe(5, "RFC 9562: a UUIDv5");
        new[]
        {
            CorrectionNotifications.Proposed(TenantB, proposed, Lupita).Id,
            CorrectionNotifications.Proposed(TenantA, proposed, UserId.From(Guid.CreateVersion7())).Id,
            CorrectionNotifications.Proposed(TenantA, proposed with { CorrectionId = Guid.CreateVersion7() }, Lupita).Id,
            CorrectionNotifications.Resolved(TenantA, new(Correction, Worker, Workday, CorrectionStatusCode.EmployerResolved), Lupita).Id,
            CorrectionNotifications.Reminder(TenantA, new(Correction, Worker, Workday, 3, DueAt), Lupita, MexicoCity).Id,
        }.ShouldAllBe(other => other != id);

        // The reminder: one per correction, deadline and days before it (the remark of CorrectionReminderDueV1).
        var reminder = new CorrectionReminderDueV1(Correction, Worker, Workday, 3, DueAt);
        var reminderId = CorrectionNotifications.Reminder(TenantA, reminder, Lupita, MexicoCity).Id;
        CorrectionNotifications.Reminder(TenantA, reminder, Lupita, MexicoCity).Id.ShouldBe(reminderId, "the job of reminders runs at least once");
        CorrectionNotifications.Reminder(TenantA, reminder with { DaysBefore = 1 }, Lupita, MexicoCity).Id.ShouldNotBe(reminderId, "the reminder of 1 day before");
        CorrectionNotifications.Reminder(TenantA, reminder with { ResponseDueAt = DueAt + Duration.FromDays(2) }, Lupita, MexicoCity).Id
            .ShouldNotBe(reminderId, "a deadline moved later gets its reminders again");
    }

    [Fact]
    public void The_deep_link_is_a_path_of_the_application_that_the_check_of_the_table_accepts()
    {
        // CK_Notification_DeepLink: one leading slash, no backslash, visible ASCII (NotificationsVocabulary.DeepLinkCheck).
        var link = CorrectionNotifications.DeepLink(Correction);
        link.ShouldMatch("^/[!-~]+$");
        link.ShouldNotStartWith("//");
        link.ShouldNotContain('\\');
    }

    [Fact]
    [Trait("TST", "TST-075")]
    [Trait("PRV", "PRV-029")]
    public void TST_075_the_push_and_the_email_of_a_notification_of_a_correction_carry_no_value_of_its_payload()
    {
        var link = new Uri("https://app.example.mx/notificaciones/0199c000-0000-7000-8000-000000000001");
        foreach (var draft in new[]
        {
            CorrectionNotifications.Proposed(TenantA, new(Correction, Worker, Workday, CorrectionStatusCode.PendingEmployee), Lupita),
            CorrectionNotifications.Reminder(TenantA, new(Correction, Worker, Workday, 1, DueAt), Lupita, MexicoCity),
            CorrectionNotifications.Resolved(TenantA, new(Correction, Worker, Workday, CorrectionStatusCode.EmployerResolved), Lupita),
        })
        {
            NotificationPayload.TryRead(draft.Definition, draft.PayloadJson, out var values, out _).ShouldBeTrue();
            values!.Url("enlace", link);
            var inApp = draft.Definition.Render(NotificationChannel.InApp, values);
            var written = DateWritten().Matches(inApp.Body).Select(static match => match.Value).ToList();
            written.ShouldNotBeEmpty($"control: the in-app text of {draft.Definition.CatalogId} writes its dates");
            foreach (var channel in new[] { NotificationChannel.Push, NotificationChannel.Email }.Where(channel => draft.Definition.TemplateFor(channel) is not null))
            {
                var message = draft.Definition.Render(channel, values);
                foreach (var value in written.Append("2026-11-12").Append("2026-11-17").Append(Correction.ToString("D")))
                {
                    (message.Title + "\n" + message.Body).ShouldNotContain(value, Case.Insensitive, $"{draft.Definition.CatalogId} {channel} (D22, D26)");
                }
            }
        }
    }

    private static RenderedMessage InApp(NotificationDraft draft)
    {
        NotificationPayload.TryRead(draft.Definition, draft.PayloadJson, out var values, out var problem).ShouldBeTrue(problem?.ToString());
        return draft.Definition.Render(NotificationChannel.InApp, values!);
    }

    [GeneratedRegex(@"[a-záéíóú]{3} [0-9]{2}/[0-9]{2}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DateWritten();
}
