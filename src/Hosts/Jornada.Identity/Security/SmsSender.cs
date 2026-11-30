namespace Jornada.Identity.Security;

/// <summary>
/// The text messages of the identity provider (05 §10.1: in the MVP only codes and activation). A message carries the code and the name of the product,
/// nothing else (D26, D22); the number is used to deliver it, never logged.
/// </summary>
internal interface ISmsSender
{
    /// <summary>Sends a one-time sign-in code.</summary>
    Task SendSignInCodeAsync(string phoneNumber, string code, CancellationToken cancellationToken);
}

/// <summary>
/// SUPUESTO: the SMS provider is not chosen yet (05 §10.1, "por definir"; it joins the inventory of subprocessors, PRV-030). Until then the identity
/// provider sends nothing and logs nothing (the code is a credential); the pages behave the same either way: they never say whether an account exists.
/// </summary>
internal sealed class UnsentSmsSender : ISmsSender
{
    public Task SendSignInCodeAsync(string phoneNumber, string code, CancellationToken cancellationToken) => Task.CompletedTask;
}
