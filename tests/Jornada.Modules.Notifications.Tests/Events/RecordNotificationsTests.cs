using System.Text.RegularExpressions;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Templates;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;
using static Jornada.Modules.Notifications.Tests.Events.CorrectionNotificationsTests;

namespace Jornada.Modules.Notifications.Tests.Events;

/// <summary>
/// The notifications of the record of the worker and of the agreement as their consumers decide them (BLK-F1-021 part 21e-2; 09 §7.2): N-12 for a punch
/// validated by a review, N-14 for a missing punch with its type and the date of its workday, N-25 for a version of the agreement every worker must accept;
/// one per fact, in-app only while push and e-mail are off.
/// </summary>
public sealed partial class RecordNotificationsTests
{
    internal static readonly Guid Punch = Guid.Parse("0199c000-0000-7000-8000-0000000000a7");
    internal static readonly Guid MissingPunchRow = Guid.Parse("5a3f0c1e-1b2d-5c4e-8f60-718293a4b5c6");
    internal static readonly Guid Employer = Guid.Parse("0199c000-0000-7000-8000-0000000000d1");
    internal static readonly Guid Agreement = Guid.Parse("0199c000-0000-7000-8000-0000000000d2");
    internal static readonly Guid AgreementVersion = Guid.Parse("0199c000-0000-7000-8000-0000000000d3");

    /// <summary>When the outbox recorded the fact (the <c>OccurredAt</c> of its message).</summary>
    internal static readonly Instant OccurredAt = Instant.FromUtc(2026, 11, 13, 7, 0, 1) + Duration.FromMilliseconds(250);

    internal static PunchStatusChangedV1 Validated => new(Punch, Worker, PunchStatusCode.UnderReview, PunchStatusCode.Valid, PunchStatusChangeReasonCode.ReviewValidated);

    internal static PunchStatusChangedV1 InvalidatedUnderReview =>
        new(Punch, Worker, PunchStatusCode.UnderReview, PunchStatusCode.Invalidated, PunchStatusChangeReasonCode.InvalidatedByCorrection);

    internal static MissingPunchDetectedV1 MissingClockOut => new(Worker, Workday, MissingPunchRow, MissingPunchKind.ClockOut);

    internal static AgreementVersionPublishedV1 Published(int version, bool substantial) => new(AgreementVersion, Agreement, Employer, version, substantial);

    [Fact]
    public void Only_a_punch_validated_by_a_review_notifies_its_worker()
    {
        foreach (var from in Enum.GetValues<PunchStatusCode>())
        {
            foreach (var to in Enum.GetValues<PunchStatusCode>())
            {
                foreach (var reason in Enum.GetValues<PunchStatusChangeReasonCode>())
                {
                    var changed = new PunchStatusChangedV1(Punch, Worker, from, to, reason);
                    var notifies = to == PunchStatusCode.Valid && reason == PunchStatusChangeReasonCode.ReviewValidated;
                    PunchNotifications.NotifiesReview(changed).ShouldBe(notifies, $"{from} → {to} by {reason} (RN-170, RN-180)");
                    if (!notifies)
                    {
                        Should.Throw<ArgumentException>(() => PunchNotifications.Reviewed(TenantA, changed, Lupita, OccurredAt));
                    }
                }
            }
        }
    }

    [Fact]
    public void N12_a_validation_reaches_the_worker_in_app_with_the_generic_text_and_opens_their_start_page()
    {
        var draft = PunchNotifications.Reviewed(TenantA, Validated, Lupita, OccurredAt);

        draft.Definition.ShouldBeSameAs(NotificationCatalog.PunchReviewed);
        (draft.Recipient, draft.SubjectId).ShouldBe((Lupita, Punch));
        draft.PayloadJson.ShouldBe("{}", "the event carries neither the type nor the date of the punch (PA-021-5)");
        draft.DeepLink.ShouldBe("/mi", "09 §3.2, UX-010 (PA-021-16)");
        InApp(draft).ShouldBe(new RenderedMessage("Registro revisado", "Uno de tus registros fue revisado y quedó como válido."));
        draft.PlanFor(ChannelSwitches.Off).Deliveries.ShouldBe(
            [new(NotificationChannel.Push, false, SkipReason.ChannelDisabled), new(NotificationChannel.Email, true, SkipReason.ChannelDisabled)],
            "push and its fallback e-mail are off (D58, D60): it arrives in-app, and the record of deliveries says why");
        draft.PlanFor(ChannelSwitches.Off).Attempted.ShouldBe([NotificationChannel.InApp]);
    }

