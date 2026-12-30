using Jornada.Modules.Requests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Jornada.DbMigrator;

/// <summary>
/// Not a schema change: the backfill of the frozen routes of the flows of the port that 19h opened or reassigned (06 ENT-ApprovalStep, «Flujos en curso al
/// desplegar 4i» and «Reasignaciones de 19h»; BLK-F2-004 part 4i-2b), tenant by tenant of <c>plat.Tenant</c>, right after the migrations of <c>req</c>.
/// Off by default: it runs only when the operator asks for it with <c>Approvals:BackfillRoutes=true</c> (for example
/// <c>--Approvals:BackfillRoutes=true</c> on the command line of the migrator), never on its own nor on every deployment.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> 202 of the note: it is a gate of <c>Approvals:FreezeRoutes</c>. While an instance of 19h runs it keeps creating steps without an instance,
/// so the operator runs it again, with the same flag, once no instance of 19h runs, until a run writes nothing (06 «Versiones mezcladas»). The logs carry no
/// parameter (D26): they only say whether it was off, wrote something or found nothing pending.
/// </remarks>
internal sealed partial class ApprovalRouteBackfillMigration(IConfiguration configuration, ILogger<ApprovalRouteBackfillMigration> logger) : ISchemaMigration
{
    /// <summary>The flag of the configuration that turns it on for one run of the migrator.</summary>
    public const string Flag = "Approvals:BackfillRoutes";

    /// <summary>Right after the schema of requests (order 80), before the schemas that follow it.</summary>
    public int Order => 81;

    /// <inheritdoc />
    public async Task ApplyAsync(string connectionString, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>(Flag))
        {
            LogOff(logger);
            return;
        }

        var tenants = await TenantIdsReader.ReadAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var (backfilled, reconstructed) = await RequestsModule.BackfillApprovalRoutesAsync(connectionString, tenants, cancellationToken).ConfigureAwait(false);
        if (backfilled + reconstructed == 0)
        {
            LogNothingPending(logger);
        }
        else
        {
            LogWritten(logger);
        }
    }

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "Relleno de rutas congeladas apagado (Approvals:BackfillRoutes): no se corrió.")]
    private static partial void LogOff(ILogger logger);

    [LoggerMessage(EventId = 5, Level = LogLevel.Information, Message = "Relleno de rutas congeladas: escribió instancias o revisiones; repetirlo cuando ya no corra ninguna instancia de 19h.")]
    private static partial void LogWritten(ILogger logger);

    [LoggerMessage(EventId = 6, Level = LogLevel.Information, Message = "Relleno de rutas congeladas: no quedaba ningún paso pendiente sin instancia.")]
    private static partial void LogNothingPending(ILogger logger);
}
