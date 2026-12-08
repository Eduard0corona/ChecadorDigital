using Jornada.Modules.Organization.Contracts.Dpa;

namespace Jornada.Modules.Organization.Employees;

/// <summary>
/// The answer of <see cref="IDpaStatus"/> in a host without the Compliance module, which owns the agreement: never accepted, so nobody registers, rehires or
/// invites workers there (it fails closed), and the container still resolves the handlers of the module.
/// </summary>
internal sealed class NoDpaStatus : IDpaStatus
{
    public ValueTask<bool> IsAcceptedAsync(CancellationToken cancellationToken) => ValueTask.FromResult(false);
}