    [Fact]
    public void Only_a_punch_under_review_invalidated_by_a_correction_notifies_its_worker_of_the_invalidation()
    {
        foreach (var from in Enum.GetValues<PunchStatusCode>())
        {
            foreach (var to in Enum.GetValues<PunchStatusCode>())
            {
                foreach (var reason in Enum.GetValues<PunchStatusChangeReasonCode>())
                {
                    var changed = new PunchStatusChangedV1(Punch, Worker, from, to, reason);
                    var notifies = from == PunchStatusCode.UnderReview && to == PunchStatusCode.Invalidated
                        && reason == PunchStatusChangeReasonCode.InvalidatedByCorrection;
                    PunchNotifications.NotifiesInvalidation(changed).ShouldBe(notifies, $"{from} → {to} by {reason} (RF-MAR-012 CA2, RN-180, PA-027-21)");
                    if (!notifies)
                    {
                        Should.Throw<ArgumentException>(() => PunchNotifications.Invalidated(TenantA, changed, Lupita, OccurredAt));
                    }

                    (notifies && PunchNotifications.NotifiesReview(changed)).ShouldBeFalse("a change is never both a validation and an invalidation");
                }
            }
        }
    }

    [Fact]
    public void RF_MAR_012_an_invalidation_of_a_punch_under_review_reaches_the_worker_in_app_with_the_generic_text_and_opens_their_start_page()
    {
        var draft = PunchNotifications.Invalidated(TenantA, InvalidatedUnderReview, Lupita, OccurredAt);

        draft.Definition.ShouldBeSameAs(NotificationCatalog.PunchInvalidated);
        draft.Definition.CatalogId.ShouldBe("N-12", "09 §7.2: Marcaje revisado (validado o propuesta de invalidar); PA-027-20");
        (draft.Recipient, draft.SubjectId).ShouldBe((Lupita, Punch));
        draft.PayloadJson.ShouldBe("{}", "the event carries neither the type nor the date of the punch (PA-021-5)");
        draft.DeepLink.ShouldBe("/mi");
        InApp(draft).ShouldBe(new RenderedMessage(
            "Registro revisado",
            "Uno de tus registros que estaba en revisión quedó como invalidado: ya no cuenta en tu jornada y su comprobante se conserva con ese estado."));
        draft.PlanFor(ChannelSwitches.Off).Attempted.ShouldBe([NotificationChannel.InApp], "push and its fallback e-mail are off (D58, D60)");
        draft.Id.ShouldBe(NotificationIds.Of(TenantA, NotificationEventCode.PunchInvalidated, Punch, Lupita, InstantPattern.ExtendedIso.Format(OccurredAt)));
        PunchNotifications.Invalidated(TenantA, InvalidatedUnderReview, Lupita, OccurredAt).Id.ShouldBe(draft.Id, "a second delivery of the same message");
        draft.Id.ShouldNotBe(PunchNotifications.Reviewed(TenantA, Validated, Lupita, OccurredAt).Id, "the key carries the event");
    }

    [Fact]
    public void N14_a_missing_punch_reaches_the_worker_in_app_with_its_type_and_the_date_of_its_workday_with_the_weekday()
    {
        var draft = PunchNotifications.MissingPunch(TenantA, MissingClockOut, Lupita, OccurredAt);

        draft.Definition.ShouldBeSameAs(NotificationCatalog.MissingPunchDetected);
        (draft.Recipient, draft.SubjectId).ShouldBe((Lupita, MissingPunchRow), "the row of att.MissingPunch (NotificationSubjects: MissingPunch)");
        draft.PayloadJson.ShouldBe("""{"fecha_jornada":"2026-11-12","tipo_registro":"ClockOut"}""", "the raw values, in-app only (PA-021-10)");
        draft.DeepLink.ShouldBe("/mi");
        InApp(draft).Body.ShouldBe("No registraste tu salida del jue 12/11. Puedes solicitar la corrección desde el detalle.", "PA-021-6: never \"de hoy\"");
        draft.PlanFor(ChannelSwitches.Off).Attempted.ShouldBe([NotificationChannel.InApp]);
    }

