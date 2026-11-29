using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The context of the <c>outbox</c> schema for <c>dotnet ef migrations add</c> (this project is the startup project of the design-time tools; nothing
/// connects). Usage, from the root of the repository:
/// <code>dotnet tool restore
/// dotnet ef migrations add &lt;Name&gt; --project src/BuildingBlocks/Jornada.Infrastructure --startup-project tests/Jornada.IntegrationTests --context OutboxDbContext --output-dir Outbox/Migrations</code>
/// </summary>
public sealed class OutboxDesignTimeFactory : IDesignTimeDbContextFactory<OutboxDbContext>
{
    /// <inheritdoc />
    public OutboxDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<OutboxDbContext>()
        .UseSqlServer(
            "Server=design-time;Database=jornada",
            sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, OutboxDbContext.Schema))
        .Options);
}
