using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Escalation;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Notifications.Templates;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;
using static Jornada.Modules.Notifications.Tests.Events.CorrectionNotificationsTests;

namespace Jornada.Modules.Notifications.Tests.Escalation;

/// <summary>
/// The notice of an escalated missing punch without SQL (BLK-F1-021 part 21g-1; RN-025 "Entrega del aviso", D59): how the row moves between its statuses,
/// the notification each recipient gets, the opaque reference and the minimized alert. The delivery itself, with its transaction, its key and its version,
/// runs over SQL Server in <c>Jornada.IntegrationTests</c> (<c>MissingPunchEscalationNoticeTests</c>).
/// </summary>
public sealed class EscalationNoticeTests
{
    private static readonly Guid Occurrence = Guid.Parse("6b1f8a2c-3d4e-5f60-8a1b-2c3d4e5f6071");
    private static readonly Guid Row = Guid.Parse("5a3f0c1e-1b2d-5c4e-8f60-718293a4b5c6");
    private static readonly Instant Now = Instant.FromUtc(2026, 11, 20, 15, 30, 0) + Duration.FromTicks(12_345);

    private static EscalatedMissingPunch Escalated => new(Occurrence, Row, Worker, Workday, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager);

    [Fact]
    public void A_new_notice_is_pending_with_what_its_event_carries_and_no_attempt()
    {
        var notice = MissingPunchEscalationNotice.Pending(Escalated, EscalationNoticeChannel.Web, Now);

        (notice.OccurrenceId, notice.Channel, notice.MissingPunchId, notice.EmployeeId).ShouldBe((Occurrence, EscalationNoticeChannel.Web, Row, Worker));
        (notice.WorkdayDate, notice.MissingType, notice.RecipientCategory).ShouldBe((new DateOnly(2026, 11, 12), MissingPunchKind.ClockOut, MissingPunchRecipient.Manager));
        notice.Status.ShouldBe(EscalationNoticeStatus.Pending);
        notice.Attempts.ShouldBe((short)0);
        (notice.LastAttemptAtUtc, notice.DeliveredAtUtc, notice.ClosedReason).ShouldBe((null, null, null));
        notice.CreatedAtUtc.ShouldBe(new DateTime(2026, 11, 20, 15, 30, 0, 1, DateTimeKind.Utc), "06 §1: datetime2(3), truncated to the millisecond");
        notice.IsFinal.ShouldBeFalse();
    }

    [Fact]
    public void A_notice_without_a_recipient_stays_open_and_a_later_attempt_delivers_it_once()
    {
        var notice = MissingPunchEscalationNotice.Pending(Escalated, EscalationNoticeChannel.Web, Now);

        notice.MarkUnroutable(Now);
        (notice.Status, notice.Attempts, notice.IsFinal).ShouldBe((EscalationNoticeStatus.Unroutable, (short)1, false));
        notice.LastAttemptAtUtc.ShouldBe(new DateTime(2026, 11, 20, 15, 30, 0, 1, DateTimeKind.Utc));
        notice.DeliveredAtUtc.ShouldBeNull();

        var later = Now + Duration.FromMinutes(15);
        notice.MarkDelivered(later);
        (notice.Status, notice.Attempts, notice.IsFinal).ShouldBe((EscalationNoticeStatus.Delivered, (short)2, true));
        notice.DeliveredAtUtc.ShouldBe(notice.LastAttemptAtUtc);
        notice.UpdatedAtUtc.ShouldBe(notice.LastAttemptAtUtc);
        notice.ClosedReason.ShouldBeNull();

        // Final: no reminder, no second delivery, no close after it (RN-025).
        Should.Throw<InvalidOperationException>(() => notice.MarkDelivered(later));
        Should.Throw<InvalidOperationException>(() => notice.MarkUnroutable(later));
        Should.Throw<InvalidOperationException>(() => notice.Close(later));
        notice.Attempts.ShouldBe((short)2);
    }

