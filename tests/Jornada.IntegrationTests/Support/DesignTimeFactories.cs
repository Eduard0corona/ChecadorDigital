using Jornada.Application;
using Jornada.Infrastructure.Idempotency;
using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Jornada.SharedKernel;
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

/// <summary>
/// The context of the <c>api</c> schema for <c>dotnet ef migrations add</c>:
/// <code>dotnet ef migrations add &lt;Name&gt; --project src/BuildingBlocks/Jornada.Infrastructure --startup-project tests/Jornada.IntegrationTests --context ApiDbContext --output-dir Idempotency/Migrations</code>
/// </summary>
public sealed class ApiDesignTimeFactory : IDesignTimeDbContextFactory<ApiDbContext>
{
    /// <inheritdoc />
    public ApiDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<ApiDbContext>()
            .UseSqlServer("Server=design-time;Database=jornada", sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, ApiDbContext.Schema))
            .Options,
        new NoTenantContext());

    private sealed class NoTenantContext : ITenantContext
    {
        public TenantId? TenantId => null;
    }
}

/// <summary>
/// The context of the <c>identity</c> schema for <c>dotnet ef migrations add</c>:
/// <code>dotnet ef migrations add &lt;Name&gt; --project src/BuildingBlocks/Jornada.Infrastructure --startup-project tests/Jornada.IntegrationTests --context JornadaIdentityDbContext --output-dir Identity/Migrations</code>
/// </summary>
public sealed class IdentityDesignTimeFactory : IDesignTimeDbContextFactory<JornadaIdentityDbContext>
{
    /// <inheritdoc />
    public JornadaIdentityDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<JornadaIdentityDbContext>()
        .UseSqlServer(
            "Server=design-time;Database=jornada",
            sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, JornadaIdentityDbContext.Schema))
        .Options);
}
