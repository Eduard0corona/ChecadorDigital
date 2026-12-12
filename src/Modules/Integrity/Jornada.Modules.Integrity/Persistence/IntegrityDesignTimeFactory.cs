using Microsoft.EntityFrameworkCore.Design;

namespace Jornada.Modules.Integrity.Persistence;

/// <summary>
/// The context for <c>dotnet ef migrations add</c> (nothing connects). Here because the context is internal to the module. From the root:
/// <code>dotnet ef migrations add &lt;Name&gt; --project src/Modules/Integrity/Jornada.Modules.Integrity --startup-project tests/Jornada.IntegrationTests --context IntegrityDbContext --output-dir Persistence/Migrations</code>
/// EF writes the new migration as <c>public</c>: change it to <c>internal</c>, because only the class of the module is public (05 §3.3; the
/// architecture tests check it).
/// </summary>
internal sealed class IntegrityDesignTimeFactory : IDesignTimeDbContextFactory<IntegrityDbContext>
{
    public IntegrityDbContext CreateDbContext(string[] args) =>
        new(IntegrityDatabase.Options("Server=design-time;Database=jornada"), IntegrityDatabase.NoTenant.Instance);
}
