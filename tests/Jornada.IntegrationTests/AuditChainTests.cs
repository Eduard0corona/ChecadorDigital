using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using AuditActorKinds = Jornada.Modules.Integrity.Contracts.Ledger.AuditActorKinds;
using LedgerEntryTypes = Jornada.Modules.Integrity.Contracts.Ledger.LedgerEntryTypes;

namespace Jornada.IntegrationTests;

/// <summary>
/// The head of the audit log of each tenant in <c>integ</c> (06 ENT-AuditChainHead, 05 §5.2, BLK-F1-003 part 3c-2a) on real SQL Server 2022 with the
/// migrator: <see cref="IAuditChain"/> inside the transaction of a command, the lock of the head under concurrency, the receipt from which the row of
/// <c>compl.AuditEntry</c> rebuilds the canonical bytes of <c>jornada-audit/v1</c> (SEC-045), and the protection of the head (TST-046).
/// </summary>
public sealed class AuditChainTests(SqlServerFixture sql)
{
    private static readonly Guid Admin = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e01");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void The_kinds_of_actor_the_port_admits_are_those_of_the_library_and_of_06_in_the_same_order()
    {
        // Integrity.Contracts cannot reference the library (rule 1), so it repeats the four kinds of the [E] block of 06 §2; this keeps the two equal.
        AuditActorKinds.All.ShouldBe(Jornada.Verifier.AuditActorKinds.All);
        AuditActorKinds.All.ShouldBe(["User", "System", "Kiosk", "Support"]);
    }

    [Fact]
    [Trait("SEC", "SEC-045")]
    public async Task An_audit_entry_is_chained_in_its_command_and_the_values_of_its_receipt_rebuild_the_bytes_that_verify_against_the_head()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        var clock = new FieldEncryptionTests.MutableClock(Instant.FromUtc(2027, 1, 15, 15, 2, 11) + Duration.FromTicks(4_829_999));
        await using var services = Services(database, clock);
        var facts = new[]
        {
            Fact(new AuditActor(AuditActorKinds.User, Admin, "TenantAdmin", null), "RoleGranted", "RoleAssignment", Guid.CreateVersion7().ToString(),
                scope: new JsonObject { ["role"] = "Supervisor", ["area"] = "0193c1c6-0000-7000-8000-000000000001" }),
            Fact(new AuditActor(AuditActorKinds.User, Admin, "TenantAdmin", null), "GeofenceChanged", "WorkSite", Guid.CreateVersion7().ToString(),
                changes: [new JsonObject { ["field"] = "radiusM", ["before"] = 150, ["after"] = 200 }], reason: "Ajuste de la geocerca del centro"),
            Fact(new AuditActor(AuditActorKinds.Support, Guid.CreateVersion7(), null, Guid.CreateVersion7()), "SensitiveDataAccessed", "Employee",
                Guid.CreateVersion7().ToString(), ipCommitment: Enumerable.Range(0, 32).Select(static b => (byte)b).ToArray()),
            Fact(new AuditActor(AuditActorKinds.System, null, null, null), "PolicyChanged", "Policy", "Punch.offline_window_hours"),
        };

        var receipts = new List<AuditReceipt>();
        foreach (var fact in facts)
        {
            receipts.Add(await AppendAsync(services, TestDatabase.TenantA, fact));
            clock.Now += Duration.FromSeconds(1);
        }

        receipts.Select(static receipt => receipt.Seq).ShouldBe([1L, 2L, 3L, 4L]);
        receipts[0].OccurredAt.ShouldBe(
            Instant.FromUtc(2027, 1, 15, 15, 2, 11) + Duration.FromMilliseconds(482), "occurredAt is truncated to the millisecond, never rounded");
        receipts[0].PrevHash.ToArray().ShouldBe(AuditV1.Genesis(TestDatabase.TenantA.Value), "the first entry of a tenant follows its genesis");
        for (var i = 1; i < receipts.Count; i++)
        {
            receipts[i].PrevHash.ToArray().ShouldBe(receipts[i - 1].EntryHash.ToArray(), "each entry follows the one before it");
        }

        receipts[0].ScopeJson.ShouldBe("""{"area":"0193c1c6-0000-7000-8000-000000000001","role":"Supervisor"}""", "the scope in its canonical form");
        receipts[0].ChangesJson.ShouldBeNull();
        receipts[1].ScopeJson.ShouldBeNull();
        receipts[1].ChangesJson.ShouldBe("""[{"after":200,"before":150,"field":"radiusM"}]""");

