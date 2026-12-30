using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jornada.DbMigrator;

/// <summary>
/// Composition root of the migrator. It lives in a method, not in the top-level statements of <c>Program</c>, so a test can run it.
/// SUPUESTO: Jornada.ServiceDefaults is not referenced. This is a short-lived tool run by the pipeline, and locally by hand before the other hosts; it handles
/// no identifiers of people (only names of schemas and tables), and the shared defaults would require the pseudonymization key (fail closed outside
/// Development) in the pipeline for no benefit. Its console output is enough to follow it.
/// </summary>
public static class MigratorHost
{
    /// <summary>Creates the host builder with the migration run registered. Module blocks register their <see cref="ISchemaMigration"/> here.</summary>
    /// <param name="args">Command-line arguments (<c>--ConnectionStrings:Sql=...</c> works too).</param>
    public static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddSingleton<ISchemaMigration, PlatformSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, IdentitySchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, OidcClientsMigration>();
        builder.Services.AddSingleton<ISchemaMigration, OrganizationSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, ComplianceSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, SchedulingSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, TimeTrackingSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, AttendanceSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, MissingPunchOccurrencesMigration>();
        builder.Services.AddSingleton<ISchemaMigration, RequestsSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, ApprovalRouteBackfillMigration>();
        builder.Services.AddSingleton<ISchemaMigration, NotificationsSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, IntegritySchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, ReportingSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, ApiSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, OutboxSchemaMigration>();
        builder.Services.AddSingleton<ISchemaMigration, HangfireSchemaMigration>();
        builder.Services.AddSingleton<DatabaseMigrator>();
        builder.Services.AddSingleton<MigrationOutcome>();
        builder.Services.AddHostedService<MigrationRunner>();
        return builder;
    }
}
