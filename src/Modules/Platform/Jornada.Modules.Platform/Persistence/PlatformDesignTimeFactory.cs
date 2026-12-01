using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// The context for <c>dotnet ef migrations add</c> (nothing connects). Here because the context is internal to the module. From the root:
/// <code>dotnet ef migrations add &lt;Name&gt; --project src/Modules/Platform/Jornada.Modules.Platform --startup-project tests/Jornada.IntegrationTests --context PlatformDbContext --output-dir Persistence/Migrations</code>
/// </summary>
internal sealed class PlatformDesignTimeFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args) => new(PlatformDatabase.Options("Server=design-time;Database=jornada"));
}
