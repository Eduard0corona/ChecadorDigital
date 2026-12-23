using Jornada.Modules.Attendance;
using Microsoft.Extensions.Logging;

namespace Jornada.DbMigrator;

/// <summary>
/// Not a schema change: the backfill of the occurrence of the missing punches (06 ENT-MissingPunch: <c>OccurrenceId = Id</c> on the rows with <c>NULL</c>,
/// deterministic and idempotent; RN-025, D59; BLK-F1-017 part 17d-3a), right after the migrations of <c>att</c> that add the column, tenant by tenant of
/// <c>plat.Tenant</c>. It runs on every run of the migrator, like the registration of the OpenID Connect clients: a run with nothing left to fill changes
/// nothing. The code of the previous version leaves <c>NULL</c> on the rows it writes while both versions run, so the operator repeats it, once that code
/// is gone and before switching the escalation on, by running the migrator again (06 ENT-MissingPunch, "despliegue con versiones mezcladas").
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> every tenant whose rows live in <c>att</c> has its row in <c>plat.Tenant</c> (06 ENT-Tenant: the tenant is provisioned there first and
/// its row stays after the purge), so going through those tenants reaches every row; it reads them all, whatever their state, because a suspended or
/// closing tenant still keeps its rows.
/// </remarks>
internal sealed partial class MissingPunchOccurrencesMigration(ILogger<MissingPunchOccurrencesMigration> logger) : ISchemaMigration
{
    /// <summary>Right after the attendance schema (order 70), before the schemas that follow it.</summary>
    public int Order => 71;

    /// <inheritdoc />
    public async Task ApplyAsync(string connectionString, CancellationToken cancellationToken)
    {
        var tenants = await TenantIdsReader.ReadAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var rows = await AttendanceModule.BackfillMissingPunchOccurrencesAsync(connectionString, tenants, cancellationToken).ConfigureAwait(false);
        LogBackfilled(logger, rows, tenants.Count);
    }

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Ocurrencias de faltantes: {Rows} filas sin OccurrenceId lo recibieron en {Tenants} tenants (0 cuando no quedaba ninguna).")]
    private static partial void LogBackfilled(ILogger logger, int rows, int tenants);
}