    [Fact]
    public void N14_every_type_of_missing_punch_is_a_choice_of_the_template_and_a_type_it_does_not_name_writes_nothing()
    {
        foreach (var kind in Enum.GetValues<MissingPunchKind>())
        {
            var draft = PunchNotifications.MissingPunch(TenantA, MissingClockOut with { Kind = kind }, Lupita, OccurredAt);
            NotificationPayload.TryRead(draft.Definition, draft.PayloadJson, out _, out var problem).ShouldBeTrue($"{kind}: {problem}");
        }

        // A number no member has (a later version of Attendance) fails closed: the delivery is retried, never a notice with a value the catalog does not know.
        var unknown = Should.Throw<ArgumentException>(() =>
            PunchNotifications.MissingPunch(TenantA, MissingClockOut with { Kind = (MissingPunchKind)9 }, Lupita, OccurredAt));
        unknown.Message.ShouldNotContain("9");
        unknown.Message.ShouldNotContain(Worker.Value.ToString(), Case.Insensitive);
    }

    [Fact]
    public void N12_and_N14_one_notification_per_fact_the_same_fact_again_has_the_same_id_and_another_fact_another()
    {
        var reviewed = PunchNotifications.Reviewed(TenantA, Validated, Lupita, OccurredAt).Id;
        PunchNotifications.Reviewed(TenantA, Validated, Lupita, OccurredAt).Id.ShouldBe(reviewed, "a second delivery of the same message");
        reviewed.ShouldBe(NotificationIds.Of(TenantA, NotificationEventCode.PunchReviewed, Punch, Lupita, InstantPattern.ExtendedIso.Format(OccurredAt)));
        new[]
        {
            PunchNotifications.Reviewed(TenantA, Validated, Lupita, OccurredAt + Duration.FromHours(2)).Id,
            PunchNotifications.Reviewed(TenantB, Validated, Lupita, OccurredAt).Id,
            PunchNotifications.Reviewed(TenantA, Validated with { PunchId = Guid.CreateVersion7() }, Lupita, OccurredAt).Id,
        }.ShouldAllBe(other => other != reviewed, "validated again after a review reopened, another tenant, another punch");

        var missing = PunchNotifications.MissingPunch(TenantA, MissingClockOut, Lupita, OccurredAt).Id;
        PunchNotifications.MissingPunch(TenantA, MissingClockOut, Lupita, OccurredAt).Id.ShouldBe(missing);
        PunchNotifications.MissingPunch(TenantA, MissingClockOut, Lupita, OccurredAt + Duration.FromDays(1)).Id
            .ShouldNotBe(missing, "the same row opened again (its punch no longer counts) is another detection");
        PunchNotifications.MissingPunch(TenantB, MissingClockOut, Lupita, OccurredAt).Id.ShouldNotBe(missing);
    }

    [Theory]
    [InlineData(1, true, true)]
    [InlineData(1, false, true)]
    [InlineData(2, true, true)]
    [InlineData(2, false, false)]
    [InlineData(7, false, false)]
    public void N25_only_a_version_every_worker_must_accept_notifies_them(int version, bool substantial, bool notifies)
    {
        var published = Published(version, substantial);

        AgreementNotifications.NotifiesPublication(published).ShouldBe(notifies, "the first version and every substantial one (PRV-007, UX-097; PA-021-20)");
        if (!notifies)
        {
            Should.Throw<ArgumentException>(() => AgreementNotifications.Pending(TenantA, published, Lupita));
        }
    }

