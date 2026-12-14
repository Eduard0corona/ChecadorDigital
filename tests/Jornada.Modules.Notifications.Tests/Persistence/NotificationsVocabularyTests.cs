using System.Text.RegularExpressions;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Notifications.Templates;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Persistence;

/// <summary>
/// The vocabulary of the schema <c>notif</c> (BLK-F1-021 part 21b; 06 §3.9) comes from the catalog and the types of part 21a: what a notification stores of
/// its event fits its columns, and a delivery takes exactly the channels, statuses and reasons the fall of channel gives it. The checks themselves run over
/// SQL Server in <c>Jornada.IntegrationTests</c> (<c>NotificationSchemaTests</c>).
/// </summary>
public sealed partial class NotificationsVocabularyTests
{
    private static readonly ChannelSwitches[] AllSwitches =
    [
        ChannelSwitches.Off,
        new(PushEnabled: true, EmailEnabled: false),
        new(PushEnabled: false, EmailEnabled: true),
        new(PushEnabled: true, EmailEnabled: true),
    ];

    [Fact]
    public void Each_event_of_the_catalog_stores_its_code_and_the_key_of_its_template_version_within_the_columns_of_06()
    {
        foreach (var definition in NotificationCatalog.All)
        {
            definition.TemplateVersion.ShouldBe(1, definition.CatalogId);
            definition.TitleKey.ShouldBe($"{definition.EventCode}.v1", definition.CatalogId);
            definition.EventCode.Length.ShouldBeLessThanOrEqualTo(NotificationsVocabulary.EventCodeLength, definition.CatalogId);
            definition.TitleKey.Length.ShouldBeLessThanOrEqualTo(NotificationsVocabulary.TitleKeyLength, definition.CatalogId);
            NotificationsVocabulary.TitleKeyCheck.ShouldContain($"([EventCode] = '{definition.EventCode}' AND [TitleKey] IN ('{definition.TitleKey}'))");
        }

        NotificationCatalog.All.Select(static definition => definition.TitleKey).ShouldBeUnique();
        NotificationsVocabulary.EventCodes.ShouldBe(Enum.GetNames<NotificationEventCode>(), ignoreOrder: true, "every event of F1 is in the catalog, once");
    }

    [Fact]
    public void Every_event_is_about_a_subject_whose_name_fits_its_column()
    {
        foreach (var code in Enum.GetValues<NotificationEventCode>())
        {
            var subject = NotificationSubjects.Of(code);
            Enum.IsDefined(subject).ShouldBeTrue(code.ToString());
            subject.ToString().Length.ShouldBeLessThanOrEqualTo(NotificationsVocabulary.SubjectTypeLength);
            NotificationsVocabulary.SubjectCheck.ShouldContain($"[SubjectType] = '{subject}' AND [EventCode] IN (");
        }

        Should.Throw<ArgumentOutOfRangeException>(() => NotificationSubjects.Of((NotificationEventCode)99));
        Enum.GetValues<NotificationSubjectType>().ShouldAllBe(subject => Enum.GetValues<NotificationEventCode>().Any(code => NotificationSubjects.Of(code) == subject));
    }

    [Fact]
    public void A_notification_lives_90_days()
    {
        NotificationsVocabulary.Lifetime.ShouldBe(Duration.FromDays(90));
        NotificationsVocabulary.ExpiresAtCheck.ShouldBe("[ExpiresAtUtc] = DATEADD(DAY, 90, [CreatedAtUtc])");
    }

    [Fact]
    public void A_delivery_takes_the_channels_and_statuses_of_21a_within_the_columns_of_06()
    {
        NotificationsVocabulary.DeliveryChannels.ShouldBe([nameof(NotificationChannel.Push), nameof(NotificationChannel.Email)], "in-app is the notification itself; no SMS");
        NotificationsVocabulary.DeliveryChannels.ShouldAllBe(channel => channel.Length <= NotificationsVocabulary.ChannelLength);
        NotificationsVocabulary.DeliveryStatuses.ShouldBe(Enum.GetNames<DeliveryStatus>());
        NotificationsVocabulary.DeliveryStatuses.ShouldAllBe(status => status.Length <= NotificationsVocabulary.StatusLength);
        foreach (var reason in Enum.GetNames<SkipReason>())
        {
            reason.Length.ShouldBeLessThanOrEqualTo(NotificationsVocabulary.LastErrorCodeLength);
            ErrorCode().IsMatch(reason).ShouldBeTrue($"{reason} fits CK_NotificationDelivery_LastErrorCode");
        }
    }

    [Fact]
    public void The_reasons_a_delivery_of_each_channel_is_skipped_for_are_exactly_those_the_fall_of_channel_gives_it()
    {
        // Every plan of every event of the catalog with every reach and every switch, and every attempt of a push without tokens: the pairs (channel,
        // reason) CK_NotificationDelivery_Skipped admits are the ones the domain reaches, no fewer (a skipped delivery it could not store) and no more.
        var reached = new HashSet<(NotificationChannel, SkipReason)>();
        foreach (var definition in NotificationCatalog.All)
        {
            foreach (var switches in AllSwitches)
            {
                foreach (var reach in new RecipientReach[] { new(0, false), new(0, true), new(1, false), new(1, true) })
                {
                    foreach (var delivery in ChannelFallback.Plan(definition.DefaultChannels, reach, switches).Deliveries.Where(static delivery => delivery.Skip is not null))
                    {
                        reached.Add((delivery.Channel, delivery.Skip!.Value));
                    }
                }
            }
        }

        foreach (var switches in AllSwitches)
        {
            foreach (var hasAddress in new[] { false, true })
            {
                var decision = ChannelFallback.AfterPush([], attempt: 1, maxAttempts: 3, existingEmail: null, hasAddress, switches);
                reached.Add((NotificationChannel.Push, decision.PushSkip!.Value));
                if (decision.EmailFallback?.Skip is { } emailSkip)
                {
                    reached.Add((NotificationChannel.Email, emailSkip));
                }
            }
        }

        var admitted = NotificationsVocabulary.SkipReasons.SelectMany(static pair => pair.Value.Select(reason => (pair.Key, reason))).ToHashSet();
        reached.ShouldBe(admitted, ignoreOrder: true);
    }

    /// <summary>The shape <c>CK_NotificationDelivery_LastErrorCode</c> admits: letters and digits.</summary>
    [GeneratedRegex("^[A-Za-z0-9]+$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ErrorCode();
}
