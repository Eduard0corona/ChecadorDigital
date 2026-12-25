using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization;
using Jornada.Modules.Platform;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NodaTime;
using Shouldly;
using Pair = (string Column, string Value);

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>IsHeld()</c> of D28 as other modules ask it (<see cref="ILegalHoldQueries"/>, BLK-F1-033 part 33c-1; D56, PRV-025): the holds of
/// <c>compl.LegalHold</c> that are not released, with their categories, under the row-level security of the tenant of the datum, decided by the pure rule of
/// 33a-1 with the placements of Organization; and it fails closed for a person it cannot resolve and for a hold without categories, which it reports.
/// </summary>
public sealed class LegalHoldQueriesTests(SqlServerFixture sql)
{
    private static readonly Guid Hr = Guid.Parse("0199c000-0000-7000-8000-0000000003f2");
    private static readonly UserId AnaUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000003a1"));
    private static readonly UserId AdminUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000003a2"));
    private static readonly DateInterval March2026 = new(new LocalDate(2026, 3, 1), new LocalDate(2026, 3, 31));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task D28_D56_a_datum_is_held_by_the_holds_in_force_of_its_tenant_that_cover_its_category_and_where_the_person_was_placed()
    {
        var world = new World();
        await using var database = await DatabaseAsync(world);
        var a = await StructureAsync(database, TestDatabase.TenantA, world.Ana, world.Bruno);
        await StructureAsync(database, TestDatabase.TenantB, world.Carla, Guid.CreateVersion7());

        // Tenant A: Location of whoever was at Mérida; the record of the workday of Bruno, released. Tenant B: its Network, whole.
        var merida = Guid.CreateVersion7();
        var released = Guid.CreateVersion7();
        var otherTenant = Guid.CreateVersion7();
        await ExecuteAsync(database, TestDatabase.TenantA, HoldOf(merida, ("ScopeType", "'WorkSite'"), ("ScopeId", $"'{a.Merida}'")), CategoryOf(merida, "Location"));
        await ExecuteAsync(
            database,
            TestDatabase.TenantA,
            HoldOf(
                released, ("ScopeId", $"'{world.Bruno}'"), ("Status", "'Released'"), ("ReleasedByUserId", $"'{Hr}'"), ("ReleasedAtUtc", "'2026-12-02T16:00:00'"),
                ("ReleaseReason", "N'Sentencia firme'")),
            CategoryOf(released, "TimeRecord"));
        await ExecuteAsync(database, TestDatabase.TenantB, HoldOf(otherTenant, ("ScopeType", "'Tenant'"), ("ScopeId", "@tenant")), CategoryOf(otherTenant, "Network"));

        var ana = PersonalDataSubject.Of(EmployeeId.From(world.Ana));
        (await IsHeldAsync(database, TestDatabase.TenantA, ana, DataCategory.Location, March2026)).Holds.ShouldBe([merida], "Ana was at Mérida in March 2026");
        (await IsHeldAsync(database, TestDatabase.TenantA, ana, DataCategory.Selfie, March2026)).ShouldBe(LegalHoldVerdict.NotHeld, "a category it does not name");
        (await IsHeldAsync(database, TestDatabase.TenantA, PersonalDataSubject.Of(EmployeeId.From(world.Bruno)), DataCategory.Location, March2026))
            .ShouldBe(LegalHoldVerdict.NotHeld, "Bruno was at Cancún, not at Mérida");
        (await IsHeldAsync(database, TestDatabase.TenantA, PersonalDataSubject.Of(EmployeeId.From(world.Bruno)), DataCategory.TimeRecord, null))
            .ShouldBe(LegalHoldVerdict.NotHeld, "a released hold freezes nothing");
        (await IsHeldAsync(database, TestDatabase.TenantA, ana, DataCategory.Network, null))
            .ShouldBe(LegalHoldVerdict.NotHeld, "the hold of the whole tenant B is not a hold of tenant A (row-level security)");
        (await IsHeldAsync(database, TestDatabase.TenantB, PersonalDataSubject.Of(EmployeeId.From(world.Carla)), DataCategory.Network, null)).Holds
            .ShouldBe([otherTenant]);

        // A user is resolved to their worker by the members of the tenant; one without a worker, or a worker of another tenant, cannot be placed: held.
        (await IsHeldAsync(database, TestDatabase.TenantA, PersonalDataSubject.Of(AnaUser), DataCategory.Location, March2026)).Holds.ShouldBe([merida]);
        (await IsHeldAsync(database, TestDatabase.TenantA, PersonalDataSubject.Of(AdminUser), DataCategory.Account, null)).ShouldBe(LegalHoldVerdict.Unresolved);
        (await IsHeldAsync(database, TestDatabase.TenantB, ana, DataCategory.Location, March2026))
            .ShouldBe(LegalHoldVerdict.Unresolved, "Ana is not a worker of tenant B: it fails closed, it never reads the holds of A");
        (await IsHeldAsync(database, TestDatabase.TenantA, PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), DataCategory.Location, null))
            .ShouldBe(LegalHoldVerdict.Unresolved, "an unknown worker");
    }

    [Fact]
    public async Task D28_an_active_hold_without_categories_holds_every_category_of_its_scope_and_what_fails_closed_is_counted_without_ids()
    {
        var world = new World();
        await using var database = await DatabaseAsync(world);
        await StructureAsync(database, TestDatabase.TenantA, world.Ana, world.Bruno);
        var empty = Guid.CreateVersion7();
        await ExecuteAsync(database, TestDatabase.TenantA, HoldOf(empty, ("ScopeId", $"'{world.Ana}'")));
        using var failedClosed = new MetricCollector<long>(JornadaTelemetry.Meter, "legal_hold.failed_closed");

        foreach (var category in Enum.GetValues<DataCategory>())
        {
            (await IsHeldAsync(database, TestDatabase.TenantA, PersonalDataSubject.Of(EmployeeId.From(world.Ana)), category, March2026)).Holds
                .ShouldBe([empty], $"{category}: a hold read without categories never means \"nothing\"");
        }

        (await IsHeldAsync(database, TestDatabase.TenantA, PersonalDataSubject.Of(EmployeeId.From(world.Bruno)), DataCategory.Location, March2026))
            .ShouldBe(LegalHoldVerdict.NotHeld, "still limited to its scope: Ana, not Bruno");
        (await IsHeldAsync(database, TestDatabase.TenantA, PersonalDataSubject.Of(AdminUser), DataCategory.Account, null)).IsHeld.ShouldBeTrue();

        var measurements = failedClosed.GetMeasurementSnapshot();
        measurements.Select(static measurement => (measurement.Tags[JornadaTelemetry.Tags.Status], measurement.Value))
            .ShouldBe([.. Enumerable.Repeat<(object?, long)>(("hold_without_categories", 1L), 11), ("subject_unresolved", 1L)]);
        measurements.ShouldAllBe(static measurement => measurement.Tags.Count == 1, "the status only: no tenant, hold or person");
    }

    [Fact]
    public async Task D28_a_caller_in_the_scope_of_another_tenant_is_refused_instead_of_reading_the_holds_of_either()
    {
        var world = new World();
        await using var database = await DatabaseAsync(world);
        await StructureAsync(database, TestDatabase.TenantA, world.Ana, world.Bruno);

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var queries = scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>();
            await Should.ThrowAsync<InvalidOperationException>(
                async () => await queries.IsHeldAsync(TestDatabase.TenantA, PersonalDataSubject.Of(EmployeeId.From(world.Ana)), DataCategory.Location, null, Token));
        }
    }

    [Fact]
    public async Task D28_a_tenant_has_a_hold_while_any_hold_of_its_own_is_not_released_whatever_it_covers()
    {
        // The rule of tenant level of 06 ENT-ImportJob for the CSV of an import that was never validated (PR #533, resolution 8067920878).
        var world = new World();
        await using var database = await DatabaseAsync(world);
        await StructureAsync(database, TestDatabase.TenantA, world.Ana, world.Bruno);
        (await HasAnyHoldAsync(database, TestDatabase.TenantA)).ShouldBeFalse("no hold at all");

        var released = Guid.CreateVersion7();
        await ExecuteAsync(
            database,
            TestDatabase.TenantA,
            HoldOf(
                released, ("Status", "'Released'"), ("ReleasedByUserId", $"'{Hr}'"), ("ReleasedAtUtc", "'2026-12-02T16:00:00'"),
                ("ReleaseReason", "N'Sentencia firme'")),
            CategoryOf(released, "TimeRecord"));
        var otherTenant = Guid.CreateVersion7();
        await ExecuteAsync(database, TestDatabase.TenantB, HoldOf(otherTenant, ("ScopeType", "'Tenant'"), ("ScopeId", "@tenant")), CategoryOf(otherTenant, "Network"));
        (await HasAnyHoldAsync(database, TestDatabase.TenantA)).ShouldBeFalse("a released hold, and a hold of tenant B (row-level security)");
        (await HasAnyHoldAsync(database, TestDatabase.TenantB)).ShouldBeTrue();

        var active = Guid.CreateVersion7();
        await ExecuteAsync(database, TestDatabase.TenantA, HoldOf(active), CategoryOf(active, "Selfie"));
        (await HasAnyHoldAsync(database, TestDatabase.TenantA)).ShouldBeTrue("any active hold, whatever its scope and categories");

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var queries = scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>();
            await Should.ThrowAsync<InvalidOperationException>(async () => await queries.HasAnyHoldAsync(TestDatabase.TenantA, Token));
        }
    }

    private static async Task<bool> HasAnyHoldAsync(TestDatabase database, TenantId tenant)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>().HasAnyHoldAsync(tenant, Token);
    }

    private static async Task<LegalHoldVerdict> IsHeldAsync(
        TestDatabase database, TenantId tenant, PersonalDataSubject subject, DataCategory category, DateInterval? dataDays)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>().IsHeldAsync(tenant, subject, category, dataDays, Token);
    }

    // The host of the Worker or the API: Platform, Organization (the placements) and Compliance, with members who know Ana's user and an administrator who
    // is no worker.
    private Task<TestDatabase> DatabaseAsync(World world) => TestDatabase.CreateAsync(sql, withRoles: true, withDataKeys: true, configure: services =>
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddPlatformModule();
        services.AddScoped<ITenantMembers>(_ => new Members(new Dictionary<UserId, EmployeeId?> { [AnaUser] = EmployeeId.From(world.Ana), [AdminUser] = null }));
        services.AddOrganizationModule();
        services.AddComplianceModule();
        services.AddAuditLogOfTheHost();
        services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
    });

    // Employer Alfa with Mérida and Cancún; the first worker at Mérida since 2026, the second at Cancún since 2026, both at Alfa.
    internal static async Task<Structure> StructureAsync(TestDatabase database, TenantId tenant, Guid atMerida, Guid atCancun)
    {
        var structure = new Structure(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
            VALUES (@alfa, @tenant, N'Alfa', @rfc, 'Moral', 'Federal', N'{}', 'Active');
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@merida, @tenant, @codeM, N'Mérida', 'Office', N'{}', 'America/Merida', 'Active'),
                   (@cancun, @tenant, @codeC, N'Cancún', 'Office', N'{}', 'America/Cancun', 'Active');
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom)
            VALUES (@tenant, @merida, @alfa, '2026-01-01'), (@tenant, @cancun, @alfa, '2026-01-01');
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@first, @tenant, N'Persona', N'Uno', N'Persona', 1, 0, 'Active'), (@second, @tenant, N'Persona', N'Dos', N'Persona', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, @first, @alfa, 'E-001', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly'),
                   (NEWID(), @tenant, @second, @alfa, 'E-002', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, @first, @merida, '2026-01-01', NULL), (NEWID(), @tenant, @second, @cancun, '2026-01-01', NULL);
            """;
        var suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@alfa", structure.Alfa);
        command.Parameters.AddWithValue("@merida", structure.Merida);
        command.Parameters.AddWithValue("@cancun", structure.Cancun);
        command.Parameters.AddWithValue("@first", atMerida);
        command.Parameters.AddWithValue("@second", atCancun);
        command.Parameters.AddWithValue("@rfc", "ALF990101" + suffix[..3]);
        command.Parameters.AddWithValue("@codeM", "MID-" + suffix[..8]);
        command.Parameters.AddWithValue("@codeC", "CUN-" + suffix[..8]);
        await command.ExecuteNonQueryAsync(Token);
        return structure;
    }

    // Each statement as the owner of the tenant, through its row-level security (@tenant is the tenant of the connection).
    internal static async Task ExecuteAsync(TestDatabase database, TenantId tenant, params string[] statements)
    {
        await using var connection = await database.OpenAsync(tenant);
        foreach (var statement in statements)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = statement;
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1, statement);
        }
    }

    // An active hold of the tenant on a worker, without a period, placed by human resources on December 1, 2026 at 16:00 UTC.
    internal static string HoldOf(Guid id, params Pair[] overrides) => RetentionSchemaTests.Insert(
        "LegalHold",
        [
            ("Id", $"'{id}'"), ("TenantId", "@tenant"), ("ScopeType", "'Employee'"), ("ScopeId", $"'{Guid.CreateVersion7()}'"), ("PeriodFrom", "NULL"),
            ("PeriodTo", "NULL"), ("CaseReference", "N'JL-321/2026'"), ("Reason", "N'Demanda laboral en curso'"), ("Status", "'Active'"),
            ("PlacedByUserId", $"'{Hr}'"), ("PlacedAtUtc", "'2026-12-01T16:00:00'"), ("ReleasedByUserId", "NULL"), ("ReleasedAtUtc", "NULL"),
            ("ReleaseReason", "NULL"),
        ],
        overrides);

    internal static string CategoryOf(Guid hold, string category) =>
        RetentionSchemaTests.Insert("LegalHoldCategory", [("TenantId", "@tenant"), ("LegalHoldId", $"'{hold}'"), ("DataCategory", $"'{category}'")], []);

    private sealed class World
    {
        public Guid Ana { get; } = Guid.CreateVersion7();

        public Guid Bruno { get; } = Guid.CreateVersion7();

        public Guid Carla { get; } = Guid.CreateVersion7();
    }

    internal sealed record Structure(Guid Alfa, Guid Merida, Guid Cancun);

    /// <summary>The members of the tenant this test knows: a user and their worker, or a user who is not one.</summary>
    internal sealed class Members(IReadOnlyDictionary<UserId, EmployeeId?> users) : ITenantMembers
    {
        public ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken) =>
            ValueTask.FromResult(users.ContainsKey(user) ? TenantMemberStatus.Active : TenantMemberStatus.None);

        public ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken) =>
            ValueTask.FromResult(users.TryGetValue(user, out var employee) ? employee : null);

        public ValueTask<TenantMember?> FindAsync(UserId user, CancellationToken cancellationToken) =>
            ValueTask.FromResult(users.TryGetValue(user, out var employee) ? new TenantMember(user, "Persona", TenantMemberStatus.Active, false, employee) : null);

        public ValueTask<IReadOnlyList<TenantMember>> ListAsync(TenantMemberQuery query, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<TenantMember>>([]);
    }
}
