using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.DbMigrator;

/// <summary>
/// Runs the migration once and stops the host. A failure (a gate, a migration, a script, a connection) is recorded in <see cref="MigrationOutcome"/> before the
/// host stops, and the process ends with a non-zero exit code, so the pipeline, and whoever runs it locally before the other hosts, sees the deployment fail
/// (ADR-016: the deployment does not go on with a hole in the security).
/// </summary>
internal sealed partial class MigrationRunner(
    DatabaseMigrator migrator,
    MigrationOutcome outcome,
    IConfiguration configuration,
    IHostApplicationLifetime lifetime,
    ILogger<MigrationRunner> logger) : IHostedService
{
    /// <summary>The configuration key of the connection string of the migrator (principal <c>jornada_migrator</c> in the pipeline).</summary>
    public const string ConnectionStringName = "Sql";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException($"The connection string 'ConnectionStrings:{ConnectionStringName}' is not configured.");
            }

            var report = await migrator.MigrateAsync(connectionString, cancellationToken).ConfigureAwait(false);
            LogMigrated(logger, report.ModuleMigrations, report.SecurityScripts, report.AuditApplied, report.Seeds, report.SignedProcedures, report.RetiredCertificates.Count);
            foreach (var certificate in report.Retention.Certificates)
            {
                // The deployment evidence of PA-108: public identity of the certificate and what it signed; never a key, a password or personal data.
                var procedures = string.Join(",", certificate.Procedures);
                LogCertificate(
                    logger, certificate.Name, certificate.Thumbprint, certificate.SerialNumber, procedures, report.Retention.InventorySha256, report.Retention.MigratorVersion);
            }
        }
#pragma warning disable CA1031 // Any failure must end the process with a non-zero exit code instead of crashing the host with an unhandled exception.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogFailed(logger, exception);
            outcome.Failed = true;
        }
        finally
        {
            lifetime.StopApplication();
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Migración terminada: {ModuleMigrations} migraciones de módulo, {SecurityScripts} scripts de seguridad, auditoría SQL aplicada: {AuditApplied}; cobertura RLS y clasificación completas; {Seeds} semillas; {SignedProcedures} procedimientos de retention firmados y verificados; {RetiredCertificates} certificados de retention retirados.")]
    private static partial void LogMigrated(ILogger logger, int moduleMigrations, int securityScripts, bool auditApplied, int seeds, int signedProcedures, int retiredCertificates);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Evidencia de retention: certificado {Certificate}, huella {Thumbprint}, serie {SerialNumber}, firmó {Procedures}; inventario {InventorySha256}; migrador {MigratorVersion}.")]
    private static partial void LogCertificate(
        ILogger logger, string certificate, string thumbprint, string serialNumber, string procedures, string inventorySha256, string migratorVersion);

    [LoggerMessage(EventId = 2, Level = LogLevel.Critical, Message = "La migración falló; el despliegue no debe continuar.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
