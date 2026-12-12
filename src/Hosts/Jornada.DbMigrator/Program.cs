using Jornada.DbMigrator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// The migrator (BLK-F0-004): a generic host that runs one hosted service and exits. The exit code comes from how the run ended: non-zero when it failed, so
// the pipeline sees the deployment fail.
// RunAsync disposes the host when it stops: the outcome is taken before.
using var host = MigratorHost.CreateBuilder(args).Build();
var outcome = host.Services.GetRequiredService<MigrationOutcome>();
await host.RunAsync();

return outcome.ExitCode;
