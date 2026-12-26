using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Integrity;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The business audit log in <c>compl.AuditEntry</c> (06 ENT-AuditEntry and ENT-AuditEntryNetwork, RF-ADM-017, SEC-045, BLK-F1-003 part 3c-2b) on real SQL
/// Server 2022 with the migrator: <see cref="IAuditTrail"/> in the transaction of a command, the row from which the canonical bytes of
/// <c>jornada-audit/v1</c> are rebuilt and verified against the head, the personal fields only as a digest of the tenant, the IP only as a salted commitment
/// with its network apart for a year, and the protection of both tables (TST-046).
/// </summary>
public sealed class AuditTrailTests(SqlServerFixture sql)
{
    private static readonly Guid Admin = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e01");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("SEC", "SEC-045")]
    public async Task An_audited_action_is_recorded_in_its_command_and_its_row_rebuilds_the_bytes_that_verify_against_the_head()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, withDataKeys: true);
        var occurredAt = Instant.FromUtc(2028, 2, 29, 15, 2, 11) + Duration.FromTicks(4_829_999);
        var actor = new MutableActor();
        await using var services = Services(database, actor, new FieldEncryptionTests.MutableClock(occurredAt));
        var site = Guid.CreateVersion7().ToString();
        var longAgent = "Mozilla/5.0 " + new string('x', 300);
        var emojiAgent = new string('a', 255) + "\U0001F600" + "b";

        // A person from IPv4 with plain and personal changes; the system; support from an IPv4 mapped in IPv6; a person from an IPv6 with a zone.
        actor.Current = new AuditActorContext("User", Admin, "TenantAdmin", null, IPAddress.Parse("203.0.113.7"), longAgent);
        var first = await RecordAsync(services, TestDatabase.TenantA, new AuditRecord("EmployeeUpdated", "Employee", site)
        {
            Scope = new JsonObject { ["area"] = "0193c1c6-0000-7000-8000-000000000001" },
            Changes =
            [
                AuditChange.Plain("radiusM", 150, 200),
                AuditChange.Personal("Email", "ana@example.com", "ana.nueva@example.com"),
                AuditChange.Personal("Phone", "+525512345678", null),
                AuditChange.Personal("Curp", "AAAA000101HDFRRN09", "AAAA000101HDFRRN09"),
                AuditChange.Sensitive("overtimeRestricted", "False", "True"),
            ],
            Reason = "Actualización de datos de contacto",
        });
        actor.Current = AuditActorContext.System;
        var second = await RecordAsync(services, TestDatabase.TenantA, new AuditRecord("PolicyChanged", "Policy", "Punch.offline_window_hours"));
        var grant = Guid.CreateVersion7();
        actor.Current = new AuditActorContext("Support", Guid.CreateVersion7(), null, grant, IPAddress.Parse("::ffff:198.51.100.23"), null);
        var third = await RecordAsync(services, TestDatabase.TenantA, new AuditRecord("SensitiveDataAccessed", "Employee", site));
        actor.Current = new AuditActorContext("User", Admin, null, null, IPAddress.Parse("fe80::1%3"), emojiAgent);
        var fourth = await RecordAsync(services, TestDatabase.TenantA, new AuditRecord("RoleGranted", "RoleAssignment", Guid.CreateVersion7().ToString()));
        new[] { first, second, third, fourth }.ShouldBe([1L, 2L, 3L, 4L]);

        // The rows rebuild the bytes of jornada-audit/v1 that verify against the head of integ (06: the table keeps no copy of the bytes).
        var rows = await AuditLogRows.ReadEntriesAsync(database, TestDatabase.TenantA);
        rows.Count.ShouldBe(4);
        var verification = AuditChainVerifier.Verify(TestDatabase.TenantA.Value, rows.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(4);
        rows[0].OccurredAtUtc.ShouldBe(new DateTime(2028, 2, 29, 15, 2, 11, 482, DateTimeKind.Utc), "truncated to the millisecond, as the row keeps it");
        rows[0].ActorRole.ShouldBe("TenantAdmin");
        rows[0].Reason.ShouldBe("Actualización de datos de contacto");
        rows[0].ScopeJson.ShouldBe("""{"area":"0193c1c6-0000-7000-8000-000000000001"}""");
        rows[2].ActorKind.ShouldBe("Support");
        rows[2].SupportGrantId.ShouldBe(grant);

        // No personal value in clear (06 ENT-AuditEntry): a personal field keeps whether it changed and the digest of the new value with the key of the tenant;
        // a sensitive one of few values (a boolean) keeps only whether it changed, since the frequency of its digest would give the value away (BLOCKER of #122).
        var email = await DigestAsync(services, TestDatabase.TenantA, "Email|ana.nueva@example.com");
        var curp = await DigestAsync(services, TestDatabase.TenantA, "Curp|AAAA000101HDFRRN09");
        rows[0].ChangesJson.ShouldBe(
            $$"""[{"after":200,"before":150,"field":"radiusM"},{"changed":true,"digest":"{{email}}","field":"Email"},{"changed":true,"digest":null,"field":"Phone"},{"changed":false,"digest":"{{curp}}","field":"Curp"},{"changed":true,"digest":null,"field":"overtimeRestricted"}]""");
        foreach (var clear in new[] { "ana@example.com", "ana.nueva@example.com", "5512345678", "AAAA000101HDFRRN09" })
        {
            rows[0].ChangesJson!.ShouldNotContain(clear, Case.Insensitive);
        }

        // The same value has another digest in another tenant: the key is the blind index of the tenant.
        (await DigestAsync(services, TestDatabase.TenantB, "Email|ana.nueva@example.com")).ShouldNotBe(email);

        // The IP only as a salted commitment in the entry; the IP, the salt and the user agent apart, until a year after the action (08 D13).
        rows[1].IpCommitment.ShouldBeNull("the system has no network");
        var networks = await ReadNetworksAsync(database, TestDatabase.TenantA);
        networks.Keys.ShouldBe([rows[0].Id, rows[2].Id, rows[3].Id], ignoreOrder: true, "no network without an IP");
        var expected = new Dictionary<int, (byte[] Address, string Text, string? Agent)>
        {
            [0] = ([203, 0, 113, 7], "203.0.113.7", longAgent[..256]),
            [2] = ([198, 51, 100, 23], "198.51.100.23", null),
            [3] = (IPAddress.Parse("fe80::1").GetAddressBytes(), "fe80::1", new string('a', 255)),
        };
        foreach (var (index, (address, text, agent)) in expected)
        {
            var network = networks[rows[index].Id];
            network.IpAddress.ShouldBe(address, $"entry {index}: the address in its canonical form");
            network.IpSalt.Length.ShouldBe(32);
            HMACSHA256.HashData(network.IpSalt, Encoding.UTF8.GetBytes(text)).ShouldBe(rows[index].IpCommitment, $"entry {index}: HMAC-SHA256(salt, canonical IP)");
            network.UserAgent.ShouldBe(agent);
            network.RetainUntilUtc.ShouldBe(rows[index].OccurredAtUtc.AddYears(1));
        }

        networks[rows[0].Id].RetainUntilUtc.ShouldBe(new DateTime(2029, 2, 28, 15, 2, 11, 482, DateTimeKind.Utc), "a year from 29 February is 28 February");
        networks[rows[0].Id].IpSalt.ShouldNotBe(networks[rows[2].Id].IpSalt, "each IP has its own salt");
    }

    [Fact]
    public async Task An_audited_action_rolls_back_with_its_command_and_the_audit_log_goes_on_from_where_it_was()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, withDataKeys: true);
        var actor = new MutableActor { Current = new AuditActorContext("User", Admin, "TenantAdmin", null, IPAddress.Loopback, "agent") };
        await using var services = Services(database, actor);
        var record = new AuditRecord("EmployeeUpdated", "Employee", Guid.CreateVersion7().ToString())
        {
            Changes = [AuditChange.Personal("Email", null, "ana@example.com")],
        };

        var failed = await RunAsync(services, TestDatabase.TenantA, async (trail, cancellationToken) =>
        {
            await trail.RecordAsync(record, cancellationToken);
            return Error.Failure("TestRolledBack", "The command fails after recording its audit entry.");
        });
        failed.IsFailure.ShouldBeTrue();
        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe((0, 0, 0), "the entry, its network and the head rolled back with the command");

        (await RecordAsync(services, TestDatabase.TenantA, record)).ShouldBe(1);
        await Should.ThrowAsync<InvalidOperationException>(() => RunAsync(services, TestDatabase.TenantA, async (trail, cancellationToken) =>
        {
            await trail.RecordAsync(record, cancellationToken);
            throw new InvalidOperationException("The command throws after recording its audit entry.");
        }));
        (await RecordAsync(services, TestDatabase.TenantA, record)).ShouldBe(2);
        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe((2, 2, 1));
    }

    [Fact]
    public async Task Outside_a_command_or_a_tenant_or_with_a_record_its_columns_refuse_nothing_is_recorded()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, withDataKeys: true);
        var actor = new MutableActor { Current = new AuditActorContext("User", Admin, "TenantAdmin", null, IPAddress.Loopback, null) };
        await using var services = Services(database, actor);
        var record = new AuditRecord("RoleGranted", "RoleAssignment", Guid.CreateVersion7().ToString());

        await using (var scope = services.CreateAsyncScope())
        {
            var trail = scope.ServiceProvider.GetRequiredService<IAuditTrail>();
            (await Should.ThrowAsync<InvalidOperationException>(() => trail.RecordAsync(record, Cancellation))).Message.ShouldContain("tenant");

            using var tenant = TenantScope.Begin(TestDatabase.TenantA);
            (await Should.ThrowAsync<InvalidOperationException>(() => trail.RecordAsync(record, Cancellation))).Message.ShouldContain("transaction");
        }

        foreach (var invalid in new[]
        {
            record with { Reason = new string('r', 401) },
            record with { Changes = [AuditChange.Plain("e-mail", null, 1)] },
            record with { Changes = [AuditChange.Plain("1field", null, 1)] },
            record with { Changes = [AuditChange.Personal("Email\n", null, "a@example.com")] }, // `$` would admit a final new line; `\z` does not (MINOR of #120)
            record with { Changes = [AuditChange.Plain("radiusM", 1, 2), AuditChange.Personal("radiusM", "a", "b")] },
            record with { Changes = [AuditChange.Sensitive("overtime-restricted", "False", "True")] },
            record with { Changes = [AuditChange.Personal("overtimeRestricted", null, "a"), AuditChange.Sensitive("overtimeRestricted", "False", "True")] },
            record with { Action = "Role Granted" },
            record with { EntityId = "" },
        })
        {
            await Should.ThrowAsync<ArgumentException>(() => RecordAsync(services, TestDatabase.TenantA, invalid), invalid.ToString());
        }

        (await Should.ThrowAsync<CanonicalJsonException>(() => RecordAsync(services, TestDatabase.TenantA, record with
        {
            Changes = [AuditChange.Plain("radiusM", null, 0.5)],
        }))).Error.ShouldBe(CanonicalJsonError.NotAnInteger);

        // An actor the chain refuses (a person for the system) records nothing either.
        actor.Current = AuditActorContext.System with { UserId = Admin };
        await Should.ThrowAsync<ArgumentException>(() => RecordAsync(services, TestDatabase.TenantA, record));

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe((0, 0, 0), "nothing was recorded, not even the head");
    }

    [Fact]
    public void Without_an_actor_of_its_host_the_audit_log_does_not_resolve_instead_of_naming_the_system()
    {
        // Fail-closed: a host that forgot its accessor would record the actions of people as actions of the system.
        var failure = Should.Throw<AggregateException>(() => TestDatabase.BuildServices("Server=unused;Database=unused", services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.AddSingleton<IClock>(SystemClock.Instance);
            services.AddComplianceModule();
            services.AddIntegrityModule();
            services.AddScoped<IEmployeeScopeFilter, AuditLogServices.NoOneInScope>();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
        }));
        failure.Message.ShouldContain(nameof(IAuditActorAccessor));
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_an_audit_entry_is_append_only_and_the_retention_role_has_no_direct_dml_on_its_network()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, withDataKeys: true);
        var actor = new MutableActor { Current = new AuditActorContext("User", Admin, "TenantAdmin", null, IPAddress.Parse("203.0.113.7"), "agent") };
        await using var services = Services(database, actor);
        await RecordAsync(services, TestDatabase.TenantA, new AuditRecord("RoleGranted", "RoleAssignment", Guid.CreateVersion7().ToString()));
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM compl.AuditEntry;")).ShouldBe(1, "the application reads the audit log");
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM compl.AuditEntryNetwork;")).ShouldBe(1, "and its network");
            foreach (var statement in new[]
            {
                "UPDATE compl.AuditEntry SET Reason = N'rewritten';",
                "DELETE FROM compl.AuditEntry;",
                "UPDATE compl.AuditEntryNetwork SET UserAgent = N'rewritten';",
                "DELETE FROM compl.AuditEntryNetwork;",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        // The owner has every permission: the trigger keeps the entry, purge flag or not.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.AuditEntry SET Reason = N'rewritten';"))).Number.ShouldBe(51000);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM compl.AuditEntry;"))).Number.ShouldBe(51000);

        // BLK-F1-033 part 33g-1f-2b (open question 118, #525): the transitional direct grant of the retention role on the network is retired. A real member
        // of the role gets 229 on UPDATE and DELETE of the network, with or without the Retention mode; the purge of R-IP and R-AUD will go by a signed path
        // of its own, network before entry, which is not enabled.
        foreach (var purge in new[] { false, true })
        {
            if (purge)
            {
                await AppendOnlyTests.ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'Retention';");
            }

            await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
            {
                foreach (var statement in new[] { "UPDATE compl.AuditEntryNetwork SET UserAgent = N'rewritten';", "DELETE FROM compl.AuditEntryNetwork;" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, $"{statement} (purge mode {purge})");
                }
            }
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe((1, 1, 1), "nothing was deleted by the role");

        // STRUCTURAL ONLY, NOT THE PURGE OF R-AUD AND NOT CREDITED: two signed test procedures (created here, never deployed) prove that the foreign key keeps
        // an entry with a network and that the chain keeps its anchored head once both are gone. Each one deletes whole tables with a certificate made for
        // the test; neither is the signed path of R-IP or R-AUD, which checks the policy, the holds and the term and does not exist yet.
        await AppendOnlyTests.CreateSignedPurgeProceduresAsync(connection, "compl.AuditEntryNetwork", "compl.AuditEntry");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "EXEC retention.usp_PurgeAuditEntry;"))).Number
                .ShouldBe(547, "an entry with a network is not purged before its network");
            (await AppendOnlyTests.ExecuteAsync(connection, "EXEC retention.usp_PurgeAuditEntryNetwork;")).ShouldBe(1);
            (await AppendOnlyTests.ExecuteAsync(connection, "EXEC retention.usp_PurgeAuditEntry;")).ShouldBe(1);
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe((0, 0, 1), "the head stays (06 ENT-AuditEntry: the purge keeps the anchored head)");
    }

    [Fact]
    public async Task Another_tenant_never_sees_an_audit_entry_or_its_network()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, withDataKeys: true);
        var actor = new MutableActor { Current = new AuditActorContext("User", Admin, "TenantAdmin", null, IPAddress.Loopback, null) };
        await using var services = Services(database, actor);
        await RecordAsync(services, TestDatabase.TenantA, new AuditRecord("RoleGranted", "RoleAssignment", Guid.CreateVersion7().ToString()));

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe((1, 1, 1), "control");
        (await CountsAsync(database, TestDatabase.TenantB)).ShouldBe((0, 0, 0));
        (await RecordAsync(services, TestDatabase.TenantB, new AuditRecord("RoleGranted", "RoleAssignment", "x"))).ShouldBe(1, "the audit log of B starts at 1");
    }

    [Fact]
    public async Task A_command_that_committed_to_the_address_with_its_own_salt_gives_it_and_the_entry_keeps_that_commitment()
    {
        // RN-161 (BLK-F1-019 part 19e-1): the acceptance of a correction commits to the address of the worker in its event; the entry keeps the address for a
        // year under the same salt, so it verifies the commitment of the event too. A salt of another length is refused before anything is written.
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, withDataKeys: true);
        var actor = new MutableActor { Current = new AuditActorContext("User", Admin, "Employee", null, IPAddress.Parse("::ffff:189.203.4.12"), null) };
        await using var services = Services(database, actor);
        var salt = RandomNumberGenerator.GetBytes(32);
        var seq = await RecordAsync(services, TestDatabase.TenantA, new AuditRecord("CorrectionAccepted", "PunchCorrection", Guid.CreateVersion7().ToString()) { IpSalt = salt });

        var row = (await AuditLogRows.ReadEntriesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        row.Seq.ShouldBe(seq);
        var network = (await ReadNetworksAsync(database, TestDatabase.TenantA))[row.Id];
        network.IpSalt.ShouldBe(salt);
        row.IpCommitment.ShouldBe(HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes("189.203.4.12")), "the commitment a module computes with the same salt");

        await Should.ThrowAsync<ArgumentException>(() => RunAsync(
            services, TestDatabase.TenantA, (trail, cancellationToken) => RecordInCommandAsync(trail, new AuditRecord("CorrectionAccepted", "PunchCorrection", "x") { IpSalt = new byte[16] }, cancellationToken)));
        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe((1, 1, 1));
    }

    /// <summary>Records an audit entry in its own scope and command of the tenant, as a handler does.</summary>
    private static async Task<long> RecordAsync(ServiceProvider services, TenantId tenant, AuditRecord record)
    {
        var result = await RunAsync(services, tenant, (trail, cancellationToken) => RecordInCommandAsync(trail, record, cancellationToken));
        result.IsSuccess.ShouldBeTrue();
        return result.Value;
    }

    private static async Task<Result<long>> RecordInCommandAsync(IAuditTrail trail, AuditRecord record, CancellationToken cancellationToken) =>
        await trail.RecordAsync(record, cancellationToken);

    private static async Task<Result<long>> RunAsync(ServiceProvider services, TenantId tenant, Func<IAuditTrail, CancellationToken, Task<Result<long>>> command)
    {
        using var scopeOfTenant = TenantScope.Begin(tenant);
        await using var scope = services.CreateAsyncScope();
        var trail = scope.ServiceProvider.GetRequiredService<IAuditTrail>();
        return await scope.ServiceProvider.GetRequiredService<IUnitOfWork>()
            .ExecuteInTransactionAsync(cancellationToken => command(trail, cancellationToken), Cancellation);
    }

    /// <summary>The digest the audit log keeps for a personal value (06 ENT-AuditEntry): the blind index of the tenant for <c>compl.AuditEntry|ChangesJson</c>.</summary>
    private static async Task<string> DigestAsync(ServiceProvider services, TenantId tenant, string message)
    {
        using var scopeOfTenant = TenantScope.Begin(tenant);
        await using var scope = services.CreateAsyncScope();
        var digest = await scope.ServiceProvider.GetRequiredService<IFieldEncryptor>()
            .BlindIndexAsync(new EncryptedColumn("compl", "AuditEntry", "ChangesJson"), message, Cancellation);
        return Convert.ToHexStringLower(digest);
    }

    private static ServiceProvider Services(TestDatabase database, IAuditActorAccessor actor, IClock? clock = null) =>
        TestDatabase.BuildServices(database.ConnectionString, services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.AddSingleton(clock ?? SystemClock.Instance);
            services.AddSingleton(actor);
            services.AddComplianceModule();
            // The handlers of the agreement read the employers of Organization (BLK-F1-020, part 20d): this host has no
            // Organization module and no test here calls them, so the factory is never invoked (nor validated at build).
            services.AddScoped<IOrganizationQueries>(static _ => throw new InvalidOperationException("This host has no Organization module."));
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
        });

    private static async Task<Dictionary<long, NetworkRow>> ReadNetworksAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT AuditEntryId, IpAddress, IpSalt, UserAgent, RetainUntilUtc FROM compl.AuditEntryNetwork;";
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        var rows = new Dictionary<long, NetworkRow>();
        while (await reader.ReadAsync(Cancellation))
        {
            rows.Add(
                reader.GetInt64(0),
                new NetworkRow((byte[])reader[1], (byte[])reader[2], reader.IsDBNull(3) ? null : reader.GetString(3), DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc)));
        }

        return rows;
    }

    /// <summary>The entries, networks and heads a tenant sees.</summary>
    private static async Task<(int Entries, int Networks, int Heads)> CountsAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        return (
            (int)(await ScalarAsync(connection, "SELECT COUNT(*) FROM compl.AuditEntry;"))!,
            (int)(await ScalarAsync(connection, "SELECT COUNT(*) FROM compl.AuditEntryNetwork;"))!,
            (int)(await ScalarAsync(connection, "SELECT COUNT(*) FROM integ.AuditChainHead;"))!);
    }

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Cancellation);
    }

    private sealed record NetworkRow(byte[] IpAddress, byte[] IpSalt, string? UserAgent, DateTime RetainUntilUtc);

    /// <summary>The actor of the test, which it changes between actions.</summary>
    private sealed class MutableActor : IAuditActorAccessor
    {
        public AuditActorContext Current { get; set; } = AuditActorContext.System;
    }
}
