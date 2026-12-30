using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Templates;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Notifications.Tests.Events.CorrectionNotificationsTests;

namespace Jornada.Modules.Notifications.Tests.Events;

/// <summary>
/// The notifications of the weekly summary as their consumers decide them (BLK-F1-028 part 28h-1; 09 §7.2): N-24 to the worker for a version issued, N-35
/// to a user of HR for a case of objection; the week in-app only, nothing personal in the push or the e-mail, one per fact and recipient.
/// </summary>
public sealed class TimesheetNotificationsTests
{
    internal static readonly Guid Timesheet = Guid.Parse("0199c000-0000-7000-8000-0000000002a1");
    internal static readonly Guid ObjectionCase = Guid.Parse("0199c000-0000-7000-8000-0000000002b1");
    internal static readonly UserId HrUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000002c1"));
    internal static readonly LocalDate WeekStart = new(2026, 11, 2);

    internal static TimesheetIssuedV1 Issued => new(Timesheet, Worker, WeekStart);

    internal static TimesheetObjectionCaseOpenedV1 Opened => new(ObjectionCase, Timesheet, Worker, WeekStart);

    [Fact]
    public void N24_a_version_issued_reaches_its_worker_in_app_with_its_week_and_opens_the_summary()
    {
        var draft = TimesheetNotifications.Ready(TenantA, Issued, Lupita);

        draft.Definition.ShouldBeSameAs(NotificationCatalog.TimesheetReady);
        draft.Definition.CatalogId.ShouldBe("N-24");
        (draft.Recipient, draft.SubjectId).ShouldBe((Lupita, Timesheet));
        NotificationSubjects.Of(draft.Definition.Code).ShouldBe(NotificationSubjectType.Timesheet);
        draft.PayloadJson.ShouldBe("""{"semana_fin":"2026-11-08","semana_inicio":"2026-11-02"}""", "only the week of the event, in-app (PA-021-10)");
        draft.DeepLink.ShouldBe($"/mi/semana/{Timesheet:D}", "09 §3.2 /mi/semana/{id}, UX-024 (part 28g-1)");
        InApp(draft).ShouldBe(new RenderedMessage(
            "Resumen semanal listo",
            "Tu resumen de la semana del lun 02/11 al dom 08/11 está listo. Revísalo y responde si estás de acuerdo; el plazo para responder está en el detalle."));
        draft.PlanFor(ChannelSwitches.Off).Deliveries.ShouldBe(
            [new(NotificationChannel.Push, false, SkipReason.ChannelDisabled), new(NotificationChannel.Email, true, SkipReason.ChannelDisabled)],
            "push and its fallback e-mail are off (D58, D60)");
        draft.Id.ShouldBe(NotificationIds.Of(TenantA, NotificationEventCode.TimesheetReady, Timesheet, Lupita, string.Empty));
        TimesheetNotifications.Ready(TenantA, Issued, Lupita).Id.ShouldBe(draft.Id, "the same version delivered again (one per version and worker)");
        TimesheetNotifications.Ready(TenantB, Issued, Lupita).Id.ShouldNotBe(draft.Id, "the key carries the tenant");
        TimesheetNotifications.Ready(TenantA, Issued with { TimesheetId = Guid.CreateVersion7() }, Lupita).Id.ShouldNotBe(draft.Id, "a new version is a new notice");
    }

    [Fact]
    public void N35_a_case_reaches_a_user_of_HR_in_app_with_its_week_and_not_the_worker_and_opens_the_case()
    {
        var draft = TimesheetNotifications.CaseOpened(TenantA, Opened, HrUser);

        draft.Definition.ShouldBeSameAs(NotificationCatalog.TimesheetObjectionCaseOpened);
        draft.Definition.CatalogId.ShouldBe("N-35");
        (draft.Recipient, draft.SubjectId).ShouldBe((HrUser, ObjectionCase));
        NotificationSubjects.Of(draft.Definition.Code).ShouldBe(NotificationSubjectType.TimesheetObjectionCase);
        draft.PayloadJson.ShouldBe("""{"semana_fin":"2026-11-08","semana_inicio":"2026-11-02"}""");
        draft.DeepLink.ShouldBe($"/asistencia/casos-objecion/{ObjectionCase:D}", "the case of part 28g-2b-2");
        InApp(draft).ShouldBe(new RenderedMessage(
            "Caso de objeción por revisar",
            "Una persona a tu cargo objetó días de su resumen de la semana del lun 02/11 al dom 08/11. Revisa el caso para resolverlo."));
        draft.PlanFor(ChannelSwitches.Off).Deliveries.ShouldBe(
            [new(NotificationChannel.Email, false, SkipReason.ChannelDisabled)], "e-mail is off (D58); 09 §7.2 N-35 has no push");
        draft.Id.ShouldBe(NotificationIds.Of(TenantA, NotificationEventCode.TimesheetObjectionCaseOpened, ObjectionCase, HrUser, string.Empty));
        TimesheetNotifications.CaseOpened(TenantA, Opened, Lupita).Id.ShouldNotBe(draft.Id, "one per case and user of HR");
    }

