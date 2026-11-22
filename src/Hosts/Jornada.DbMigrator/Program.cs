using Jornada.DbMigrator;
using Microsoft.Extensions.Hosting;

// Migrator skeleton (BLK-F0-003): a generic host that runs one hosted service and exits with code 0. It has no persistence yet:
// BLK-F0-004 adds the per-module EF migrations, the security scripts and the RLS coverage check. A failure there must set
// Environment.ExitCode (non-zero) before stopping the host, so the pipeline (and whoever runs it locally) sees the deployment fail
// instead of an exit code 0 that was hard-coded here.
using var host = MigratorHost.CreateBuilder(args).Build();
await host.RunAsync();

return Environment.ExitCode;
