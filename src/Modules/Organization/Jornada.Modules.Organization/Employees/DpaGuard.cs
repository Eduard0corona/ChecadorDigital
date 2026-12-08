using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Employees;

/// <summary>
/// The guard of PRV-001 (05 §3.5, 07 §1.2): no worker's data enters a tenant that has not accepted the version in force of the data processing agreement.
/// The commands that register, rehire or invite workers ask it first, before reading anything else, so the refusal says nothing about the rest of the
/// request.
/// </summary>
internal static class DpaGuard
{
    /// <summary>409 <c>DpaNotAccepted</c> while the tenant has not accepted the agreement in force; null once it has.</summary>
    /// <param name="status">Whether the tenant accepted it (Compliance).</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    public static async ValueTask<Error?> RefusalAsync(IDpaStatus status, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(status);
        return await status.IsAcceptedAsync(cancellationToken).ConfigureAwait(false)
            ? null
            : Error.Conflict(
                IDpaStatus.DpaNotAccepted,
                "La organización todavía no acepta el contrato de encargo del tratamiento de datos: una persona administradora debe aceptarlo antes de "
                + "dar de alta o invitar a trabajadores.");
    }
}
