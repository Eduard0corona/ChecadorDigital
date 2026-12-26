using Jornada.Modules.Compliance;
using Jornada.Modules.Integrity;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Worker;

/// <summary>
/// The composition of the retention host (05 §4.4: <c>jornada_retention</c>, in the Worker, on a connection of its own; 06 §8; ADR-IMP-015; BLK-F1-033
/// parts 33g-1b to 33g-1d): over the modules of the Worker, the reads of the pipeline of personal data and of <c>IsHeld()</c> (the account of the
/// worker, the run, the ARCO request with its resolution, what a measure already executed, the legal holds and the placements), the writes of the
/// pipeline (its purge log, the summary of the run and the execution of an ARCO measure) and its audit log (the head of the tenant, the entry and its
/// network) go through the signed procedures of <c>retention</c>, the only access its role has to those tables. They are registered here and nowhere else.
/// </summary>
/// <remarks>
/// Disabled (ADR-IMP-015, point 3; resolution of the owner of 22-dic-2026): <see cref="WorkerHost"/> does not call it, and no job runs with it. The handlers that suppress through signed procedures (33g-1e and 33g-1f), its connection and the removal of the
/// direct grant come first; until then no real purge runs with the role.
/// </remarks>
internal static class RetentionHost
{
    /// <summary>Registers the signed reads and writes of the pipeline and of its audit log over the services of the Worker (after its modules).</summary>
    /// <param name="services">The services of the Worker, with its modules.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddRetentionReads(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddSignedEmployeeAccounts().AddComplianceRetentionHost().AddIntegrityRetentionHost();
    }
}
