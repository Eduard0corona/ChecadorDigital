using Microsoft.EntityFrameworkCore.Design;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// The context for <c>dotnet ef migrations add</c> (nothing connects). Here because the context is internal to the module. From the root:
/// <code>dotnet ef migrations add &lt;Name&gt; --project src/Modules/Attendance/Jornada.Modules.Attendance --startup-project tests/Jornada.IntegrationTests --context AttendanceDbContext --output-dir Persistence/Migrations</code>
/// EF writes the new migration as <c>public</c>: change it to <c>internal</c>, because only the class of the module is public (05 §3.3; the
/// architecture tests check it).
/// </summary>
internal sealed class AttendanceDesignTimeFactory : IDesignTimeDbContextFactory<AttendanceDbContext>
{
    public AttendanceDbContext CreateDbContext(string[] args) =>
        new(AttendanceDatabase.Options("Server=design-time;Database=jornada"), AttendanceDatabase.NoTenant.Instance);
}
