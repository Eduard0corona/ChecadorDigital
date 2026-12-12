extern alias Identity;

using System.Collections.Concurrent;
using Identity::Jornada.Identity.Security;

namespace Jornada.IntegrationTests.Support;

/// <summary>The e-mails of the identity provider, kept instead of sent.</summary>
internal sealed class CapturingEmailSender : IIdentityEmailSender
{
    private readonly ConcurrentQueue<(string Email, Uri Link)> _links = new();
    private readonly ConcurrentQueue<(string Email, string Code)> _codes = new();

    /// <summary>The links to choose a new password.</summary>
    public IReadOnlyList<(string Email, Uri Link)> Sent => [.. _links];

    /// <summary>The sign-in codes.</summary>
    public IReadOnlyList<(string Email, string Code)> Codes => [.. _codes];

    /// <summary>Whether the identity host may count on it (a test turns it off to see a channel that does not deliver).</summary>
    public bool Delivers { get; init; } = true;

    public Task SendPasswordResetAsync(string email, Uri link, CancellationToken cancellationToken)
    {
        _links.Enqueue((email, link));
        return Task.CompletedTask;
    }

    public Task SendSignInCodeAsync(string email, string code, CancellationToken cancellationToken)
    {
        _codes.Enqueue((email, code));
        return Task.CompletedTask;
    }
}

/// <summary>The text messages of the identity provider, kept instead of sent.</summary>
internal sealed class CapturingSmsSender : ISmsSender
{
    private readonly ConcurrentQueue<(string PhoneNumber, string Code)> _codes = new();

    /// <summary>The sign-in codes.</summary>
    public IReadOnlyList<(string PhoneNumber, string Code)> Codes => [.. _codes];

    /// <summary>Whether the identity host may count on it (a test turns it off to see a channel that does not deliver).</summary>
    public bool Delivers { get; init; } = true;

    public Task SendSignInCodeAsync(string phoneNumber, string code, CancellationToken cancellationToken)
    {
        _codes.Enqueue((phoneNumber, code));
        return Task.CompletedTask;
    }
}
