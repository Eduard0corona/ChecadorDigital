using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Identity.Activation;

namespace Jornada.Modules.Organization.Invitations;

/// <summary>
/// <see cref="IActivationCodeIssuer"/> of a host without the pepper of the activation codes (the worker): it never issues one. Only the API registers the
/// real one (<c>AddActivationCodeIssuing</c>).
/// </summary>
internal sealed class NoActivationCodeIssuer : IActivationCodeIssuer
{
    public Task<IssuedActivationCode> IssueAsync(
        Guid employeeId, string employeeNumber, ActivationChannel channel, DateTime issuedAtUtc, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("This host does not issue activation codes: only Jornada.Api has the pepper (Activation:CodePepper).");
}
