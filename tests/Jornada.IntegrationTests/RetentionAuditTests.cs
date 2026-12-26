using System.Data;
using System.Data.SqlTypes;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The audit log of the pipeline of personal data through the signed procedures of <c>retention</c> (06 §8, writes of the pipeline, <c>PA-021-19</c>;
/// ADR-IMP-015; BLK-F1-033 part 33g-1d): the head of the tenant locked and moved by <c>retention.usp_LockAuditChainHead</c> and
/// <c>retention.usp_AdvanceAuditChainHead</c>, and the entry with its network written by <c>retention.usp_RecordAuditEntry</c>, all in the transaction of
/// the operation. The hash of <c>jornada-audit/v1</c> is still computed in C#; the procedures accept only the entry that follows the head. TST-119 (k): the
/// races, the rollback and the cross access, with the permissions the migrator gives (a member of <c>jornada_retention_role</c> impersonated, or a real
/// login of the role behind the composition of the retention host).
/// </summary>
[Trait("TST", "TST-119")]
public sealed class RetentionAuditTests(SqlServerFixture sql)
{
    private const string RetentionUser = "test_retention";

    private const string Lock = "retention.usp_LockAuditChainHead";

    private const string Advance = "retention.usp_AdvanceAuditChainHead";

    private const string Record = "retention.usp_RecordAuditEntry";

    private static readonly DateTime Noon = new(2027, 7, 16, 12, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SEC_004_the_role_reaches_the_audit_log_and_its_head_only_through_the_signed_procedures()
    {
        await using var database = await DatabaseAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        var hash = "0x" + new string('a', 64);

        // TST-119 (k): with the context of its tenant, the role neither reads nor creates nor moves the head, and writes no entry nor network directly.
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            foreach (var statement in new[]
            {
                "SELECT LastSeq FROM integ.AuditChainHead;",
                $"INSERT INTO integ.AuditChainHead (TenantId, LastSeq, LastEntryHash, UpdatedAtUtc) VALUES ('{TestDatabase.TenantA.Value}', 1, {hash}, '2027-07-16T12:00:00');",
                "UPDATE integ.AuditChainHead SET LastSeq = LastSeq + 1;",
                $"""
                INSERT INTO compl.AuditEntry (TenantId, Seq, OccurredAtUtc, ActorKind, Action, EntityType, EntityId, PrevHash, EntryHash)
                VALUES ('{TestDatabase.TenantA.Value}', 1, '2027-07-16T12:00:00', 'System', 'PersonalDataProcessed', 'RetentionRun', 'x', {hash}, {hash});
                """,
                $"""
                INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, RetainUntilUtc)
                VALUES ('{TestDatabase.TenantA.Value}', 1, 0x7F000001, {hash}, '2028-07-16T12:00:00');
                """,
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        // No other identity runs the three procedures.
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            foreach (var procedure in new[] { Lock, Advance, Record })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"EXEC {procedure} @TenantId = '{TestDatabase.TenantA.Value}';")))
                    .Number.ShouldBe(229, procedure);
            }
        }
    }

    [Fact]
    public async Task TST_119_k_the_signed_procedures_accept_only_the_entry_that_follows_the_head_and_a_rolled_back_operation_leaves_nothing()
    {
        await using var database = await DatabaseAsync();
        var genesis = Genesis(TestDatabase.TenantA);
        var (first, second, other) = (RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));
        var salt = RandomNumberGenerator.GetBytes(32);

        // Outside the transaction of an operation, without the context of the tenant or with another one, or without a parameter: nothing.
        (await SessionAsync(database, Calls((Lock, [])), transaction: false)).ShouldBe(52002);
        (await SessionAsync(database, Calls((Advance, AdvanceOf(1, genesis, first, Noon))), transaction: false)).ShouldBe(52002);
        (await SessionAsync(database, Calls((Record, EntryOf(1, Noon, genesis, first))), transaction: false)).ShouldBe(52002);
        foreach (var procedure in new[] { Lock, Advance, Record })
        {
            (string, object?)[] parameters = procedure == Lock ? [] : procedure == Advance ? AdvanceOf(1, genesis, first, Noon) : EntryOf(1, Noon, genesis, first);
            (await SessionAsync(database, Calls((procedure, parameters)), noContext: true)).ShouldBe(52000, procedure);
            (await SessionAsync(database, Calls((procedure, parameters)), context: TestDatabase.TenantB)).ShouldBe(52000, procedure);
        }

        (await SessionAsync(database, Calls((Advance, AdvanceOf(1, null, first, Noon))))).ShouldBe(52001);
        (await SessionAsync(database, Calls((Record, EntryOf(1, Noon, genesis, null))))).ShouldBe(52001);

        // The first entry has the seq 1 and follows the genesis of its tenant, not the one of another; the entry is the one the head just moved to.
        (await SessionAsync(database, Calls((Advance, AdvanceOf(2, genesis, first, Noon))))).ShouldBe(52002, "a first entry at 2");
        (await SessionAsync(database, Calls((Advance, AdvanceOf(1, Genesis(TestDatabase.TenantB), first, Noon))))).ShouldBe(52002, "the genesis of B");
        (await SessionAsync(database, Calls((Record, EntryOf(1, Noon, genesis, first))))).ShouldBe(52002, "an entry without its head");
        (await SessionAsync(database, Calls((Advance, AdvanceOf(1, genesis, first, Noon)), (Record, EntryOf(1, Noon, genesis, other)))))
            .ShouldBe(52002, "another hash than the head");
        (await SessionAsync(database, Calls((Advance, AdvanceOf(1, genesis, first, Noon)), (Record, EntryOf(1, Noon.AddSeconds(1), genesis, first)))))
            .ShouldBe(52002, "another instant than the head");

        // The network goes whole and with its commitment, or not at all.
        (await SessionAsync(database, Calls((Advance, AdvanceOf(1, genesis, first, Noon)), (Record, EntryOf(1, Noon, genesis, first, network: salt)))))
            .ShouldBe(52002, "a network without its commitment");
        (await SessionAsync(database, Calls((Advance, AdvanceOf(1, genesis, first, Noon)), (Record, EntryOf(1, Noon, genesis, first, commitment: salt)))))
            .ShouldBe(52002, "a commitment without its network");

        // Rolled back, the head, the entry and the network leave nothing; committed, they stay.
        var whole = Calls((Lock, []), (Advance, AdvanceOf(1, genesis, first, Noon)), (Record, EntryOf(1, Noon, genesis, first, commitment: salt, network: salt)));
        (await SessionAsync(database, whole, commit: false)).ShouldBeNull();
        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("0|0|0");
        (await SessionAsync(database, whole)).ShouldBeNull();
        (await RowsAsync(database, "SELECT e.Seq, e.EntryHash, n.IpAddress, n.UserAgent FROM compl.AuditEntry AS e JOIN compl.AuditEntryNetwork AS n ON n.AuditEntryId = e.Id;"))
            .ShouldBe([$"1|{Convert.ToHexStringLower(first)}|7f000001|agent"]);
        (await SessionAsync(database, Calls((Record, EntryOf(1, Noon, genesis, first))), transaction: false))
            .ShouldBe(52002, "the entry of the head, outside a transaction");

        // Then the next one follows the head: the seq after it, its hash as the previous one and an instant that does not go back.
        (await SessionAsync(database, Calls((Advance, AdvanceOf(3, first, second, Noon))))).ShouldBe(52002, "a seq skipped");
        (await SessionAsync(database, Calls((Advance, AdvanceOf(2, other, second, Noon))))).ShouldBe(52002, "another previous hash");
        (await SessionAsync(database, Calls((Advance, AdvanceOf(2, first, second, Noon.AddMilliseconds(-10)))))).ShouldBe(52002, "an earlier instant");
        (await SessionAsync(database, Calls((Advance, AdvanceOf(1, genesis, second, Noon))))).ShouldBe(52002, "a second first entry");
        (await SessionAsync(database, Calls((Advance, AdvanceOf(2, first, second, Noon)), (Record, EntryOf(2, Noon, first, second))))).ShouldBeNull();
        (await RowsAsync(database, "SELECT LastSeq, LastEntryHash, UpdatedAtUtc FROM integ.AuditChainHead;"))
            .ShouldBe([$"2|{Convert.ToHexStringLower(second)}|2027-07-16 12:00:00"]);

        // A head the owner moved off the chain: the entry still links to the one it follows, so it is refused.
        await ExecuteAsync(database, $"UPDATE integ.AuditChainHead SET LastEntryHash = 0x{Convert.ToHexString(other)};");
        (await SessionAsync(database, Calls((Advance, AdvanceOf(3, other, first, Noon)), (Record, EntryOf(3, Noon, other, first)))))
            .ShouldBe(52002, "a previous hash that is not the one of the entry before");
        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("2|1|1");
    }

    [Fact]
    public async Task TST_119_k_with_the_tenant_and_the_context_of_A_nothing_of_the_audit_log_of_B_is_read_or_moved_even_without_row_level_security()
    {
        // The head of B exists. Called with the tenant and the context of A, the procedures read and move only the head of A: row-level security already
        // hides B, and with the policy off the filter of each procedure by @TenantId still does (defense in depth).
        await using var database = await DatabaseAsync();
        var (bHash, aHash) = (RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));
        (await SessionAsync(database, Calls((Advance, AdvanceOf(1, Genesis(TestDatabase.TenantB), bHash, Noon)), (Record, EntryOf(1, Noon, Genesis(TestDatabase.TenantB), bHash))),
            context: TestDatabase.TenantB, tenant: TestDatabase.TenantB)).ShouldBeNull();

        foreach (var rowLevelSecurity in new[] { true, false })
        {
            await PolicyAsync(database, rowLevelSecurity);
            try
            {
                var read = new List<string>();
                (await SessionAsync(database, Calls(read, (Lock, [])), commit: false)).ShouldBeNull();
                read.ShouldBeEmpty("A has no head yet");
                (await SessionAsync(database, Calls((Advance, AdvanceOf(2, bHash, aHash, Noon))))).ShouldBe(52002, "the head of B does not follow for A");
                (await SessionAsync(database, Calls((Record, EntryOf(1, Noon, Genesis(TestDatabase.TenantA), bHash))))).ShouldBe(52002, "the head of B is no head of A");
            }
            finally
            {
                await PolicyAsync(database, true);
            }
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("0|0|0");
        (await CountsAsync(database, TestDatabase.TenantB)).ShouldBe("1|0|1");
        (await RowsAsync(database, "SELECT LastSeq, LastEntryHash FROM integ.AuditChainHead;", TestDatabase.TenantB)).ShouldBe([$"1|{Convert.ToHexStringLower(bHash)}"]);
    }

    [Fact]
    public async Task TST_119_k_one_hundred_simultaneous_audited_operations_of_two_tenants_with_the_real_role_get_a_continuous_seq_and_both_audit_logs_verify()
    {
        // Read committed snapshot, as Azure SQL Database runs it: the lock of the head reads the row in force, not a version.
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true, readCommittedSnapshot: true);
        await using var services = RetentionReadsTests.RetentionHost(await RetentionReadsTests.LoginAsync(database), signed: true, services =>
            services.Replace(ServiceDescriptor.Singleton<IAuditActorAccessor>(new NetworkActor())));

        // 50 per tenant, all at once, each one in its own scope, connection and transaction, with no retry; the first of each tenant creates its head; half
        // with an IP. Every write of the audit log goes through the signed procedures: the login has no other access.
        using var start = new ManualResetEventSlim();
        var operations = Enumerable.Range(0, 100).Select(index => Task.Run(
            async () =>
            {
                start.Wait(Token);
                var tenant = index % 2 == 0 ? TestDatabase.TenantA : TestDatabase.TenantB;
                using var tenantScope = TenantScope.Begin(tenant);
                using var network = NetworkActor.Use(index % 4 < 2);
                await using var scope = services.CreateAsyncScope();
                var trail = scope.ServiceProvider.GetRequiredService<IAuditTrail>();
                return await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
                    async cancellationToken => Result.Success(await trail.RecordAsync(
                        new AuditRecord("PersonalDataProcessed", "RetentionRun", index.ToString(CultureInfo.InvariantCulture)), cancellationToken)),
                    Token);
            },
            Token)).ToList();
        start.Set();
        var recorded = await Task.WhenAll(operations);
        recorded.ShouldAllBe(static result => result.IsSuccess);

        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            var entries = await AuditLogRows.ReadEntriesAsync(database, tenant);
            entries.Select(static entry => entry.Seq).ShouldBe(Enumerable.Range(1, 50).Select(static seq => (long)seq));
            entries.Select(static entry => entry.OccurredAtUtc).ShouldBeInOrder(SortDirection.Ascending, "the instant grows with seq");
            var head = await AuditLogRows.ReadHeadAsync(database, tenant);
            head.LastSeq.ShouldBe(50);
            var verification = AuditChainVerifier.Verify(tenant.Value, entries.Select(AuditLogRows.Rebuild), head);
            verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
            verification.Count.ShouldBe(50);
            (await CountsAsync(database, tenant)).ShouldBe("50|25|1", "each entry with an IP has its network");
        }
    }

    // The genesis of jornada-audit/v1 for a tenant: SHA-256 of "jornada-audit/v1|genesis|<tenant in lower case>".
    private static byte[] Genesis(TenantId tenant) =>
        SHA256.HashData(Encoding.UTF8.GetBytes("jornada-audit/v1|genesis|" + tenant.Value.ToString("D", CultureInfo.InvariantCulture)));

    private static (string, object?)[] AdvanceOf(long seq, byte[]? previous, byte[]? hash, DateTime occurredAt) =>
        [("@Seq", seq), ("@PrevHash", Bin(previous)), ("@EntryHash", Bin(hash)), ("@OccurredAtUtc", occurredAt)];

    // An entry of the system for a run; with a network (its salt also stands for the address bytes 127.0.0.1) and its commitment when given.
    private static (string, object?)[] EntryOf(long seq, DateTime occurredAt, byte[]? previous, byte[]? hash, byte[]? commitment = null, byte[]? network = null) =>
    [
        ("@Seq", seq), ("@OccurredAtUtc", occurredAt), ("@ActorUserId", SqlGuid.Null), ("@ActorKind", "System"), ("@ActorRole", null), ("@SupportGrantId", SqlGuid.Null), ("@Action", "PersonalDataProcessed"), ("@EntityType", "RetentionRun"),
        ("@EntityId", seq.ToString(CultureInfo.InvariantCulture)), ("@ScopeJson", null), ("@ChangesJson", null), ("@Reason", null), ("@IpCommitment", Bin(commitment)),
        ("@PrevHash", Bin(previous)), ("@EntryHash", Bin(hash)), ("@IpAddress", Bin(network is null ? null : [127, 0, 0, 1])), ("@IpSalt", Bin(network)),
        ("@UserAgent", network is null ? null : "agent"), ("@RetainUntilUtc", network is null ? SqlDateTime.Null : occurredAt.AddYears(1)),
    ];

    // A binary parameter, typed also when null (a null without type goes as nvarchar, which SQL does not convert to binary).
    private static object Bin(byte[]? value) => value is null ? SqlBinary.Null : value;

    // The procedures given, one after the other; the rows each returns go to read, when given.
    private static Func<SqlConnection, SqlTransaction?, TenantId, Task> Calls(params (string Procedure, (string, object?)[] Parameters)[] calls) => Calls(null, calls);

    private static Func<SqlConnection, SqlTransaction?, TenantId, Task> Calls(List<string>? read, params (string Procedure, (string, object?)[] Parameters)[] calls) =>
        async (connection, transaction, tenant) =>
        {
            foreach (var (procedure, parameters) in calls)
            {
                await using var command = new SqlCommand(procedure, connection, transaction) { CommandType = CommandType.StoredProcedure };
                command.Parameters.AddWithValue("@TenantId", tenant.Value);
                foreach (var (name, value) in parameters)
                {
                    command.Parameters.AddWithValue(name, value ?? DBNull.Value);
                }

                await using var reader = await command.ExecuteReaderAsync(Token);
                while (await reader.ReadAsync(Token))
                {
                    read?.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(reader.GetValue)));
                }
            }
        };

    /// <summary>
    /// An operation of the member of the role, on a connection of its own (no pool: the impersonation ends with it): in the context given (A by default; none
    /// with <paramref name="noContext"/>), in a transaction (unless not), the calls for <paramref name="tenant"/> (A by default), and the commit or the rollback. Null when it succeeded,
    /// else the number of the error of SQL.
    /// </summary>
    private static async Task<int?> SessionAsync(
        TestDatabase database, Func<SqlConnection, SqlTransaction?, TenantId, Task> body, TenantId? context = null, bool transaction = true, bool commit = true,
        TenantId? tenant = null, bool noContext = false)
    {
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(database.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(Token);
        if (!noContext)
        {
            var scoped = context ?? TestDatabase.TenantA;
            await using var set = connection.CreateCommand();
            set.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";
            set.Parameters.AddWithValue("@tenant", scoped.Value);
            await set.ExecuteNonQueryAsync(Token);
        }

        await using var open = transaction ? (SqlTransaction)await connection.BeginTransactionAsync(Token) : null;
        try
        {
            await using (var impersonate = new SqlCommand($"EXECUTE AS USER = N'{RetentionUser}';", connection, open))
            {
                await impersonate.ExecuteNonQueryAsync(Token);
            }

            await body(connection, open, tenant ?? TestDatabase.TenantA);
            await using (var revert = new SqlCommand("REVERT;", connection, open))
            {
                await revert.ExecuteNonQueryAsync(Token);
            }

            if (open is not null)
            {
                await (commit ? open.CommitAsync(Token) : open.RollbackAsync(Token));
            }

            return null;
        }
        catch (SqlException exception)
        {
            return exception.Number;
        }
    }

    private static async Task PolicyAsync(TestDatabase database, bool on)
    {
        await using var connection = await database.OpenAsync();
        await AppendOnlyTests.ExecuteAsync(connection, $"ALTER SECURITY POLICY Security.TenantIsolation WITH (STATE = {(on ? "ON" : "OFF")});");
    }

    private static async Task ExecuteAsync(TestDatabase database, string statement)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await AppendOnlyTests.ExecuteAsync(connection, statement);
    }

    // The entries, networks and heads a tenant sees, joined by '|'.
    private static async Task<string> CountsAsync(TestDatabase database, TenantId tenant) => (await RowsAsync(
        database,
        "SELECT (SELECT COUNT(*) FROM compl.AuditEntry), (SELECT COUNT(*) FROM compl.AuditEntryNetwork), (SELECT COUNT(*) FROM integ.AuditChainHead);",
        tenant)).Single();

    // Each row of the tenant (A by default) as its columns joined by '|': lower-case hex for binary, invariant text for the rest.
    private static async Task<List<string>> RowsAsync(TestDatabase database, string query, TenantId? tenant = null)
    {
        await using var connection = await database.OpenAsync(tenant ?? TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => reader.GetValue(column) switch
            {
                byte[] bytes => Convert.ToHexStringLower(bytes),
                DateTime instant => instant.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                var value => Convert.ToString(value, CultureInfo.InvariantCulture),
            })));
        }

        return rows;
    }

    // Platform, Organization, the identity, Compliance and Integrity, signed by the migrator; and a member of the role without login, to impersonate.
    private async Task<TestDatabase> DatabaseAsync()
    {
        var database = await TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true);
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, RetentionUser, "jornada_retention_role");
        return database;
    }

    // The system, from an IP in the operations that ask for one (per async flow).
    private sealed class NetworkActor : IAuditActorAccessor
    {
        private static readonly AsyncLocal<bool> WithNetwork = new();

        public AuditActorContext Current => WithNetwork.Value
            ? new AuditActorContext("User", Guid.Parse("0199c000-0000-7000-8000-0000000004f4"), "TenantAdmin", null, IPAddress.Parse("203.0.113.7"), "agent")
            : AuditActorContext.System;

        public static IDisposable Use(bool network)
        {
            WithNetwork.Value = network;
            return new Reset();
        }

        private sealed class Reset : IDisposable
        {
            public void Dispose() => WithNetwork.Value = false;
        }
    }
}