        // The row of compl.AuditEntry keeps the columns and the two hashes, never the bytes (06): the bytes rebuilt from the receipt and the fact, as
        // Compliance will store them, verify against the head the database keeps.
        var entries = facts.Zip(receipts, (fact, receipt) => Rebuild(TestDatabase.TenantA, fact, receipt)).ToList();
        var head = await ReadHeadAsync(database, TestDatabase.TenantA);
        head.LastSeq.ShouldBe(4);
        var verification = AuditChainVerifier.Verify(TestDatabase.TenantA.Value, entries, head);
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(4);
        AuditEntryV1.Parse(entries[2].CanonicalBytes).IpCommitment.ShouldBe(Convert.ToHexStringLower(facts[2].IpCommitment.Span));
        AuditEntryV1.Parse(entries[3].CanonicalBytes).IpCommitment.ShouldBeNull("an empty commitment is none, and a null byte[] converts to an empty one");

        // An entry of the chain of A never verifies in the chain of B: the genesis names the tenant.
        AuditChainVerifier.Verify(TestDatabase.TenantB.Value, entries).IsValid.ShouldBeFalse();
    }

    [Fact]
    public async Task A_kiosk_is_an_actor_with_or_without_a_person_and_its_entries_verify_against_the_head()
    {
        // MINOR of #119: the four kinds of 06 §2 are admitted, not only the three the first test uses. SUPUESTO (note §5): a kiosk may name a person.
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        var facts = new[]
        {
            Fact(new AuditActor(AuditActorKinds.Kiosk, null, null, null), "KioskPaired", "Kiosk", Guid.CreateVersion7().ToString()),
            Fact(new AuditActor(AuditActorKinds.Kiosk, Guid.CreateVersion7(), "Employee", null), "PunchEditAttempted", "Punch", Guid.CreateVersion7().ToString()),
        };

        var receipts = new List<AuditReceipt>();
        foreach (var fact in facts)
        {
            receipts.Add(await AppendAsync(services, TestDatabase.TenantA, fact));
        }

        receipts.Select(static receipt => receipt.Seq).ShouldBe([1L, 2L]);
        var verification = AuditChainVerifier.Verify(
            TestDatabase.TenantA.Value, facts.Zip(receipts, (fact, receipt) => Rebuild(TestDatabase.TenantA, fact, receipt)), await ReadHeadAsync(database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_command_that_waited_for_the_head_seals_the_instant_it_got_the_head_at_never_an_earlier_one()
    {
        // MINOR of #119: the instant is read under the lock. B reads the clock before A releases the head and gets it after: an instant read before the
        // lock would give seq 2 an occurredAt earlier than that of seq 1.
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        var start = Instant.FromUtc(2027, 1, 15, 15, 0);
        var clock = new SignalingClock(start + Duration.FromMinutes(1));
        await using var services = Services(database, clock);
        var fact = Fact(new AuditActor(AuditActorKinds.User, Admin, "TenantAdmin", null), "EmployeeUpdated", "Employee", Guid.CreateVersion7().ToString());

        var first = new TaskCompletionSource<AuditReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = RunAsync(services, TestDatabase.TenantA, async (chain, _, cancellationToken) =>
        {
            first.SetResult(await chain.AppendAsync(fact, cancellationToken));
            await release.Task.WaitAsync(cancellationToken);
            return 1L;
        });
        var one = await first.Task.WaitAsync(Cancellation);

        // B reads an earlier instant (its check before the lock) and waits for the head, which A holds until it is released.
        clock.Now = start;
        var read = clock.SignalNextRead();
        var waiter = AppendAsync(services, TestDatabase.TenantA, fact);
        await read.WaitAsync(Cancellation);
        clock.Now = start + Duration.FromMinutes(2);
        release.SetResult();
        (await holder).IsSuccess.ShouldBeTrue();
        var two = await waiter;

        two.Seq.ShouldBe(2);
        one.OccurredAt.ShouldBe(start + Duration.FromMinutes(1));
        two.OccurredAt.ShouldBe(start + Duration.FromMinutes(2), "the instant read once B got the head, not the one it read before waiting");
    }

    [Fact]
    public async Task An_audit_entry_rolls_back_with_its_command_and_the_audit_log_goes_on_from_where_it_was()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        var fact = Fact(new AuditActor(AuditActorKinds.User, Admin, "TenantAdmin", null), "EmployeeUpdated", "Employee", Guid.CreateVersion7().ToString());

        var failed = await RunAsync(services, TestDatabase.TenantA, async (chain, _, cancellationToken) =>
        {
            await chain.AppendAsync(fact, cancellationToken);
            return Error.Failure("TestRolledBack", "The command fails after chaining its audit entry.");
        });
        failed.IsFailure.ShouldBeTrue();
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM integ.AuditChainHead;")).ShouldBe(0, "the head created by the first entry rolled back with it");
        }

        (await AppendAsync(services, TestDatabase.TenantA, fact)).Seq.ShouldBe(1);
        await Should.ThrowAsync<InvalidOperationException>(() => RunAsync(services, TestDatabase.TenantA, async (chain, _, cancellationToken) =>
        {
            await chain.AppendAsync(fact, cancellationToken);
            throw new InvalidOperationException("The command throws after chaining its audit entry.");
        }));
        (await AppendAsync(services, TestDatabase.TenantA, fact)).Seq.ShouldBe(2);
        (await ReadHeadAsync(database, TestDatabase.TenantA)).LastSeq.ShouldBe(2);
    }

    [Fact]
    public async Task A_command_chains_the_facts_of_its_workers_first_and_its_audit_entry_last_and_both_commit_or_roll_back_together()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        var employee = EmployeeId.From(Guid.CreateVersion7());
        var audited = Fact(new AuditActor(AuditActorKinds.User, Admin, "Supervisor", null), "PunchEditAttempted", "Punch", Guid.CreateVersion7().ToString());

        var done = await RunAsync(services, TestDatabase.TenantA, async (chain, ledger, cancellationToken) =>
        {
            await ledger.AppendAsync(new LedgerFact(employee, Guid.CreateVersion7(), LedgerEntryTypes.PunchAnnotationAdded, Guid.CreateVersion7(), []), cancellationToken);
            return (await chain.AppendAsync(audited, cancellationToken)).Seq;
        });
        done.Value.ShouldBe(1);

        var undone = await RunAsync(services, TestDatabase.TenantA, async (chain, ledger, cancellationToken) =>
        {
            await ledger.AppendAsync(new LedgerFact(employee, Guid.CreateVersion7(), LedgerEntryTypes.PunchAnnotationAdded, Guid.CreateVersion7(), []), cancellationToken);
            await chain.AppendAsync(audited, cancellationToken);
            return Error.Failure("TestRolledBack", "The command fails after chaining both.");
        });
        undone.IsFailure.ShouldBeTrue();

        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM integ.LedgerEntry;")).ShouldBe(1, "the fact of the failed command rolled back");
        (await ScalarAsync(connection, "SELECT LastSeq FROM integ.AuditChainHead;")).ShouldBe(1L, "and so did its audit entry");
    }

    [Fact]
    public async Task Outside_a_command_or_a_tenant_or_with_an_actor_or_entry_the_audit_log_does_not_admit_nothing_is_chained()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        var user = new AuditActor(AuditActorKinds.User, Admin, "TenantAdmin", null);
        var fact = Fact(user, "RoleGranted", "RoleAssignment", Guid.CreateVersion7().ToString());

        await using (var scope = services.CreateAsyncScope())
        {
            var chain = scope.ServiceProvider.GetRequiredService<IAuditChain>();
            (await Should.ThrowAsync<InvalidOperationException>(() => chain.AppendAsync(fact, Cancellation))).Message.ShouldContain("tenant");

            using var tenant = TenantScope.Begin(TestDatabase.TenantA);
            (await Should.ThrowAsync<InvalidOperationException>(() => chain.AppendAsync(fact, Cancellation))).Message.ShouldContain("transaction");
        }

        foreach (var actor in new[]
        {
            user with { Kind = "Robot" },
            user with { Kind = "user" },
            user with { SupportGrantId = Guid.CreateVersion7() },
            new AuditActor(AuditActorKinds.Support, Admin, null, null),
            user with { UserId = null },
            new AuditActor(AuditActorKinds.System, Admin, null, null),
            user with { UserId = Guid.Empty },
            user with { Role = "Tenant Admin" },
        })
        {
            await Should.ThrowAsync<ArgumentException>(() => AppendAsync(services, TestDatabase.TenantA, fact with { Actor = actor }), actor.ToString());
        }

        await Should.ThrowAsync<ArgumentException>(() => AppendAsync(services, TestDatabase.TenantA, fact with { Action = "Role Granted" }));
        await Should.ThrowAsync<ArgumentException>(() => AppendAsync(services, TestDatabase.TenantA, fact with { EntityId = "" }));
        await Should.ThrowAsync<ArgumentException>(() => AppendAsync(services, TestDatabase.TenantA, fact with { IpCommitment = new byte[16] }));
        (await Should.ThrowAsync<CanonicalJsonException>(() => AppendAsync(services, TestDatabase.TenantA, fact with
        {
            Changes = [new JsonObject { ["field"] = "radiusM", ["after"] = 0.5 }],
        }))).Error.ShouldBe(CanonicalJsonError.NotAnInteger);

        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM integ.AuditChainHead;")).ShouldBe(0, "nothing was chained, not even the head");
    }

    [Fact]
    public async Task One_hundred_simultaneous_audited_commands_of_two_tenants_get_a_continuous_seq_per_tenant_and_both_audit_logs_verify()
    {
        // Read committed snapshot, as Azure SQL Database runs it: the lock of the head (UPDLOCK) reads the row in force, not a version.
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, readCommittedSnapshot: true);
        await using var services = Services(database, clock: SystemClock.Instance);

        // 50 per tenant, all at once, each one in its own scope, connection and transaction, with no retry; the first of each tenant creates its head.
        using var start = new ManualResetEventSlim();
        var appends = Enumerable.Range(0, 100).Select(index => Task.Run(
            async () =>
            {
                start.Wait(Cancellation);
                var tenant = index % 2 == 0 ? TestDatabase.TenantA : TestDatabase.TenantB;
                var fact = Fact(new AuditActor(AuditActorKinds.User, Guid.CreateVersion7(), "TenantAdmin", null), "EmployeeUpdated", "Employee",
                    Guid.CreateVersion7().ToString(), changes: [new JsonObject { ["field"] = "Email", ["changed"] = true, ["digest"] = $"d{index}" }]);
                return (Tenant: tenant, Fact: fact, Receipt: await AppendAsync(services, tenant, fact));
            },
            Cancellation)).ToList();
        start.Set();
        var chained = await Task.WhenAll(appends);

        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            var own = chained.Where(item => item.Tenant == tenant).OrderBy(static item => item.Receipt.Seq).ToList();
            own.Select(static item => item.Receipt.Seq).ShouldBe(Enumerable.Range(1, 50).Select(static seq => (long)seq));
            var head = await ReadHeadAsync(database, tenant);
            head.LastSeq.ShouldBe(50);
            var verification = AuditChainVerifier.Verify(tenant.Value, own.Select(item => Rebuild(tenant, item.Fact, item.Receipt)), head);
            verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
            verification.Count.ShouldBe(50);
        }
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_of_the_head_of_an_audit_log_only_its_position_changes_for_the_application_and_its_tenant_never_for_the_owner()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        await AppendAsync(services, TestDatabase.TenantA, Fact(new AuditActor(AuditActorKinds.System, null, null, null), "PolicyChanged", "Policy", "Punch.offline_window_hours"));
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE integ.AuditChainHead SET TenantId = TenantId;"))).Number
                .ShouldBe(230, "the tenant of a head is not a column the application may update");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM integ.AuditChainHead;"))).Number
                .ShouldBe(229, "a head is never deleted (06 ENT-AuditEntry: the purge keeps the anchored head)");
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE integ.AuditChainHead SET LastSeq = LastSeq, LastEntryHash = LastEntryHash, UpdatedAtUtc = UpdatedAtUtc;"))
                .ShouldBe(1, "the application moves the head");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE integ.AuditChainHead SET TenantId = TenantId;"))).Number
            .ShouldBe(51001, "the tenant of a head never changes, not even for the owner");

        // Row-level security: another tenant does not see the head.
        await using var other = await database.OpenAsync(TestDatabase.TenantB);
        (await ScalarAsync(other, "SELECT COUNT(*) FROM integ.AuditChainHead;")).ShouldBe(0);
    }

    private static AuditFact Fact(
        AuditActor actor,
        string action,
        string entityType,
        string entityId,
        JsonObject? scope = null,
        JsonArray? changes = null,
        string? reason = null,
        byte[]? ipCommitment = null) =>
        new(actor, action, entityType, entityId, scope, changes, reason, ipCommitment);

    /// <summary>The entry as Compliance will keep it: the canonical bytes rebuilt from the columns (the fact and the receipt) with the library.</summary>
    private static StoredLedgerEntry Rebuild(TenantId tenant, AuditFact fact, AuditReceipt receipt)
    {
        var bytes = AuditEntryV1.Canonicalize(
            tenant.Value,
            receipt.Seq,
            receipt.OccurredAt.ToDateTimeOffset(),
            new AuditActorV1(fact.Actor.Kind, fact.Actor.UserId, fact.Actor.Role, fact.Actor.SupportGrantId),
            fact.Action,
            fact.EntityType,
            fact.EntityId,
            receipt.ScopeJson is null ? null : JsonNode.Parse(receipt.ScopeJson)!.AsObject(),
            receipt.ChangesJson is null ? null : JsonNode.Parse(receipt.ChangesJson)!.AsArray(),
            fact.Reason,
            fact.IpCommitment.IsEmpty ? null : fact.IpCommitment.ToArray());
        return new StoredLedgerEntry(receipt.Seq, bytes, receipt.PrevHash, receipt.EntryHash);
    }

    /// <summary>Chains an audit entry in its own scope and command of the tenant, as a handler does.</summary>
    private static async Task<AuditReceipt> AppendAsync(ServiceProvider services, TenantId tenant, AuditFact fact)
    {
        AuditReceipt? receipt = null;
        var result = await RunAsync(services, tenant, async (chain, _, cancellationToken) =>
        {
            receipt = await chain.AppendAsync(fact, cancellationToken);
            return 1L;
        });
        result.IsSuccess.ShouldBeTrue();
        return receipt.ShouldNotBeNull();
    }

    private static async Task<Result<long>> RunAsync(
        ServiceProvider services, TenantId tenant, Func<IAuditChain, IIntegrityLedger, CancellationToken, Task<Result<long>>> command)
    {
        using var scopeOfTenant = TenantScope.Begin(tenant);
        await using var scope = services.CreateAsyncScope();
        var chain = scope.ServiceProvider.GetRequiredService<IAuditChain>();
        var ledger = scope.ServiceProvider.GetRequiredService<IIntegrityLedger>();
        return await scope.ServiceProvider.GetRequiredService<IUnitOfWork>()
            .ExecuteInTransactionAsync(cancellationToken => command(chain, ledger, cancellationToken), Cancellation);
    }

    private static ServiceProvider Services(TestDatabase database, IClock? clock = null) => TestDatabase.BuildServices(database.ConnectionString, services =>
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddSingleton(clock ?? SystemClock.Instance);
        services.AddIntegrityModule();

        // The query of a chain asks Organization for the scope of the caller (05 §4.6); these tests only chain, so a scope that reaches no one.
        services.AddScoped<IEmployeeScopeFilter, NoOneInScope>();
    });

    /// <summary>A clock whose instant the test moves, and which says when it is read next (thread-safe: the commands run on other threads).</summary>
    private sealed class SignalingClock(Instant now) : IClock
    {
        private readonly Lock gate = new();
        private Instant now = now;
        private TaskCompletionSource? nextRead;

        public Instant Now
        {
            get
            {
                lock (gate)
                {
                    return now;
                }
            }

            set
            {
                lock (gate)
                {
                    now = value;
                }
            }
        }

        /// <summary>A task that completes on the next read of the clock.</summary>
        public Task SignalNextRead()
        {
            lock (gate)
            {
                nextRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return nextRead.Task;
            }
        }

        public Instant GetCurrentInstant()
        {
            TaskCompletionSource? signal;
            Instant value;
            lock (gate)
            {
                value = now;
                signal = nextRead;
                nextRead = null;
            }

            signal?.SetResult();
            return value;
        }
    }

    private sealed class NoOneInScope : IEmployeeScopeFilter
    {
        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope) => static employee => false;

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) => ValueTask.FromResult(false);

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<EmployeeId>>([]);
    }

    /// <summary>The head of the audit log of a tenant as the database keeps it, read with plain SQL through row-level security.</summary>
    private static async Task<ChainHeadDeclaration> ReadHeadAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT LastSeq, LastEntryHash FROM integ.AuditChainHead;";
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        (await reader.ReadAsync(Cancellation)).ShouldBeTrue("the head of the audit log exists");
        var head = new ChainHeadDeclaration(reader.GetInt64(0), (byte[])reader[1]);
        (await reader.ReadAsync(Cancellation)).ShouldBeFalse("one head per tenant");
        return head;
    }

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Cancellation);
    }
}
