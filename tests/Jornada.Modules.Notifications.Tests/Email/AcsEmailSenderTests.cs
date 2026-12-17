using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Core.Pipeline;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Email;
using Jornada.Modules.Notifications.Templates;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Jornada.Modules.Notifications.Tests.Email;

/// <summary>
/// The adapter of ACS (BLK-F1-021 part 21f; D42; ADR-013 decision 3) over a transport that never leaves the process: what it asks ACS, and what each answer
/// means for the e-mail. ACS is never called.
/// </summary>
public sealed class AcsEmailSenderTests
{
    private const string Address = "lupita.test@example.com";

    private static readonly EmailDeliveryOptions On = new()
    {
        Enabled = true,
        Endpoint = new Uri("https://acs.example.com"),
        SenderAddress = "no-responder@example.com",
        WebOrigin = new Uri("https://app.example.mx"),
    };

    private static readonly OutgoingEmail Email = EmailComposer.Compose(
        NotificationCatalog.CorrectionProposed.TitleKey, Guid.Parse("8c1d2f3a-4b5c-5d6e-8f70-0a1b2c3d4e5f"), On.WebOrigin!, new EmailRecipientAddress(Address));

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_accepted_email_asks_acs_once_in_plain_text_to_one_recipient_without_tracking_with_the_id_of_its_operation_and_the_identity_of_the_worker()
    {
        var acs = new FakeAcs(_ => Accepted(Email.OperationId));
        var (sender, _) = Sender(acs);

        var receipt = await sender.SendAsync(Email, Cancellation);

        receipt.ShouldBe(new EmailReceipt(EmailOutcome.Accepted, Email.OperationId.ToString("D")));
        var request = acs.Requests.ShouldHaveSingleItem("no retry in the SDK: EmailRetryPolicy decides");
        request.Method.ShouldBe(HttpMethod.Post);
        request.Uri.GetLeftPart(UriPartial.Path).ShouldBe("https://acs.example.com/emails:send");
        request.Headers["Operation-Id"].ShouldBe(Email.OperationId.ToString("D"));
        request.Headers["Authorization"].ShouldBe("Bearer token-of-the-managed-identity", "the managed identity of the worker, never a key (invariant 11)");
        request.Headers.ShouldNotContainKey("x-ms-content-sha256", "no HMAC of an access key");

        using var body = JsonDocument.Parse(request.Body);
        var root = body.RootElement;
        root.GetProperty("senderAddress").GetString().ShouldBe("no-responder@example.com");
        root.GetProperty("recipients").GetProperty("to").EnumerateArray().Select(static to => to.GetProperty("address").GetString()).ShouldBe([Address]);
        root.GetProperty("recipients").TryGetProperty("cc", out _).ShouldBeFalse();
        root.GetProperty("recipients").TryGetProperty("bcc", out _).ShouldBeFalse();
        root.GetProperty("content").GetProperty("subject").GetString().ShouldBe(Email.Subject);
        root.GetProperty("content").GetProperty("plainText").GetString().ShouldBe(Email.PlainText);
        root.GetProperty("content").TryGetProperty("html", out _).ShouldBeFalse("plain text only");
        root.GetProperty("userEngagementTrackingDisabled").GetBoolean().ShouldBeTrue("no tracking of opens or clicks (D42)");
        root.TryGetProperty("attachments", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, nameof(EmailOutcome.Throttled))]
    [InlineData(HttpStatusCode.ServiceUnavailable, nameof(EmailOutcome.Unavailable))]
    [InlineData(HttpStatusCode.BadRequest, nameof(EmailOutcome.Rejected))]
    [InlineData(HttpStatusCode.Unauthorized, nameof(EmailOutcome.Unavailable))]
    [InlineData(HttpStatusCode.Forbidden, nameof(EmailOutcome.Unavailable))]
    [InlineData(HttpStatusCode.NotFound, nameof(EmailOutcome.Rejected))]
    [InlineData(HttpStatusCode.RequestTimeout, nameof(EmailOutcome.Unknown))]
    [InlineData(HttpStatusCode.InternalServerError, nameof(EmailOutcome.Unknown))]
    [InlineData(HttpStatusCode.BadGateway, nameof(EmailOutcome.Unknown))]
    [InlineData(HttpStatusCode.GatewayTimeout, nameof(EmailOutcome.Unknown))]
    [Trait("SEC", "SEC-047")]
    public async Task A_refusal_of_acs_is_its_outcome_asked_once_and_logged_with_its_status_and_never_with_the_address_or_the_message_of_acs(
        HttpStatusCode status, string expected)
    {
        var outcome = Enum.Parse<EmailOutcome>(expected);
        var acs = new FakeAcs(_ => Refusal(status));
        var (sender, logs) = Sender(acs);

        var receipt = await sender.SendAsync(Email, Cancellation);

        receipt.ShouldBe(new EmailReceipt(outcome, ProviderMessageId: null));
        acs.Requests.Count.ShouldBe(1, "no retry in the SDK, not even of a 429 or a 503");
        var record = logs.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldBe($"ACS answered {(int)status} to an e-mail of a notification ({outcome}).");
        AllText(logs).ShouldNotContain("lupita", Case.Insensitive);
        AllText(logs).ShouldNotContain("InvalidRecipient", Case.Insensitive, "the message of ACS, which may repeat the address, is not logged");
    }

