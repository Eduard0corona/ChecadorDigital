using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Pair = (string Column, string Value);

namespace Jornada.IntegrationTests;

/// <summary>
/// The parity of the evaluation of the legal holds inside the signed procedures of suppression of <c>time</c> and of the network of the audit log with the rule of the domain (BLK-F1-033 part
/// 33g-1e2; resolution of the owner of 2026-12-24, open question 111: "evitar dos implementaciones divergentes: pruebas de paridad con el dominio"). For
/// each hold of a table (kind of scope × categories × period, plus released ones) and each worker of a set of placements (adscribed and employed, moved from
/// one work site and legal entity to another, placed nowhere, placed only by empty periods, and unknown to Organization), the erasing call of
/// <c>retention.usp_SuppressPunchLocations</c>, of <c>retention.usp_SuppressPunchNetworks</c> and of <c>retention.usp_SuppressAuditEntryNetworks</c> (part
/// 33g-1f-1, over the network of an entry of the audit log where the worker's user acted), made directly by a real login of the role with the lock
/// and rolled back, must refuse the worker's row as held exactly when <c>IsHeld()</c> (<see cref="ILegalHoldQueries"/>: <c>LegalHoldVerdicts</c> over
/// <c>LegalHolds.Covers</c>, through the signed reads of the retention host) says held for <c>dataDays: null</c>, the question the handlers ask.
/// </summary>
/// <remarks>
/// The kind of scope and the category this code does not know are written with their CHECK disabled (06 does not allow them; the rule fails closed for
/// them, and so must the procedure). So are an adscription and a labour relation with an empty period. Each hold is released before the next one, so only
/// one is in force at a time.
/// </remarks>
[Trait("TST", "TST-119")]
public sealed class RetentionHoldParityTests(SqlServerFixture sql)
{
    private const string Locations = "retention.usp_SuppressPunchLocations";

    private const string Networks = "retention.usp_SuppressPunchNetworks";

    private const string AuditNetworks = "retention.usp_SuppressAuditEntryNetworks";

    /// <summary>Every signed procedure of suppression that evaluates the legal holds, with its category (parts 33g-1e2 and 33g-1f-1).</summary>
    private static readonly (string Procedure, DataCategory Category)[] Procedures =
        [(Locations, DataCategory.Location), (Networks, DataCategory.Network), (AuditNetworks, DataCategory.Network)];

    private static readonly Guid Hr = Guid.Parse("0199c000-0000-7000-8000-0000000004f6");

    private static readonly DateTime Punched = new(2026, 3, 2, 15, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task D28_the_procedures_hold_exactly_what_LegalHolds_Covers_holds_for_every_scope_category_period_placement_and_release()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true, withPunches: true);
        var world = await WorldAsync(database);
        var login = await RetentionReadsTests.LoginAsync(database);
        await using var session = await SuppressionSession.OpenAsync(login, TestDatabase.TenantA);
        await using var retention = RetentionReadsTests.RetentionHost(login, signed: true);

        var mismatches = new List<string>();
        var verdicts = new Dictionary<(string Case, string Subject, DataCategory Category), bool>();
        var tally = new Dictionary<string, (int Held, int Free)>(StringComparer.Ordinal);
        foreach (var hold in Cases(world))
        {
            var id = Guid.CreateVersion7();
            await PlaceAsync(database, id, hold);
            foreach (var subject in world.Subjects)
            {
                foreach (var (procedure, category) in Procedures)
                {
                    var answer = procedure == AuditNetworks
                        ? await session.OnceAsync(procedure, subject.Request, [subject.Entry], commit: false)
                        : await session.OnceAsync(procedure, subject.Request, [subject.Punch], commit: false);
                    (answer.Held || answer.Deleted == 1).ShouldBeTrue($"{hold.Name}, {subject.Name}, {procedure}: {answer.Error} {answer.Message}");
                    var domain = (await IsHeldAsync(retention, subject.Employee, category)).IsHeld;
                    if (answer.Held != domain)
                    {
                        mismatches.Add($"{hold.Name}, {subject.Name}, {procedure}: SQL {(answer.Held ? "held" : "free")}, LegalHolds.Covers {(domain ? "held" : "free")}");
                    }

                    if (verdicts.TryGetValue((hold.Name, subject.Name, category), out var other) && other != answer.Held)
                    {
                        mismatches.Add($"{hold.Name}, {subject.Name}, {category}: the two procedures of the category diverge");
                    }

                    verdicts[(hold.Name, subject.Name, category)] = answer.Held;
                    var count = tally.GetValueOrDefault(hold.ScopeType);
                    tally[hold.ScopeType] = answer.Held ? (count.Held + 1, count.Free) : (count.Held, count.Free + 1);
                }
            }

            if (!hold.Released)
            {
                await ReleaseAsync(database, id);
            }
        }

