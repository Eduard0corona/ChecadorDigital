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

    /// <summary>
    /// For an operation whose ids are keys the client mints rather than references to something that exists (the <c>clientPunchId</c> of a punch,
    /// RN-023): records, in a tenant, a resource under the keys it is given. <see cref="Seed"/> then returns fresh keys, and the isolation suite checks
    /// that a key another tenant already used is free in the tenant of the token: neither the resource of the other tenant (200 with its data) nor a
    /// conflict that would reveal it exists (409), but a new resource.
    /// </summary>
    public Func<TestDatabase, TenantId, IReadOnlyDictionary<string, string>, Task>? MintedIn { get; init; }

    /// <summary>
    /// Whether its ids name data of the platform, without a tenant (the regulatory catalogue of <c>plat</c>, 06 §4.2): the isolation between tenants of
    /// SEC-003 does not apply (the same row is everybody's), and only the platform may call it (SEC-028), which the suite checks instead.
    /// </summary>
    public bool PlatformData { get; init; }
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

        // API-Punches, the provisional punch of the walking skeleton (BLK-F0-012): the key of idempotency is minted by the client, unique per tenant.
        ["Punches_Create"] = new()
        {
            Seed = static (_, _) => Task.FromResult<IReadOnlyDictionary<string, string>>(
                new Dictionary<string, string>(StringComparer.Ordinal) { [ClientPunchId] = Guid.CreateVersion7().ToString() }),
            Body = static (_, ids) => WebPunch(ids.TryGetValue(ClientPunchId, out var key) ? key : Guid.CreateVersion7().ToString()),
            MintedIn = static async (database, tenant, ids) =>
                await TestDatabase.AddPunchAsync(database.ConnectionString, tenant, Guid.CreateVersion7(), Guid.Parse(ids[ClientPunchId])),
        },
        ["Punches_ListMine"] = new(),

        // API-Platform, the regulatory catalogue (BLK-F1-001): global data of the platform, no tenant (PlatformData). No tenant role reaches them.
        ["RegulatoryParameterSets_List"] = new(),
        ["RegulatoryParameterSets_Get"] = new() { Seed = static (database, _) => DraftSetAsync(database), PlatformData = true },
        ["RegulatoryParameterSets_Create"] = new() { Body = static (_, _) => CatalogDraft() },
        ["RegulatoryParameterSets_Approve"] = new() { Seed = static (database, _) => DraftSetAsync(database), PlatformData = true },
        ["RegulatoryParameterSets_Publish"] = new() { Seed = static (database, _) => DraftSetAsync(database), PlatformData = true },
        ["StatutoryHolidays_List"] = new(),
        ["StatutoryHolidays_Create"] = new() { Body = static (_, _) => CatalogDraft() },

        // API-Admin-Policies: the legal parameters in force, read only for the tenant (BLK-F1-001).
        ["LegalParameters_List"] = new(),

        // The endpoints of example (ExampleEndpoints).
        ["Examples_GetRecord"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "recordId") },
        ["Examples_GetEmployeeRecords"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "employeeId") },
        ["Examples_CompareRecords"] = new() { Seed = static (database, tenant) => RecordAsync(database, tenant, "recordId", "otherRecordId") },
        ["Examples_ListRoles"] = new(),
    };

    /// <summary>The id of the body of <c>POST /punches</c>, by its path in the body.</summary>
    private const string ClientPunchId = "envelope.clientPunchId";

    /// <summary>
    /// The body of an online web punch with that key. Fixed but for the key, so the same key sent again by the same person is the same envelope (a duplicate,
    /// RN-023), whichever credential sends it.
    /// </summary>
    internal static object WebPunch(string clientPunchId) => new
    {
        envelope = new
        {
            v = 1,
            clientPunchId,
            type = "ClockIn",
            breakType = (string?)null,
            time = new { deviceWallClock = "2027-01-15T09:02:30.000-06:00" },
            captureTz = "America/Mexico_City",
            appVersion = "tst-050",
        },
        signature = (string?)null,
    };

    /// <summary>One record of the sample table in the tenant per parameter, through EF Core and RLS.</summary>
    /// <summary>A draft of the catalogue (a global row of plat), named by its id.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> DraftSetAsync(TestDatabase database)
    {
        var id = Guid.CreateVersion7();
        var code = $"TST-050-{id:N}".ToUpperInvariant();
        await using var connection = await database.OpenAsync();
        await RlsCoverageTests.ExecuteAsync(
            connection, $"INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES ('{id}', '{code}', N'TST-050', N'TST-050', 'Draft', NEWID());");
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["setId"] = id.ToString() };
    }

    /// <summary>A valid body of a version of the catalogue.</summary>
    private static object CatalogDraft() => new
    {
        code = $"TST-050-{Guid.CreateVersion7():N}"[..40].ToUpperInvariant(),
        description = "TST-050",
        sourceRef = "TST-050",
        parameters = new[] { new { key = "tst_050", value = 1, validFrom = "2031-01-01", level = "I", legalBasis = "TST-050", sourceRef = "TST-050" } },
    };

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
