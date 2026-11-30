namespace Jornada.Identity.Security;

/// <summary>
/// The e-mails of the identity provider. Their content is generic (D26, D22): no name of a person, only what the message is for and its link; the e-mail
/// address is used to deliver it, never logged.
/// </summary>
internal interface IIdentityEmailSender
{
    /// <summary>Sends the link to choose a new password.</summary>
    Task SendPasswordResetAsync(string email, Uri link, CancellationToken cancellationToken);

    /// <summary>Sends a one-time sign-in code.</summary>
    Task SendSignInCodeAsync(string email, string code, CancellationToken cancellationToken);
}

/// <summary>
/// SUPUESTO: the e-mail provider (Azure Communication Services, D42) arrives with the notifications module; until then the identity provider sends nothing
/// (and logs nothing: the links and codes are credentials). The pages behave the same either way: they never say whether an account exists.
/// </summary>
internal sealed class UnsentIdentityEmailSender : IIdentityEmailSender
{
    public Task SendPasswordResetAsync(string email, Uri link, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SendSignInCodeAsync(string email, string code, CancellationToken cancellationToken) => Task.CompletedTask;
}
