using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.IntegrationTests.Tst050;

/// <summary>
/// How the suites of TST-050 call one operation: its body, what the ids of its path name (created in a tenant), and whether it ends the session of the
/// caller. Every operation of the document needs one (<see cref="OperationFixtures.All"/>): a new endpoint without it breaks the coverage, so CI fails
/// until someone says how to call it.
/// </summary>
internal sealed record OperationFixture
{
    /// <summary>The body for a caller in a tenant; none by default.</summary>
    public Func<Guid, object?>? Body { get; init; }

    /// <summary>Creates, in a tenant, what the ids of the path name, and returns their values by the name of the parameter.</summary>
    public Func<TestDatabase, TenantId, Task<IReadOnlyDictionary<string, string>>>? Seed { get; init; }

    /// <summary>Whether calling it ends the session of the caller (it runs after the others).</summary>
    public bool EndsSession { get; init; }
}

/// <summary>The fixtures of every operation of the document of the host of TST-050: the real ones (openapi/v1.json) and those of example.</summary>
internal static class OperationFixtures
{
    public static IReadOnlyDictionary<string, OperationFixture> All { get; } = new Dictionary<string, OperationFixture>(StringComparer.Ordinal)
    {
        // API-BFF and API-Session (BLK-F0-006).
        ["Bff_Login"] = new(),
        ["Bff_Logout"] = new() { EndsSession = true },
        ["Bff_GetSession"] = new(),
        ["Bff_SwitchTenant"] = new() { Body = static tenant => new { tenantId = tenant } },
        ["Me_GetSession"] = new(),
        ["Me_GetTenants"] = new(),

        // The endpoints of example (ExampleEndpoints).
        ["Examples_GetRecord"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "recordId") },
        ["Examples_GetEmployeeRecords"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "employeeId") },
        ["Examples_ListRoles"] = new(),
    };

    /// <summary>A record of the sample table in the tenant, through EF Core and RLS.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> RecordAsync(TestDatabase database, TenantId tenant, string parameter)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
        var record = new SampleRecord { Note = "tst-050" };
        context.Records.Add(record);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new Dictionary<string, string>(StringComparer.Ordinal) { [parameter] = record.Id.ToString() };
    }
}