    [Fact]
    public async Task A_broken_connection_and_a_timeout_leave_an_unknown_outcome()
    {
        var broken = new FakeAcs(_ => throw new HttpRequestException("Connection reset by the network of " + Address));
        var (brokenSender, brokenLogs) = Sender(broken);
        (await brokenSender.SendAsync(Email, Cancellation)).ShouldBe(EmailReceipt.Unknown);
        AllText(brokenLogs).ShouldNotContain("lupita", Case.Insensitive);

        var slow = new FakeAcs(_ => throw new TaskCanceledException("The request timed out."));
        var (slowSender, slowLogs) = Sender(slow);
        (await slowSender.SendAsync(Email, Cancellation)).ShouldBe(EmailReceipt.Unknown);
        slowLogs.Collector.GetSnapshot().ShouldHaveSingleItem().Message.ShouldBe(
            "An e-mail of a notification timed out (TaskCanceledException); its outcome is unknown and it is not retried.");
    }

    [Fact]
    public async Task Without_a_token_of_the_managed_identity_nothing_leaves_and_the_email_is_retried()
    {
        var acs = new FakeAcs(_ => Accepted(Email.OperationId));
        var logs = new FakeLogger<AcsEmailSender>();
        var sender = AcsEmailSender.Create(On, new NoToken(), logs, new HttpClientTransport(new HttpClient(acs)));

        (await sender.SendAsync(Email, Cancellation)).ShouldBe(new EmailReceipt(EmailOutcome.Unavailable, ProviderMessageId: null));
        acs.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_cancellation_of_the_caller_is_not_an_answer_of_acs()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var (sender, _) = Sender(new FakeAcs(_ => Accepted(Email.OperationId)));

        await Should.ThrowAsync<OperationCanceledException>(() => sender.SendAsync(Email, cancelled.Token));
    }

    [Fact]
    public void It_needs_email_on_with_its_endpoint_and_its_sender()
    {
        Should.Throw<InvalidOperationException>(() => AcsEmailSender.Create(new EmailDeliveryOptions(), new Token(), new FakeLogger<AcsEmailSender>()));
        Should.Throw<InvalidOperationException>(() =>
            AcsEmailSender.Create(new EmailDeliveryOptions { Enabled = true, SenderAddress = "no-responder@example.com" }, new Token(), new FakeLogger<AcsEmailSender>()));
    }

    private static (AcsEmailSender Sender, FakeLogger<AcsEmailSender> Logs) Sender(FakeAcs acs)
    {
        var logs = new FakeLogger<AcsEmailSender>();
        return (AcsEmailSender.Create(On, new Token(), logs, new HttpClientTransport(new HttpClient(acs))), logs);
    }

    private static string AllText(FakeLogger<AcsEmailSender> logs) =>
        string.Join("\n", logs.Collector.GetSnapshot().Select(static record => record.Message + " " + string.Join(" ", record.StructuredState?.Select(static pair => pair.Value) ?? [])));

    private static HttpResponseMessage Accepted(Guid operationId)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Accepted)
        {
            Content = new StringContent($$"""{"id":"{{operationId:D}}","status":"Running"}""", Encoding.UTF8, "application/json"),
        };
        response.Headers.Add("Operation-Location", $"https://acs.example.com/emails/operations/{operationId:D}?api-version=2023-03-31");
        response.Headers.Add("Retry-After", "30");
        return response;
    }

    private static HttpResponseMessage Refusal(HttpStatusCode status) =>
        new(status)
        {
            Content = new StringContent(
                $$$"""{"error":{"code":"InvalidRecipient","message":"The recipient {{{Address}}} is not valid."}}""", Encoding.UTF8, "application/json"),
        };

    /// <summary>ACS as a handler of the process: it records each request and answers what the test says.</summary>
    private sealed class FakeAcs(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri Uri, Dictionary<string, string> Headers, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var headers = request.Headers.ToDictionary(static header => header.Key, static header => string.Join(",", header.Value), StringComparer.OrdinalIgnoreCase);
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!, headers, body));
            return answer(request);
        }
    }

    /// <summary>The managed identity of the worker, as a test sees it: a token of no use outside this process.</summary>
    private sealed class Token : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("token-of-the-managed-identity", DateTimeOffset.MaxValue);

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    /// <summary>A managed identity that gives no token.</summary>
    private sealed class NoToken : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new Azure.Identity.CredentialUnavailableException("No managed identity in this test.");

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new Azure.Identity.CredentialUnavailableException("No managed identity in this test.");
    }
}
