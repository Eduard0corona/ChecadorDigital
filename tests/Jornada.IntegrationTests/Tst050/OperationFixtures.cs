using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.IntegrationTests.Tst050;

/// <summary>
/// How the suites of TST-050 call one operation: its body, what its ids name (created in a tenant, wherever the operation takes them: path, query or
/// body), and whether it ends the session of the caller. Every operation of the document needs one (<see cref="OperationFixtures.All"/>): a new endpoint
/// without it breaks the coverage, so CI fails until someone says how to call it.
/// </summary>
internal sealed record OperationFixture
{
    /// <summary>The body for a caller in a tenant, with the ids that <see cref="Seed"/> created; none by default.</summary>
    public Func<Guid, IReadOnlyDictionary<string, string>, object?>? Body { get; init; }

    /// <summary>Creates, in a tenant, what the ids of the operation name, and returns their values by the name of the parameter or property.</summary>
    public Func<TestDatabase, TenantId, Task<IReadOnlyDictionary<string, string>>>? Seed { get; init; }

    /// <summary>Whether calling it ends the session of the caller (it runs after the others).</summary>
    public bool EndsSession { get; init; }

    /// <summary>
    /// Whether its ids name tenants of the person rather than data of a tenant: a person who belongs to both tenants may legitimately use the other one
    /// (switch to it), so the isolation suite calls it as a person of the tenant of the token only.
    /// </summary>
    public bool NamesTenantsOfThePerson { get; init; }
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
        ["Bff_SwitchTenant"] = new()
        {
            Seed = static (_, tenant) => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>(StringComparer.Ordinal) { ["tenantId"] = tenant.ToString() }),
            Body = static (_, ids) => new { tenantId = ids["tenantId"], returnUrl = "/" },
            NamesTenantsOfThePerson = true,
        },
        ["Me_GetSession"] = new(),
        ["Me_GetTenants"] = new(),

        // The endpoints of example (ExampleEndpoints).
        ["Examples_GetRecord"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "recordId") },
        ["Examples_GetEmployeeRecords"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "employeeId") },
        ["Examples_CompareRecords"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "recordId", "otherRecordId") },
        ["Examples_ListRoles"] = new(),
    };

    /// <summary>One record of the sample table in the tenant per parameter, through EF Core and RLS.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> RecordAsync(TestDatabase database, TenantId tenant, params string[] parameters)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
        var records = parameters.ToDictionary(static parameter => parameter, static _ => new SampleRecord { Note = "tst-050" }, StringComparer.Ordinal);
        context.Records.AddRange(records.Values);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return records.ToDictionary(static pair => pair.Key, static pair => pair.Value.Id.ToString(), StringComparer.Ordinal);
    }
}
