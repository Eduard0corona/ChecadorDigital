using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Identity.Activation;

namespace Jornada.Modules.Organization.Invitations;

/// <summary>
/// <see cref="IActivationCodeIssuer"/> of a host without the pepper of the activation codes (the worker with e-mail off): it never issues one. The API
/// registers the real one (<c>AddActivationCodeIssuing</c>), and the worker too with e-mail on, to send the invitations by e-mail (BLK-F1-009 part 9e).
/// </summary>
internal sealed class NoActivationCodeIssuer : IActivationCodeIssuer
{
    public Task<IssuedActivationCode> IssueAsync(
        Guid employeeId, string employeeNumber, ActivationChannel channel, DateTime issuedAtUtc, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("This host does not issue activation codes: it has no pepper (Activation:CodePepper).");
}