    [Fact]
    public void A_notice_of_an_occurrence_resolved_before_its_delivery_closes_as_resolved_and_is_final()
    {
        var notice = MissingPunchEscalationNotice.Pending(Escalated, EscalationNoticeChannel.Web, Now);

        notice.Close(Now);

        (notice.Status, notice.ClosedReason, notice.Attempts, notice.IsFinal).ShouldBe((EscalationNoticeStatus.Closed, EscalationClosedReason.Resolved, (short)1, true));
        notice.DeliveredAtUtc.ShouldBeNull();
        Should.Throw<InvalidOperationException>(() => notice.MarkDelivered(Now));
    }

    [Fact]
    public void The_count_of_attempts_stops_at_the_largest_smallint_instead_of_failing_a_delivery()
    {
        var notice = MissingPunchEscalationNotice.Pending(Escalated, EscalationNoticeChannel.Web, Now);
        notice.Attempts = short.MaxValue - 1;

        notice.MarkUnroutable(Now);
        notice.Attempts.ShouldBe(short.MaxValue);
        notice.MarkUnroutable(Now);
        notice.Attempts.ShouldBe(short.MaxValue);
    }

    [Fact]
    public void Each_recipient_gets_one_notification_about_the_occurrence_with_the_type_and_the_date_and_no_more()
    {
        var draft = EscalationNotifications.Notice(TenantA, Occurrence, Worker, Workday, MissingPunchKind.ClockOut, Lupita);

        draft.Definition.ShouldBeSameAs(NotificationCatalog.MissingPunchEscalated);
        (draft.Recipient, draft.SubjectId).ShouldBe((Lupita, Occurrence), "SubjectId = OccurrenceId (06 ENT-MissingPunchEscalationNotice)");
        NotificationSubjects.Of(draft.Definition.Code).ShouldBe(NotificationSubjectType.MissingPunchOccurrence);
        draft.PayloadJson.ShouldBe("""{"fecha_jornada":"2026-11-12","tipo_registro":"ClockOut"}""", "the type and the date only: no name, no worker");
        draft.PayloadJson.ShouldNotContain(Worker.Value.ToString("D", CultureInfo.InvariantCulture), Case.Insensitive);
        draft.DeepLink.ShouldBe($"/employees/{Worker.Value:D}/workdays/2026-11-12", "the workday of the worker (UX-055, 07; PA-021-27)");
        NotificationPayload.TryRead(draft.Definition, draft.PayloadJson, out var values, out var problem).ShouldBeTrue(problem?.ToString());
        draft.Definition.Render(NotificationChannel.InApp, values!).Body
            .ShouldBe("Una persona a tu cargo no registró su salida del jue 12/11 y sigue sin corregirse. Revisa su jornada para proponer la corrección.");

        // By web only, whatever the channels of the environment: no delivery by push or e-mail is planned or recorded.
        foreach (var switches in new[] { ChannelSwitches.Off, new ChannelSwitches(PushEnabled: true, EmailEnabled: true) })
        {
            var plan = draft.PlanFor(switches);
            plan.Deliveries.ShouldBeEmpty();
            plan.Attempted.ShouldBe([NotificationChannel.InApp]);
        }
    }