        mismatches.ShouldBeEmpty();

        // The table is not degenerate: every kind of scope holds some worker and leaves some free (the unknown worker is always held, and a category the
        // hold does not name frees the rest).
        tally.Keys.ShouldBe(["Employee", "WorkSite", "Employer", "Tenant", "Team"], ignoreOrder: true);
        tally.ShouldAllBe(static pair => pair.Value.Held > 0 && pair.Value.Free > 0);

        // And it answers what D28 says, independently of both evaluations, at the edges of the placements.
        verdicts[("Employee Ana · Location · always", "Ana", DataCategory.Location)].ShouldBeTrue();
        verdicts[("Employee Ana · Location · always", "Ana", DataCategory.Network)].ShouldBeFalse("a category it does not name");
        verdicts[("Employee Ana · Location · always", "Bruno", DataCategory.Location)].ShouldBeFalse();
        verdicts[("Employee Ana · Location · always", "Unknown", DataCategory.Location)].ShouldBeTrue("Organization cannot place an unknown worker");
        verdicts[("WorkSite Mérida · Location · Q1 2025", "Moved", DataCategory.Location)].ShouldBeTrue("at Mérida in the first quarter of 2025");
        verdicts[("WorkSite Mérida · Location · Q1 2025", "Ana", DataCategory.Location)].ShouldBeFalse("at Mérida only from 2026");
        verdicts[("WorkSite Mérida · Location · Q1 2025", "Unplaced", DataCategory.Location)].ShouldBeTrue("placed nowhere: it fails closed");
        verdicts[("WorkSite Mérida · Location · Q1 2025", "Empty", DataCategory.Location)].ShouldBeTrue("an empty adscription places nobody");
        verdicts[("WorkSite Mérida · Location · 1 Jul 2025", "Moved", DataCategory.Location)].ShouldBeFalse("ValidTo is exclusive: at Cancún that day");
        verdicts[("WorkSite Cancún · Location · 1 Jul 2025", "Moved", DataCategory.Location)].ShouldBeTrue();
        verdicts[("Employer Alfa · Location · 1 Jul 2025", "Moved", DataCategory.Location)].ShouldBeFalse("TerminationDate is inclusive: 30 June");
        verdicts[("Employer Beta · Location · 1 Jul 2025", "Moved", DataCategory.Location)].ShouldBeTrue();
        verdicts[("Tenant · TimeRecord · always", "Ana", DataCategory.Location)].ShouldBeFalse();
        verdicts[("Tenant · none · always", "Ana", DataCategory.Network)].ShouldBeTrue("a hold without categories holds every category");
        verdicts[("Tenant · Bogus · always", "Ana", DataCategory.Location)].ShouldBeTrue("a category this code does not know holds every category");
        verdicts[("Team · Location · always", "Bruno", DataCategory.Location)].ShouldBeTrue("a kind of scope this code does not know holds everyone");
        verdicts[("Tenant · Location · until 2024", "Ana", DataCategory.Location)].ShouldBeTrue("dataDays: null meets any period of the tenant");
        verdicts[("Employer Alfa · Location · until 2024", "Ana", DataCategory.Location)].ShouldBeFalse("not employed by Alfa before 2025");
        verdicts[("released WorkSite Mérida · Location, Network", "Ana", DataCategory.Location)].ShouldBeFalse("a released hold freezes nothing");
        verdicts[("released WorkSite Mérida · Location, Network", "Unknown", DataCategory.Location)].ShouldBeTrue("but the unknown worker stays held");

