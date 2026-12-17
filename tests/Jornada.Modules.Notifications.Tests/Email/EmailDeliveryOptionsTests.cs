using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Email;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Templates;
using Jornada.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Notifications.Tests.Email;

/// <summary>The flag and the settings of e-mail (D58; BLK-F1-021 part 21f): off in every environment unless the owner turns it on, with all it needs.</summary>
public sealed class EmailDeliveryOptionsTests
{
    private static readonly Dictionary<string, string?> On = new()
    {
        ["Notifications:Email:Enabled"] = "true",
        ["Notifications:Email:Endpoint"] = "https://acs.example.com",
        ["Notifications:Email:SenderAddress"] = "no-responder@example.com",
        ["Notifications:Email:WebOrigin"] = "https://app.example.mx",
    };

    [Fact]
    public void E_mail_is_off_without_configuration_and_with_an_empty_one_and_then_skips_every_email_for_a_disabled_channel()
    {
        Options(configuration: null).Enabled.ShouldBeFalse("a container without configuration (the tests)");
        Options(new Dictionary<string, string?>()).Enabled.ShouldBeFalse("D58: off in every environment until the owner turns it on");

        var draft = NotificationDraft.Of(
            TenantId.From(Guid.Parse("0199c000-0000-7000-8000-000000000001")),
            NotificationCatalog.CorrectionProposed,
            UserId.From(Guid.Parse("0199c000-0000-7000-8000-000000000002")),
            Guid.Parse("0199c000-0000-7000-8000-000000000003"),
            string.Empty,
            """{"fecha_jornada":"2026-11-12"}""",
            "/mi/correcciones/0199c000-0000-7000-8000-000000000003");
        draft.PlanFor(Options(configuration: null).Switches).Deliveries.ShouldBe(
            [new(NotificationChannel.Push, false, SkipReason.ChannelDisabled), new(NotificationChannel.Email, false, SkipReason.ChannelDisabled)],
            "with e-mail off nothing changes: the e-mail is skipped with the reason of today");
    }

    [Fact]
    public void With_email_on_the_email_of_an_event_is_pending_as_its_default_channel_or_as_the_fallback_of_a_push_that_stays_off()
    {
        var switches = Options(On).Switches;
        switches.ShouldBe(new ChannelSwitches(PushEnabled: false, EmailEnabled: true), "push stays off until part 21h (D60)");

        ChannelFallback.Plan(NotificationCatalog.CorrectionProposed.DefaultChannels, NotificationDraft.ReachAtCreation, switches).Deliveries.ShouldBe(
            [new(NotificationChannel.Push, false, SkipReason.ChannelDisabled), new(NotificationChannel.Email, false, null)], "N-07: e-mail is a default channel");
        var punch = ChannelFallback.Plan(NotificationCatalog.PunchReviewed.DefaultChannels, NotificationDraft.ReachAtCreation, switches);
        punch.Deliveries.ShouldBe([new(NotificationChannel.Push, false, SkipReason.ChannelDisabled), new(NotificationChannel.Email, true, null)], "N-12: the fallback of the push");
        punch.Attempted.ShouldBe([NotificationChannel.InApp, NotificationChannel.Email]);
    }

    [Fact]
    public void With_email_on_the_settings_bind_and_pass()
    {
        var options = Options(On);

        (options.Endpoint, options.SenderAddress, options.WebOrigin, options.BatchSize, options.MaxBatchesPerRun)
            .ShouldBe((new Uri("https://acs.example.com"), "no-responder@example.com", new Uri("https://app.example.mx"), 50, 4));
        new EmailDeliveryOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Endpoint", "http://acs.example.com")]
    [InlineData("Endpoint", "https://user@acs.example.com")]
    [InlineData("Endpoint", "https://acs.example.com/?x=1")]
    [InlineData("SenderAddress", "no responder@example.com")]
    [InlineData("SenderAddress", "no-responder")]
    [InlineData("SenderAddress", "@example.com")]
    [InlineData("WebOrigin", "https://app.example.mx/mi")]
    [InlineData("WebOrigin", "http://app.example.mx")]
    [InlineData("BatchSize", "-1")]
    [InlineData("BatchSize", "201")]
    [InlineData("MaxBatchesPerRun", "21")]
    public void With_email_on_a_wrong_setting_stops_the_worker_and_its_message_names_the_setting_and_never_its_value(string key, string value)
    {
        var settings = new Dictionary<string, string?>(On) { [$"Notifications:Email:{key}"] = value };

        var refused = Should.Throw<OptionsValidationException>(() => Options(settings), "ValidateOnStart: the worker does not start");

        refused.Message.ShouldContain($"Notifications:Email:{key}");
        refused.Message.ShouldNotContain(value);
    }

    [Fact]
    public void With_email_on_a_missing_setting_stops_the_worker()
    {
        var result = new EmailDeliveryOptionsValidator().Validate(null, new EmailDeliveryOptions { Enabled = true });

        result.Failures!.Count().ShouldBe(3, "the endpoint, the sender and the origin of the web");
    }

    [Fact]
    public void With_email_off_nothing_else_is_checked_and_the_sender_refuses_to_send()
    {
        new EmailDeliveryOptionsValidator().Validate(null, new EmailDeliveryOptions { BatchSize = 0 }).Succeeded.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => DisabledEmailSender.Instance.SendAsync(null!, CancellationToken.None));
    }

    private static EmailDeliveryOptions Options(Dictionary<string, string?>? configuration)
    {
        var services = new ServiceCollection();
        if (configuration is not null)
        {
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
        }

        services.AddNotificationsWorker();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<EmailDeliveryOptions>>().Value;
    }
}
