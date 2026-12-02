using Microsoft.EntityFrameworkCore.Design;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// The context for <c>dotnet ef migrations add</c> (nothing connects). Here because the context is internal to the module. From the root:
/// <code>dotnet ef migrations add &lt;Name&gt; --project src/Modules/TimeTracking/Jornada.Modules.TimeTracking --startup-project tests/Jornada.IntegrationTests --context TimeTrackingDbContext --output-dir Persistence/Migrations</code>
/// EF writes the new migration as <c>public</c>: change it to <c>internal</c>, because only the class of the module is public (05 §3.3; the
/// architecture tests check it).
/// </summary>
internal sealed class TimeTrackingDesignTimeFactory : IDesignTimeDbContextFactory<TimeTrackingDbContext>
{
    public TimeTrackingDbContext CreateDbContext(string[] args) =>
        new(TimeTrackingDatabase.Options("Server=design-time;Database=jornada"), TimeTrackingDatabase.NoTenant.Instance);
}