        // Nothing was erased: every call was rolled back.
        (await CountAsync(database, "SELECT COUNT(*) FROM [time].PunchLocation;")).ShouldBe(world.Subjects.Count);
        (await CountAsync(database, "SELECT COUNT(*) FROM [time].PunchNetwork;")).ShouldBe(world.Subjects.Count);
        (await CountAsync(database, "SELECT COUNT(*) FROM compl.AuditEntryNetwork;")).ShouldBe(world.Subjects.Count);
    }

    [Fact]
    public async Task D28_the_categories_each_procedure_knows_are_exactly_those_of_DataCategory_so_none_of_them_is_read_as_unknown()
    {
        // The procedures repeat the names of DataCategory to tell a category they do not know (which holds every category, as LegalHolds.Covers does). A name
        // missing there would make a hold of that category hold every other one (it fails closed, but diverges); one left over would be a name 06 lacks.
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true, withPunches: true);
        await using var connection = await database.OpenAsync();
        foreach (var (procedure, _) in Procedures)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT OBJECT_DEFINITION(OBJECT_ID(@procedure));";
            command.Parameters.AddWithValue("@procedure", procedure);
            var text = (string)(await command.ExecuteScalarAsync(Token))!;
            var known = Regex.Match(
                text, @"c\.DataCategory COLLATE Latin1_General_100_BIN2 NOT IN \((?<names>[^)]*)\)", RegexOptions.None, TimeSpan.FromSeconds(1));
            known.Success.ShouldBeTrue(procedure);
            known.Groups["names"].Value.Split(',').Select(static name => name.Trim().Trim('\'')).ShouldBe(Enum.GetNames<DataCategory>(), ignoreOrder: true, procedure);
        }
    }

    // Every kind of scope (one of each subject it can name, plus one this code does not know) × five sets of categories × five periods, and every kind of
    // scope released.
    private static IEnumerable<HoldCase> Cases(World world)
    {
        (string Type, string Label, string ScopeId)[] scopes =
        [
            ("Employee", "Employee Ana", $"'{world.Ana}'"), ("Employee", "Employee Moved", $"'{world.Moved}'"),
            ("WorkSite", "WorkSite Mérida", $"'{world.Structure.Merida}'"), ("WorkSite", "WorkSite Cancún", $"'{world.Structure.Cancun}'"),
            ("Employer", "Employer Alfa", $"'{world.Structure.Alfa}'"), ("Employer", "Employer Beta", $"'{world.Beta}'"),
            ("Tenant", "Tenant", "@tenant"), ("Team", "Team", $"'{Guid.CreateVersion7()}'"),
        ];
        string[][] categories = [["Location"], ["Network"], ["TimeRecord"], [], ["Bogus"]];
        (string Label, string? From, string? To)[] periods =
        [
            ("always", null, null), ("Q1 2025", "2025-01-01", "2025-03-31"), ("from Sep 2025", "2025-09-01", null), ("until 2024", null, "2024-12-31"),
            ("1 Jul 2025", "2025-07-01", "2025-07-01"),
        ];
        foreach (var scope in scopes)
        {
            foreach (var named in categories)
            {
                foreach (var period in periods)
                {
                    var label = named.Length == 0 ? "none" : string.Join(", ", named);
                    yield return new HoldCase($"{scope.Label} · {label} · {period.Label}", scope.Type, scope.ScopeId, named, period.From, period.To, Released: false);
                }
            }

            yield return new HoldCase($"released {scope.Label} · Location, Network", scope.Type, scope.ScopeId, ["Location", "Network"], null, null, Released: true);
        }
    }

    private static async Task PlaceAsync(TestDatabase database, Guid id, HoldCase hold)
    {
        List<Pair> overrides =
        [
            ("ScopeType", $"'{hold.ScopeType}'"), ("ScopeId", hold.ScopeId), ("PeriodFrom", hold.From is null ? "NULL" : $"'{hold.From}'"),
            ("PeriodTo", hold.To is null ? "NULL" : $"'{hold.To}'"),
        ];
        if (hold.Released)
        {
            overrides.AddRange([("Status", "'Released'"), ("ReleasedByUserId", $"'{Hr}'"), ("ReleasedAtUtc", "'2026-12-02T16:00:00'"), ("ReleaseReason", "N'Sentencia firme'")]);
        }

        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, [LegalHoldQueriesTests.HoldOf(id, [.. overrides]), .. hold.Categories.Select(category => LegalHoldQueriesTests.CategoryOf(id, category))]);
    }

    internal static Task ReleaseAsync(TestDatabase database, Guid hold) => LegalHoldQueriesTests.ExecuteAsync(
        database,
        TestDatabase.TenantA,
        $"UPDATE compl.LegalHold SET Status = 'Released', ReleasedByUserId = '{Hr}', ReleasedAtUtc = '2026-12-02T16:00:00', ReleaseReason = N'Sentencia firme' WHERE Id = '{hold}';");

    // IsHeld() as the pipeline asks it in the retention host: in the tenant of A, in the transaction of a unit of work, for dataDays: null.
    internal static async Task<LegalHoldVerdict> IsHeldAsync(ServiceProvider services, Guid employee, DataCategory category)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<LegalHoldVerdict>(
            async _ => Result.Success(await scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>()
                .IsHeldAsync(TestDatabase.TenantA, PersonalDataSubject.Of(EmployeeId.From(employee)), category, null, Token)),
            Token);
        return result.Value;
    }

    private static async Task<int> CountAsync(TestDatabase database, string query)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task StatementsAsync(TestDatabase database, string statements)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = statements;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        await command.ExecuteNonQueryAsync(Token);
    }

    /// <summary>
    /// Tenant A: Alfa with Mérida and Cancún; Ana at Mérida and Bruno at Cancún, both at Alfa, since 2026; Moved at Mérida and Alfa in the first half of
    /// 2025 and at Cancún and Beta since July 1, 2025; Unplaced, a worker with no adscription or labour relation; Empty, one whose only adscription and
    /// labour relation have empty periods (written with their CHECK disabled); and Unknown, an id Organization does not know. Each one with a web punch
    /// with its location and its network, an account that acted in an entry of the audit log with its network, and an answered ARCO request whose
    /// resolution orders the suppression of Location and Network. The CHECKs of the kind of scope and
    /// of the category of a hold are left disabled for the cases this code does not know.
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database)
    {
        var (ana, bruno, moved, unplaced, empty, unknown, beta) =
            (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var structure = await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        var suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        await StatementsAsync(database, $"""
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
            VALUES ('{beta}', @tenant, N'Beta', 'BET990101{suffix[..3]}', 'Moral', 'Federal', NCHAR(123) + NCHAR(125), 'Active');
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES ('{moved}', @tenant, N'Persona', N'Tres', N'Persona', 1, 0, 'Active'), ('{unplaced}', @tenant, N'Persona', N'Cuatro', N'Persona', 1, 0, 'Active'),
                   ('{empty}', @tenant, N'Persona', N'Cinco', N'Persona', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, '{moved}', '{structure.Alfa}', 'P-101', '2025-01-01', '2025-01-01', '2025-06-30', 'EmployerTransfer', 0, 'Weekly'),
                   (NEWID(), @tenant, '{moved}', '{beta}', 'P-102', '2025-07-01', '2025-07-01', NULL, NULL, 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, '{moved}', '{structure.Merida}', '2025-01-01', '2025-07-01'), (NEWID(), @tenant, '{moved}', '{structure.Cancun}', '2025-07-01', NULL);
            ALTER TABLE org.EmployeeAssignment NOCHECK CONSTRAINT CK_EmployeeAssignment_Validity;
            ALTER TABLE org.Employment NOCHECK CONSTRAINT CK_Employment_Termination;
            ALTER TABLE compl.LegalHold NOCHECK CONSTRAINT CK_LegalHold_ScopeType;
            ALTER TABLE compl.LegalHoldCategory NOCHECK CONSTRAINT CK_LegalHoldCategory_DataCategory;
            """);
        await StatementsAsync(database, $"""
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, '{empty}', '{structure.Alfa}', 'P-103', '2025-03-01', '2025-03-01', '2025-02-28', 'Other', 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, '{empty}', '{structure.Merida}', '2025-03-01', '2025-03-01');
            """);

        var subjects = new List<Subject>();
        var folio = 0;
        foreach (var (name, employee) in new[] { ("Ana", ana), ("Bruno", bruno), ("Moved", moved), ("Unplaced", unplaced), ("Empty", empty), ("Unknown", unknown) })
        {
            var punch = await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, structure, employee, Punched.AddMinutes(folio));
            var (request, _) = await RetentionWritesTests.RequestAsync(
                database, TestDatabase.TenantA, employee, ++folio, "Cancellation", ("Location", "Suppress"), ("Network", "Suppress"));
            subjects.Add(new Subject(name, employee, punch, await EntryAsync(database, employee, 1000 + folio), request));
        }

        return new World(structure, beta, ana, moved, subjects);
    }

    // An account of the worker in tenant A (also for one Organization does not know) and an entry of the audit log where it acted, with its network; the
    // hashes are random (the chain is not under test here). Returns the id of the entry.
    internal static async Task<long> EntryAsync(TestDatabase database, Guid employee, long seq)
    {
        var user = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, user, employee, "Active");
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO compl.AuditEntry (TenantId, Seq, OccurredAtUtc, ActorUserId, ActorKind, ActorRole, Action, EntityType, EntityId, IpCommitment, PrevHash, EntryHash)
            VALUES (@tenant, {seq}, '2026-03-02T15:00:00', @user, 'User', 'Employee', 'EmployeeContactChanged', 'Employee', @employee, CRYPT_GEN_RANDOM(32),
                CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32));
            DECLARE @entry bigint = SCOPE_IDENTITY();
            INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, UserAgent, RetainUntilUtc)
            VALUES (@tenant, @entry, 0xC9960A2E, CRYPT_GEN_RANDOM(32), N'Navegador', '2027-03-02T15:00:00');
            SELECT @entry;
            """;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@user", user);
        command.Parameters.AddWithValue("@employee", employee.ToString());
        return (long)(await command.ExecuteScalarAsync(Token))!;
    }

    private sealed record HoldCase(string Name, string ScopeType, string ScopeId, string[] Categories, string? From, string? To, bool Released);

    private sealed record Subject(string Name, Guid Employee, Guid Punch, long Entry, Guid Request);

    private sealed record World(LegalHoldQueriesTests.Structure Structure, Guid Beta, Guid Ana, Guid Moved, IReadOnlyList<Subject> Subjects);
}
