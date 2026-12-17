using Jornada.Modules.Notifications.Contracts.NotificationRequests;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Notifications.Tests.Email;

/// <summary>
/// The port of the other modules over the e-mail of the notifications (05 §3.4 <c>INotificationRequests</c>; D58; BLK-F1-009 part 9e): the e-mail of an
/// activation code goes through the same settings and the same sender as the notifications, once, and says whether the caller may try again.
/// </summary>
public sealed class EmailNotificationRequestsTests
{
    private static readonly Guid CodeRow = Guid.Parse("0193f3aa-0000-7000-8000-00000000c0de");

    [Fact]
    public async Task With_email_off_nothing_is_sent_and_the_answer_says_so()
    {
        var sender = new RecordingSender(EmailOutcome.Accepted);
        var requests = Requests(enabled: false, sender);

        requests.EmailEnabled.ShouldBeFalse();
        (await requests.SendActivationEmailAsync(new ActivationEmail(CodeRow, "lupita.test@example.com", "K7M2QX9P"), CancellationToken.None))
            .ShouldBe(ActivationEmailOutcome.Disabled);
        sender.Sent.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(nameof(EmailOutcome.Accepted), ActivationEmailOutcome.Sent)]
    [InlineData(nameof(EmailOutcome.Throttled), ActivationEmailOutcome.NotSentRetry)]
    [InlineData(nameof(EmailOutcome.Unavailable), ActivationEmailOutcome.NotSentRetry)]
    [InlineData(nameof(EmailOutcome.Rejected), ActivationEmailOutcome.Rejected)]
    [InlineData(nameof(EmailOutcome.Unknown), ActivationEmailOutcome.Unknown)]
    public async Task Only_an_answer_that_proves_the_provider_did_not_take_it_may_be_retried(string provider, ActivationEmailOutcome expected)
    {
        var sender = new RecordingSender(Enum.Parse<EmailOutcome>(provider));
        var requests = Requests(enabled: true, sender);

        (await requests.SendActivationEmailAsync(new ActivationEmail(CodeRow, "lupita.test@example.com", "K7M2QX9P"), CancellationToken.None)).ShouldBe(expected);
        sender.Sent.Count.ShouldBe(1, "once: the caller decides whether to try again");
    }

    [Fact]
    [Trait("PRV", "PRV-029")]
    public async Task PRV_029_the_email_goes_to_the_worker_with_the_id_of_the_code_and_printing_it_names_neither_the_address_nor_the_code()
    {
        var sender = new RecordingSender(EmailOutcome.Accepted);
        var requests = Requests(enabled: true, sender);
        var email = new ActivationEmail(CodeRow, "lupita.test@example.com", "K7M2QX9P");

        (await requests.SendActivationEmailAsync(email, CancellationToken.None)).ShouldBe(ActivationEmailOutcome.Sent);

        var sent = sender.Sent.ShouldHaveSingleItem();
        sent.OperationId.ShouldBe(CodeRow);
        sent.To.Value.ShouldBe("lupita.test@example.com");
        sent.Subject.ShouldBe("Activa tu cuenta de Jornada");
        sent.PlainText.ShouldContain("K7M2-QX9P");
        foreach (var printed in new[] { email.ToString(), sent.ToString(), sent.To.ToString() })
        {
            printed.ShouldNotContain("lupita");
            printed.ShouldNotContain("K7M2");
        }
    }

    [Fact]
    public async Task A_value_that_is_not_a_code_never_reaches_the_sender()
    {
        var sender = new RecordingSender(EmailOutcome.Accepted);
        var requests = Requests(enabled: true, sender);

        await Should.ThrowAsync<ArgumentException>(() =>
            requests.SendActivationEmailAsync(new ActivationEmail(CodeRow, "lupita.test@example.com", "Hola Lupita"), CancellationToken.None));
        sender.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_sender_that_throws_leaves_the_outcome_unknown_and_its_message_which_may_name_the_address_never_leaves_the_port()
    {
        var sender = new ThrowingSender(new InvalidOperationException("The connection to lupita.test@example.com broke."));
        var logs = new FakeLogger<EmailNotificationRequests>();
        var requests = Requests(enabled: true, sender, logs);

        (await requests.SendActivationEmailAsync(new ActivationEmail(CodeRow, "lupita.test@example.com", "K7M2QX9P"), CancellationToken.None))
            .ShouldBe(ActivationEmailOutcome.Unknown, "the provider may have taken it");
        var record = logs.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Message.ShouldBe("The sender of e-mail threw (InvalidOperationException) on an activation e-mail; its outcome is unknown.");
        record.Exception.ShouldBeNull("the exception, and its message, are not logged");

        // The cancellation of the caller is not an outcome: it goes up, and the command rolls back.
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var stopping = Requests(enabled: true, new ThrowingSender(new OperationCanceledException(cancelled.Token)));
        await Should.ThrowAsync<OperationCanceledException>(() =>
            stopping.SendActivationEmailAsync(new ActivationEmail(CodeRow, "lupita.test@example.com", "K7M2QX9P"), cancelled.Token));
    }

    [Fact]
    public void Every_host_with_the_module_gets_the_port_with_the_sender_that_refuses_and_the_worker_replaces_the_sender()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Notifications:Email:Enabled"] = "true" }).Build());
        services.AddNotificationsModule();
        using (var module = services.BuildServiceProvider())
        {
            var port = module.GetRequiredService<INotificationRequests>();
            port.ShouldBeOfType<EmailNotificationRequests>();
            port.EmailEnabled.ShouldBeTrue("the API reads the same setting to refuse while it is off");
            module.GetRequiredService<IEmailSender>().ShouldBeSameAs(DisabledEmailSender.Instance, "only the worker sends");
        }

        services.AddNotificationsWorker();
        services.Count(static descriptor => descriptor.ServiceType == typeof(IEmailSender)).ShouldBe(1, "the worker replaces the sender, it does not add a second one");
        services.Count(static descriptor => descriptor.ServiceType == typeof(INotificationRequests)).ShouldBe(1);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    [InlineData("True", true)]
    public void The_worker_reads_whether_email_is_on_as_the_module_does(string? enabled, bool expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Notifications:Email:Enabled"] = enabled }).Build();

        NotificationsModule.EmailEnabled(configuration).ShouldBe(expected);
    }

    private static EmailNotificationRequests Requests(bool enabled, IEmailSender sender, FakeLogger<EmailNotificationRequests>? logs = null) =>
        new(Options.Create(new EmailDeliveryOptions { Enabled = enabled }), sender, logs ?? new FakeLogger<EmailNotificationRequests>());

    private sealed class ThrowingSender(Exception exception) : IEmailSender
    {
        public Task<EmailReceipt> SendAsync(OutgoingEmail email, CancellationToken cancellationToken) => Task.FromException<EmailReceipt>(exception);
    }

    private sealed class RecordingSender(EmailOutcome outcome) : IEmailSender
    {
        public List<OutgoingEmail> Sent { get; } = [];

        public Task<EmailReceipt> SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
        {
            Sent.Add(email);
            return Task.FromResult(new EmailReceipt(outcome, outcome == EmailOutcome.Accepted ? "acs-operation" : null));
        }
    }
}
