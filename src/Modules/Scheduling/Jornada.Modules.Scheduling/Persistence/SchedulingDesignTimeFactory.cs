using Microsoft.EntityFrameworkCore.Design;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// The context for <c>dotnet ef migrations add</c> (nothing connects). Here because the context is internal to the module. From the root:
/// <code>dotnet ef migrations add &lt;Name&gt; --project src/Modules/Scheduling/Jornada.Modules.Scheduling --startup-project tests/Jornada.IntegrationTests --context SchedulingDbContext --output-dir Persistence/Migrations</code>
/// EF writes the new migration as <c>public</c>: change it to <c>internal</c>, because only the class of the module is public (05 §3.3; the
/// architecture tests check it).
/// </summary>
internal sealed class SchedulingDesignTimeFactory : IDesignTimeDbContextFactory<SchedulingDbContext>
{
    public SchedulingDbContext CreateDbContext(string[] args) =>
        new(SchedulingDatabase.Options("Server=design-time;Database=jornada"), SchedulingDatabase.NoTenant.Instance);
}
