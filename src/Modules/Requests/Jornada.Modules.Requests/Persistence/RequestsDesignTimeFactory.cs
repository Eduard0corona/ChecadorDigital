using Microsoft.EntityFrameworkCore.Design;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// The context for <c>dotnet ef migrations add</c> (nothing connects). Here because the context is internal to the module. From the root:
/// <code>dotnet ef migrations add &lt;Name&gt; --project src/Modules/Requests/Jornada.Modules.Requests --startup-project tests/Jornada.IntegrationTests --context RequestsDbContext --output-dir Persistence/Migrations</code>
/// EF writes the new migration as <c>public</c>: change it to <c>internal</c>, because only the class of the module is public (05 §3.3; the
/// architecture tests check it).
/// </summary>
internal sealed class RequestsDesignTimeFactory : IDesignTimeDbContextFactory<RequestsDbContext>
{
    public RequestsDbContext CreateDbContext(string[] args) =>
        new(RequestsDatabase.Options("Server=design-time;Database=jornada"), RequestsDatabase.NoTenant.Instance);
}