    [Fact]
    public void Neither_notice_carries_an_id_or_a_name_in_its_text_and_their_push_and_email_carry_no_value()
    {
        foreach (var draft in new[] { TimesheetNotifications.Ready(TenantA, Issued, Lupita), TimesheetNotifications.CaseOpened(TenantA, Opened, HrUser) })
        {
            var inApp = InApp(draft);
            foreach (var id in new[] { Timesheet, ObjectionCase, Worker.Value, Lupita.Value, HrUser.Value, TenantA.Value })
            {
                (inApp.Title + inApp.Body + draft.PayloadJson).ShouldNotContain(id.ToString(), Case.Insensitive);
            }

            NotificationPayload.TryRead(draft.Definition, draft.PayloadJson, out var values, out _).ShouldBeTrue();
            values!.Url("enlace", new Uri("https://app.example.mx/notificaciones/0193f3aa-0000-7000-8000-000000000001"));
            foreach (var channel in draft.Definition.TemplateChannels.Where(static channel => channel != NotificationChannel.InApp))
            {
                var message = draft.Definition.Render(channel, values);
                (message.Title + message.Body).ShouldNotContain("02/11", Case.Sensitive, $"{draft.Definition.CatalogId} {channel} (D26, TST-075)");
                (message.Title + message.Body).ShouldNotContain("08/11", Case.Sensitive, $"{draft.Definition.CatalogId} {channel} (D26, TST-075)");
            }
        }
    }

    [Fact]
    public void An_event_with_an_empty_id_is_not_well_formed_and_writes_no_notice()
    {
        TimesheetNotifications.IsWellFormed(Issued).ShouldBeTrue();
        TimesheetNotifications.IsWellFormed(Opened).ShouldBeTrue();

        TimesheetIssuedV1[] issued = [Issued with { TimesheetId = Guid.Empty }, Issued with { EmployeeId = default }];
        foreach (var malformed in issued)
        {
            TimesheetNotifications.IsWellFormed(malformed).ShouldBeFalse();
            Should.Throw<ArgumentException>(() => TimesheetNotifications.Ready(TenantA, malformed, Lupita));
        }

        TimesheetObjectionCaseOpenedV1[] opened =
        [
            Opened with { ObjectionCaseId = Guid.Empty },
            Opened with { TimesheetId = Guid.Empty },
            Opened with { EmployeeId = default },
            Opened with { ObjectionCaseId = Timesheet },
        ];
        foreach (var malformed in opened)
        {
            TimesheetNotifications.IsWellFormed(malformed).ShouldBeFalse();
            Should.Throw<ArgumentException>(() => TimesheetNotifications.CaseOpened(TenantA, malformed, HrUser));
        }
    }

    [Theory]
    [InlineData("2026-12-28", "2027-01-03")]
    [InlineData("2027-03-08", "2027-03-14")]
    public void The_week_ends_six_days_after_it_starts_across_a_year_and_a_change_of_time(string start, string end)
    {
        var first = NodaTime.Text.LocalDatePattern.Iso.Parse(start).Value;
        TimesheetNotifications.LastDate(first).ShouldBe(NodaTime.Text.LocalDatePattern.Iso.Parse(end).Value, "RN-006: seven dates");
        TimesheetNotifications.Ready(TenantA, Issued with { WeekStart = first }, Lupita).PayloadJson
            .ShouldBe($$"""{"semana_fin":"{{end}}","semana_inicio":"{{start}}"}""");
    }

    private static RenderedMessage InApp(NotificationDraft draft)
    {
        NotificationPayload.TryRead(draft.Definition, draft.PayloadJson, out var values, out var problem).ShouldBeTrue(problem?.ToString());
        return draft.Definition.Render(NotificationChannel.InApp, values!);
    }
}
