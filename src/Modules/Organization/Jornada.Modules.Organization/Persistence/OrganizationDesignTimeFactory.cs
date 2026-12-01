using Microsoft.EntityFrameworkCore.Design;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// The context for <c>dotnet ef migrations add</c> (nothing connects). Here because the context is internal to the module. From the root:
/// <code>dotnet ef migrations add &lt;Name&gt; --project src/Modules/Organization/Jornada.Modules.Organization --startup-project tests/Jornada.IntegrationTests --context OrganizationDbContext --output-dir Persistence/Migrations</code>
/// EF writes the new migration as <c>public</c>: change it to <c>internal</c>, because only the class of the module is public (05 §3.3; the
/// architecture tests check it).
/// </summary>
internal sealed class OrganizationDesignTimeFactory : IDesignTimeDbContextFactory<OrganizationDbContext>
{
    public OrganizationDbContext CreateDbContext(string[] args) =>
        new(OrganizationDatabase.Options("Server=design-time;Database=jornada"), OrganizationDatabase.NoTenant.Instance);
}