    [Fact]
    public void The_notification_of_a_recipient_has_the_same_id_on_every_delivery_of_the_occurrence_and_another_one_for_anything_else()
    {
        var id = EscalationNotifications.Notice(TenantA, Occurrence, Worker, Workday, MissingPunchKind.ClockOut, Lupita).Id;

        id.ShouldBe(NotificationIds.Of(TenantA, NotificationEventCode.MissingPunchEscalated, Occurrence, Lupita, string.Empty));
        EscalationNotifications.Notice(TenantA, Occurrence, Worker, Workday, MissingPunchKind.ClockOut, Lupita).Id.ShouldBe(id, "the event again, or the reconciliation");
        new[]
        {
            EscalationNotifications.Notice(TenantB, Occurrence, Worker, Workday, MissingPunchKind.ClockOut, Lupita).Id,
            EscalationNotifications.Notice(TenantA, Guid.CreateVersion7(), Worker, Workday, MissingPunchKind.ClockOut, Lupita).Id,
            EscalationNotifications.Notice(TenantA, Occurrence, Worker, Workday, MissingPunchKind.ClockOut, UserId.From(Guid.CreateVersion7())).Id,
            PunchNotifications.MissingPunch(TenantA, new MissingPunchDetectedV1(Worker, Workday, Occurrence, MissingPunchKind.ClockOut), Lupita, Now).Id,
        }.ShouldAllBe(other => other != id, "another tenant, another occurrence (a reopening), another recipient, the N-14 of the worker");
    }

    [Fact]
    public void The_link_is_a_path_of_the_application_that_the_check_of_the_table_accepts()
    {
        var link = EscalationNotifications.DeepLink(Worker, new LocalDate(2026, 1, 5));

        link.ShouldBe($"/employees/{Worker.Value:D}/workdays/2026-01-05");
        link.ShouldMatch("^/[!-~]+$");
        link.ShouldNotStartWith("//");
        link.ShouldNotContain('\\');
        link.Length.ShouldBeLessThanOrEqualTo(NotificationsVocabulary.DeepLinkLength);
    }