    [Fact]
    public void N25_a_version_to_accept_reaches_each_worker_in_app_once_and_opens_their_documents()
    {
        var draft = AgreementNotifications.Pending(TenantA, Published(2, substantial: true), Lupita);

        draft.Definition.ShouldBeSameAs(NotificationCatalog.AgreementPending);
        draft.Definition.IsMandatory.ShouldBeTrue("09 §7.2 N-25");
        (draft.Recipient, draft.SubjectId).ShouldBe((Lupita, AgreementVersion), "the version (NotificationSubjects: TimeRecordingAgreementVersion)");
        draft.PayloadJson.ShouldBe("{}");
        draft.DeepLink.ShouldBe("/mi/documentos", "09 §3.2, UX-042 (PA-021-16)");
        InApp(draft).Body.ShouldBe("Tu empresa tiene un convenio de registro de jornada pendiente de tu respuesta. Revísalo y responde.");
        draft.PlanFor(ChannelSwitches.Off).Attempted.ShouldBe([NotificationChannel.InApp]);

        var id = draft.Id;
        id.ShouldBe(NotificationIds.Of(TenantA, NotificationEventCode.AgreementPending, AgreementVersion, Lupita, string.Empty));
        AgreementNotifications.Pending(TenantA, Published(2, substantial: true), Lupita).Id.ShouldBe(id, "the same version published in another message");
        new[]
        {
            AgreementNotifications.Pending(TenantB, Published(2, substantial: true), Lupita).Id,
            AgreementNotifications.Pending(TenantA, Published(2, substantial: true), UserId.From(Guid.CreateVersion7())).Id,
            AgreementNotifications.Pending(TenantA, Published(3, substantial: true) with { AgreementVersionId = Guid.CreateVersion7() }, Lupita).Id,
        }.ShouldAllBe(other => other != id);
    }

    [Fact]
    public void The_deep_links_are_paths_of_the_application_that_the_check_of_the_table_accepts()
    {
        foreach (var link in new[] { PunchNotifications.DeepLink, AgreementNotifications.DeepLink })
        {
            link.ShouldMatch("^/[!-~]+$");
            link.ShouldNotStartWith("//");
            link.ShouldNotContain('\\');
        }
    }

    [Fact]
    [Trait("TST", "TST-075")]
    [Trait("PRV", "PRV-029")]
    public void The_push_and_the_email_of_N12_N14_and_N25_carry_no_value_of_their_payload()
    {
        var link = new Uri("https://app.example.mx/notificaciones/0199c000-0000-7000-8000-000000000001");
        foreach (var kind in Enum.GetValues<MissingPunchKind>())
        {
            foreach (var draft in new[]
            {
                PunchNotifications.Reviewed(TenantA, Validated, Lupita, OccurredAt),
                PunchNotifications.Invalidated(TenantA, InvalidatedUnderReview, Lupita, OccurredAt),
                PunchNotifications.MissingPunch(TenantA, MissingClockOut with { Kind = kind }, Lupita, OccurredAt),
                AgreementNotifications.Pending(TenantA, Published(1, substantial: true), Lupita),
            })
            {
                NotificationPayload.TryRead(draft.Definition, draft.PayloadJson, out var values, out _).ShouldBeTrue();
                values!.Url("enlace", link);
                var inApp = draft.Definition.Render(NotificationChannel.InApp, values);
                List<string> written = [.. DateWritten().Matches(inApp.Body).Select(static match => match.Value)];
                if (draft.Definition == NotificationCatalog.MissingPunchDetected)
                {
                    written.ShouldNotBeEmpty("control: the in-app text of N-14 writes the date of the workday");
                    written.Add(NotificationCatalog.MissingPunchDetected.Variables.Single(static variable => variable.Name == "tipo_registro").Choices[kind.ToString()]);
                    inApp.Body.ShouldContain(written[^1], Case.Sensitive, "control: and the type of the punch");
                }

                foreach (var channel in new[] { NotificationChannel.Push, NotificationChannel.Email }.Where(channel => draft.Definition.TemplateFor(channel) is not null))
                {
                    var message = draft.Definition.Render(channel, values);
                    foreach (var value in written.Concat(["2026-11-12", kind.ToString(), Punch.ToString("D"), MissingPunchRow.ToString("D"), AgreementVersion.ToString("D")]))
                    {
                        (message.Title + "\n" + message.Body).ShouldNotContain(value, Case.Insensitive, $"{draft.Definition.CatalogId} {channel} (D22, D26)");
                    }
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
