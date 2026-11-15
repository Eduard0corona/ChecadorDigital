using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jornada.DbMigrator;

/// <summary>
/// Composition root of the migrator (BLK-F0-003). It lives in a method, not in the top-level statements of <c>Program</c>, so a test
/// can run it and check that it logs and ends by itself.
/// SUPUESTO: Jornada.ServiceDefaults is not referenced. This is a short-lived tool run by the pipeline and by Aspire before the
/// other hosts; it handles no identifiers, and the shared defaults would require the pseudonymization key (fail closed outside
/// Development) in the pipeline for no benefit. Aspire already captures its console output in the dashboard.
/// </summary>
public static class MigratorHost
{
    /// <summary>Creates the host builder with the migration run registered.</summary>
    /// <param name="args">Command-line arguments.</param>
    public static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddHostedService<MigrationRunner>();
        return builder;
    }
}