    [Fact]
    public void The_reference_of_a_notice_is_opaque_stable_and_computable_by_whoever_operates_the_tenant()
    {
        var reference = EscalationNoticeReference.Of(TenantA, Occurrence, EscalationNoticeChannel.Web);

        reference.ShouldMatch("^[0-9a-f]{24}$");
        reference.ShouldBe(EscalationNoticeReference.Of(TenantA, Occurrence, EscalationNoticeChannel.Web));
        var text = $"jornada/missing-punch-escalation-notice/v1|{TenantA.Value:D}|{Occurrence:D}|Web";
        reference.ShouldBe(Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(text)))[..24], "HASHBYTES('SHA2_256', varchar) in SQL gives it too");
        EscalationNoticeReference.Of(TenantB, Occurrence, EscalationNoticeChannel.Web).ShouldNotBe(reference);
        EscalationNoticeReference.Of(TenantA, Guid.CreateVersion7(), EscalationNoticeChannel.Web).ShouldNotBe(reference);
        foreach (var part in Fragments(Occurrence).Concat(Fragments(TenantA.Value)))
        {
            reference.ShouldNotContain(part, Case.Insensitive);
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void The_alert_of_a_notice_without_a_recipient_carries_only_the_tenant_a_count_and_the_reference()
    {
        using var counter = new MetricCollector<long>(JornadaTelemetry.Meter, EscalationNoticeAlerts.UnroutableName);
        var logs = new FakeLogger<EscalationNoticeTests>();
        var reference = EscalationNoticeReference.Of(TenantA, Occurrence, EscalationNoticeChannel.Web);

        EscalationNoticeAlerts.Unroutable(logs, TenantA, reference);

        var record = logs.Collector.GetSnapshot().ShouldHaveSingleItem();
        (record.Level, record.Id.Id).ShouldBe((LogLevel.Warning, EscalationNoticeAlerts.UnroutableEventId));
        record.StructuredState!.Where(static pair => pair.Key != "{OriginalFormat}").Select(static pair => pair.Key)
            .ShouldBe(["Tenant", "Count", "Reference"], ignoreOrder: true);
        record.GetStructuredStateValue("Count").ShouldBe("1");
        record.GetStructuredStateValue("Reference").ShouldBe(reference);
        record.Message.ShouldContain(TenantA.Value.ToString("D", CultureInfo.InvariantCulture), Case.Insensitive);
        var text = record.Message + " " + string.Join(" ", record.StructuredState!.Select(static pair => pair.Value));
        foreach (var personal in Fragments(Occurrence).Concat(Fragments(Worker.Value)).Concat(Fragments(Row)).Append("2026-11-12").Append("ClockOut"))
        {
            text.ShouldNotContain(personal, Case.Insensitive);
        }

        var measurement = counter.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Value.ShouldBe(1);
        measurement.Tags.ToDictionary(static tag => tag.Key, static tag => tag.Value).ShouldBe(new Dictionary<string, object?>
        {
            [JornadaTelemetry.Tags.TenantId] = TenantA.Value.ToString("D", CultureInfo.InvariantCulture),
            [JornadaTelemetry.Tags.NotificationEvent] = nameof(NotificationEventCode.MissingPunchEscalated),
        });
        measurement.Tags.Keys.ShouldAllBe(static key => JornadaTelemetry.AllowedTagNames.Contains(key));
    }

    [Fact]
    public void The_event_gives_the_notice_its_occurrence_and_its_category_as_a_hint()
    {
        var escalated = new MissingPunchEscalatedV1(
            MissingPunchId: Row, OccurrenceId: Occurrence, Worker, Workday, MissingPunchKind.BreakEnd, DetectedAt: Now, Recipient: MissingPunchRecipient.Hr);

        EscalatedMissingPunch.Of(escalated).ShouldBe(new EscalatedMissingPunch(Occurrence, Row, Worker, Workday, MissingPunchKind.BreakEnd, MissingPunchRecipient.Hr));
    }

    [Fact]
    public void The_columns_and_checks_of_the_notice_take_exactly_its_enumerations()
    {
        Enum.GetNames<EscalationNoticeChannel>().ShouldBe(["Web"], "D59: by web; e-mail and push would be other notices");
        Enum.GetNames<EscalationNoticeStatus>().ShouldBe(["Pending", "Unroutable", "Delivered", "Closed"], "06 ENT-MissingPunchEscalationNotice");
        Enum.GetNames<EscalationClosedReason>().ShouldBe(["Resolved"]);
        Enum.GetNames<EscalationNoticeChannel>().ShouldAllBe(static name => name.Length <= NotificationsVocabulary.NoticeChannelLength);
        Enum.GetNames<EscalationNoticeStatus>().ShouldAllBe(static name => name.Length <= NotificationsVocabulary.NoticeStatusLength);
        Enum.GetNames<EscalationClosedReason>().ShouldAllBe(static name => name.Length <= NotificationsVocabulary.NoticeClosedReasonLength);
        Enum.GetNames<MissingPunchKind>().ShouldAllBe(static name => name.Length <= NotificationsVocabulary.NoticeMissingTypeLength);
        Enum.GetNames<MissingPunchRecipient>().ShouldAllBe(static name => name.Length <= NotificationsVocabulary.NoticeRecipientCategoryLength);

        NotificationsVocabulary.NoticeChannelCheck.ShouldBe("[Channel] IN ('Web')");
        NotificationsVocabulary.NoticeStatusCheck.ShouldBe("[Status] IN ('Pending', 'Unroutable', 'Delivered', 'Closed')");
        NotificationsVocabulary.NoticeMissingTypeCheck.ShouldBe("[MissingType] IN ('ClockIn', 'ClockOut', 'BreakStart', 'BreakEnd')");
        NotificationsVocabulary.NoticeRecipientCategoryCheck.ShouldBe("[RecipientCategory] IN ('Manager', 'Hr')");
        NotificationsVocabulary.NoticeRetryFilter.ShouldBe("[Status] IN ('Pending', 'Unroutable')", "06: the filtered index of the reconciliation");
    }

    /// <summary>A GUID as it could be written (with and without hyphens, and its last group): none of them may appear in what leaves the process.</summary>
    private static IEnumerable<string> Fragments(Guid value) =>
    [
        value.ToString("D", CultureInfo.InvariantCulture),
        value.ToString("N", CultureInfo.InvariantCulture),
        value.ToString("D", CultureInfo.InvariantCulture)[^12..],
    ];
}
