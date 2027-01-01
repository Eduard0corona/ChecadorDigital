using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Text;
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
using LedgerEntryTypes = Jornada.Modules.Integrity.Contracts.Ledger.LedgerEntryTypes;

namespace Jornada.IntegrationTests;

/// <summary>
/// The chain of each worker in <c>integ</c> (06 §10.3, 05 §5.5, BLK-F1-003) on real SQL Server 2022 with the migrator: <see cref="IIntegrityLedger"/>
/// inside the transaction of a command, the lock of the head under concurrency (TST-047), one entry per fact, append-only (TST-046) and the verifier over
/// what the database keeps (SEC-006).
/// </summary>
public sealed class LedgerTests(SqlServerFixture sql)
{
    private static readonly Guid Employer = Guid.Parse("0193c1c5-0e2b-7c4d-8a1f-2b3c4d5e6f70");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void The_types_the_port_admits_are_those_of_the_library_and_of_the_check_constraint_in_the_same_order()
    {
        // Integrity.Contracts cannot reference the library (rule 1), so it repeats the list of 05 §5.2; this keeps the two and the CHECK of 06 §10.3 equal.
        LedgerEntryTypes.V1.ShouldBe(Jornada.Verifier.LedgerEntryTypes.V1);
        LedgerEntryTypes.V1.ShouldBe(
        [
            "PunchRecorded", "PunchAttemptRecorded", "PunchStatusChanged", "PunchSignalAdded", "PunchAnnotationAdded", "CorrectionProposed",
            "CorrectionResponded", "CorrectionResolved", "TimesheetAcknowledged", "AgreementAccepted", "ConsentRecorded",
        ]);
    }

    [Fact]
    public async Task A_fact_is_chained_in_its_command_with_the_columns_its_bytes_say_and_the_receipt_of_its_entry()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        var clock = new FieldEncryptionTests.MutableClock(Instant.FromUtc(2027, 1, 15, 15, 2, 11) + Duration.FromTicks(4_829_999));
        await using var services = Services(database, clock);
        var employee = EmployeeId.From(Guid.CreateVersion7());
        var source = Guid.CreateVersion7();

        var first = await AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, source, new JsonObject { ["punchType"] = "ClockIn" }));
        clock.Now += Duration.FromSeconds(1);
        var second = await AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchSignalAdded, Guid.CreateVersion7(), new JsonObject { ["punchId"] = source.ToString() }));

        first.Seq.ShouldBe(1);
        first.AlreadyChained.ShouldBeFalse();
        first.RecordedAt.ShouldBe(Instant.FromUtc(2027, 1, 15, 15, 2, 11) + Duration.FromMilliseconds(482), "recordedAt is truncated to the millisecond, never rounded");
        first.Fingerprint.ShouldMatch("^[0-9A-HJKMNP-TV-Z]{8}$");
        first.Fingerprint.ShouldBe(LedgerV1.Fingerprint(first.EntryHash.Span));
        second.Seq.ShouldBe(2);

        var chain = await ReadChainAsync(database, employee.Value);
        chain.Entries.Count.ShouldBe(2);
        chain.Entries[0].EntryHash.ToArray().ShouldBe(first.EntryHash.ToArray());
        chain.Entries[0].PrevHash.ToArray().ShouldBe(LedgerV1.Genesis(TestDatabase.TenantA.Value, employee.Value), "the first entry follows the genesis");
        chain.GenesisHash.ShouldBe(LedgerV1.Genesis(TestDatabase.TenantA.Value, employee.Value));
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee.Value, chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        // The columns next to the bytes repeat what the bytes say: the daily anchor and the queries read the columns, the chain proves the bytes.
        var envelope = LedgerEntryV1.Parse(chain.Entries[0].CanonicalBytes);
        envelope.ShouldBe(new LedgerEntryV1(
            TestDatabase.TenantA.Value, Employer, employee.Value, 1, LedgerEntryTypes.PunchRecorded, source, "2027-01-15T15:02:11.482Z"));
        chain.Columns[0].ShouldBe((LedgerEntryTypes.PunchRecorded, source, Employer, new DateTime(2027, 1, 15, 15, 2, 11, 482)));
        Encoding.UTF8.GetString(chain.Entries[0].CanonicalBytes.Span).ShouldContain("""
            "body":{"punchType":"ClockIn"}
            """.Trim());
    }

    [Fact]
    public async Task The_same_fact_again_gives_back_its_entry_and_the_same_fact_with_another_worker_employer_or_body_is_refused()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        var employee = EmployeeId.From(Guid.CreateVersion7());
        var source = Guid.CreateVersion7();
        var fact = Fact(employee, LedgerEntryTypes.PunchRecorded, source, new JsonObject { ["punchType"] = "ClockIn", ["deviceSeq"] = 311 });

        var original = await AppendAsync(services, fact);
        var retry = await AppendAsync(services, fact with { Body = new JsonObject { ["deviceSeq"] = 311, ["punchType"] = "ClockIn" } });

        retry.AlreadyChained.ShouldBeTrue("the same body in another order of its members is the same fact");
        retry.Seq.ShouldBe(original.Seq);
        retry.EntryHash.ToArray().ShouldBe(original.EntryHash.ToArray());
        retry.Fingerprint.ShouldBe(original.Fingerprint);
        retry.RecordedAt.ShouldBe(original.RecordedAt);

        await Should.ThrowAsync<InvalidOperationException>(() => AppendAsync(services, fact with { Body = new JsonObject { ["punchType"] = "ClockOut" } }));
        await Should.ThrowAsync<InvalidOperationException>(() => AppendAsync(services, fact with { EmployerId = Guid.CreateVersion7() }));
        await Should.ThrowAsync<InvalidOperationException>(() => AppendAsync(services, fact with { Employee = EmployeeId.From(Guid.CreateVersion7()) }));

        // Another type with the same source is another fact (a status change of the same punch).
        (await AppendAsync(services, fact with { Type = LedgerEntryTypes.PunchStatusChanged })).Seq.ShouldBe(2);
        (await ReadChainAsync(database, employee.Value)).Entries.Count.ShouldBe(2);
    }

    [Fact]
    public async Task RF_AUT_001_the_heads_of_the_chains_are_the_cut_of_an_export_per_worker_without_the_workers_without_a_chain_or_of_another_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        var twice = EmployeeId.From(Guid.CreateVersion7());
        var once = EmployeeId.From(Guid.CreateVersion7());
        var none = EmployeeId.From(Guid.CreateVersion7());
        await AppendAsync(services, Fact(twice, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), new JsonObject { ["punchType"] = "ClockIn" }));
        var last = await AppendAsync(services, Fact(twice, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), new JsonObject { ["punchType"] = "ClockOut" }));
        var only = await AppendAsync(services, Fact(once, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), new JsonObject { ["punchType"] = "ClockIn" }));

        var heads = await HeadsAsync(services, TestDatabase.TenantA, [twice, once, none, twice]);

        heads.Keys.ShouldBe([twice, once], ignoreOrder: true, "a worker without a chain is not in the cut, and a repeated one is read once");
        heads[twice].LastSeq.ShouldBe(2);
        heads[twice].LastEntryHash.ToArray().ShouldBe(last.EntryHash.ToArray(), "the cut names the hash of the last entry, the one the chain verifies up to");
        heads[once].LastSeq.ShouldBe(1);
        heads[once].LastEntryHash.ToArray().ShouldBe(only.EntryHash.ToArray());
        var chain = await ReadChainAsync(database, twice.Value);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, twice.Value, chain.Entries, new ChainHeadDeclaration(heads[twice].LastSeq, heads[twice].LastEntryHash))
            .IsValid.ShouldBeTrue("the chain verifies up to the cut the export declares");
        (await HeadsAsync(services, TestDatabase.TenantA, [])).ShouldBeEmpty();
        (await HeadsAsync(services, TestDatabase.TenantB, [twice, once])).ShouldBeEmpty("another tenant does not see the chains (RLS)");
        await Should.ThrowAsync<ArgumentException>(() => HeadsAsync(
            services, TestDatabase.TenantA, [.. Enumerable.Range(0, IIntegrityLedger.MaxChainHeads + 1).Select(static _ => EmployeeId.From(Guid.CreateVersion7()))]));
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task The_entryHash_a_row_of_an_export_references_is_the_one_its_entry_stores_by_seq_without_the_seqs_the_chain_lacks_or_of_another_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        var employee = EmployeeId.From(Guid.CreateVersion7());
        List<LedgerReceipt> receipts = [];
        for (var n = 1; n <= 3; n++)
        {
            receipts.Add(await AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), new JsonObject { ["n"] = n })));
        }

        // Tenant B has a chain of a worker with the same id: its own entries, which tenant A never sees, nor B those of A.
        var other = await AppendAsync(
            services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), new JsonObject { ["n"] = 1 }), TestDatabase.TenantB);

        // BLK-F1-031 part 31c-1: by seq, a repeated one read once; a seq the chain does not have (0, 7) is not in the answer, and the caller decides
        // what that means (the generator of the export fails with EvidenceIntegrityException).
        var hashes = await EntryHashesAsync(services, TestDatabase.TenantA, employee, [3, 1, 7, 1, 0]);
        hashes.Keys.ShouldBe([1L, 3L], ignoreOrder: true);
        hashes[1].ToArray().ShouldBe(receipts[0].EntryHash.ToArray());
        hashes[3].ToArray().ShouldBe(receipts[2].EntryHash.ToArray());
        (await EntryHashesAsync(services, TestDatabase.TenantA, employee, [])).ShouldBeEmpty();
        var seen = await EntryHashesAsync(services, TestDatabase.TenantB, employee, [1, 2, 3]);
        seen.Keys.ShouldBe([1L], "another tenant sees only its own chain (RLS and the filter of the context)");
        seen[1].ToArray().ShouldBe(other.EntryHash.ToArray());
        seen[1].ToArray().ShouldNotBe(receipts[0].EntryHash.ToArray());
        (await EntryHashesAsync(services, TestDatabase.TenantB, EmployeeId.From(Guid.CreateVersion7()), [1])).ShouldBeEmpty();
        await Should.ThrowAsync<ArgumentException>(() => EntryHashesAsync(
            services, TestDatabase.TenantA, employee, [.. Enumerable.Range(1, IIntegrityLedger.MaxEntryHashes + 1).Select(static seq => (long)seq)]));

        // A repeated seq counts once (the contract; MINOR of the review of #363): 1000 distinct seqs, each one twice, are 2000 elements and one read; 1001
        // distinct seqs, each one twice, are still too many.
        var twice = await EntryHashesAsync(
            services, TestDatabase.TenantA, employee, [.. Enumerable.Range(1, IIntegrityLedger.MaxEntryHashes).SelectMany(static seq => new long[] { seq, seq })]);
        twice.Keys.ShouldBe([1L, 2L, 3L], ignoreOrder: true, "the seqs the chain has, each once");
        twice[1].ToArray().ShouldBe(receipts[0].EntryHash.ToArray());
        twice[2].ToArray().ShouldBe(receipts[1].EntryHash.ToArray());
        twice[3].ToArray().ShouldBe(receipts[2].EntryHash.ToArray());
        await Should.ThrowAsync<ArgumentException>(() => EntryHashesAsync(
            services,
            TestDatabase.TenantA,
            employee,
            [.. Enumerable.Range(1, IIntegrityLedger.MaxEntryHashes + 1).SelectMany(static seq => new long[] { seq, seq })]));

        // The DBA changes the bytes of the entry 2 and not its stored hash: the read gives the stored hash, never one recomputed from the bytes it holds now
        // (SUPUESTO 61 of the BLK-F1-031 note). The read of the ledger of a package compares the two and refuses it; a package that wrote it anyway breaks
        // at that entry in step 3 of jornada-verify.
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, $$"""
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                UPDATE integ.LedgerEntry
                SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"n":2}', '"n":9}') AS varbinary(4000))
                WHERE TenantId = @tenant AND EmployeeId = '{{employee.Value}}' AND Seq = 2;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                """)).ShouldBe(1);
        }

        var tampered = (await ReadChainAsync(database, employee.Value)).Entries[1];
        Encoding.UTF8.GetString(tampered.CanonicalBytes.Span).ShouldContain("\"n\":9}", Case.Sensitive, "control: the bytes changed");
        (await EntryHashesAsync(services, TestDatabase.TenantA, employee, [2]))[2].ToArray().ShouldBe(receipts[1].EntryHash.ToArray());
        LedgerV1.EntryHash(receipts[0].EntryHash.Span, tampered.CanonicalBytes.Span).ShouldNotBe(receipts[1].EntryHash.ToArray());
    }

    [Fact]
    public async Task An_entry_rolls_back_with_its_command_and_the_chain_goes_on_from_where_it_was()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        var employee = EmployeeId.From(Guid.CreateVersion7());

        var failed = await RunAsync(services, async (ledger, cancellationToken) =>
        {
            await ledger.AppendAsync(Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []), cancellationToken);
            return Error.Failure("TestRolledBack", "The command fails after chaining its fact.");
        });
        failed.IsFailure.ShouldBeTrue();
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM integ.ChainHead;")).ShouldBe(0, "the head created by the first fact rolled back with it");
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM integ.LedgerEntry;")).ShouldBe(0);
        }

        (await AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []))).Seq.ShouldBe(1);
        (await AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []))).Seq.ShouldBe(2);
        await Should.ThrowAsync<InvalidOperationException>(() => RunAsync(services, async (ledger, cancellationToken) =>
        {
            await ledger.AppendAsync(Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []), cancellationToken);
            throw new InvalidOperationException("The command throws after chaining its fact.");
        }));
        (await AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []))).Seq.ShouldBe(3);

        var chain = await ReadChainAsync(database, employee.Value);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee.Value, chain.Entries, chain.Head).ShouldSatisfyAllConditions(
            static verification => verification.IsValid.ShouldBeTrue(),
            static verification => verification.Count.ShouldBe(3));
    }

    [Fact]
    public async Task Outside_a_command_or_a_tenant_or_with_a_type_or_body_the_chain_does_not_admit_nothing_is_chained()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        var employee = EmployeeId.From(Guid.CreateVersion7());

        await using (var scope = services.CreateAsyncScope())
        {
            var ledger = scope.ServiceProvider.GetRequiredService<IIntegrityLedger>();
            await Should.ThrowAsync<InvalidOperationException>(
                () => ledger.AppendAsync(Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []), Cancellation));

            using var tenant = TenantScope.Begin(TestDatabase.TenantA);
            (await Should.ThrowAsync<InvalidOperationException>(
                () => ledger.AppendAsync(Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []), Cancellation))).Message.ShouldContain("transaction");
        }

        await Should.ThrowAsync<ArgumentException>(() => AppendAsync(services, Fact(employee, "PunchDeleted", Guid.CreateVersion7(), [])));
        await Should.ThrowAsync<ArgumentException>(() => AppendAsync(services, Fact(employee, "punchrecorded", Guid.CreateVersion7(), [])));
        await Should.ThrowAsync<ArgumentException>(() => AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.Empty, [])));
        await Should.ThrowAsync<ArgumentException>(() => AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), new JsonObject
        {
            ["commitment"] = new string('a', 4_000),
        })));
        (await Should.ThrowAsync<CanonicalJsonException>(() => AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), new JsonObject
        {
            ["distanceM"] = 0.5,
        })))).Error.ShouldBe(CanonicalJsonError.NotAnInteger);

        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM integ.LedgerEntry;")).ShouldBe(0);
    }

    [Fact]
    [Trait("TST", "TST-047")]
    public async Task TST_047_two_hundred_simultaneous_facts_of_one_worker_get_a_continuous_seq_without_forks_or_deadlocks_and_the_chain_verifies()
    {
        // Read committed snapshot, as Azure SQL Database runs it: the lock of the head (UPDLOCK) reads the row in force, not a version.
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, readCommittedSnapshot: true);
        await using var services = Services(database, clock: SystemClock.Instance);
        var employee = EmployeeId.From(Guid.CreateVersion7());

        // Two devices of the worker, 100 punches each, all at once; each one in its own scope, connection and transaction, with no retry.
        using var start = new ManualResetEventSlim();
        var appends = Enumerable.Range(0, 200).Select(index => Task.Run(
            async () =>
            {
                start.Wait(Cancellation);
                return await AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), new JsonObject
                {
                    ["deviceId"] = index % 2 == 0 ? "device-a" : "device-b",
                    ["deviceSeq"] = index / 2,
                }));
            },
            Cancellation)).ToList();
        start.Set();
        var receipts = await Task.WhenAll(appends);

        receipts.Select(static receipt => receipt.Seq).Order().ShouldBe(Enumerable.Range(1, 200).Select(static seq => (long)seq));
        receipts.ShouldAllBe(static receipt => !receipt.AlreadyChained);
        var chain = await ReadChainAsync(database, employee.Value);
        chain.Entries.Count.ShouldBe(200);
        chain.Head.LastSeq.ShouldBe(200);
        var verification = ChainVerifier.Verify(TestDatabase.TenantA.Value, employee.Value, chain.Entries, chain.Head);
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(200);
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task SEC_006_with_ten_thousand_entries_in_the_database_one_byte_changed_by_the_owner_breaks_the_chain_at_its_exact_seq()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database, clock: SystemClock.Instance);
        var employees = Enumerable.Range(0, 10).Select(static _ => EmployeeId.From(Guid.CreateVersion7())).ToList();

        // 10 workers with 1,000 facts each, chained at the same time: per worker, 10 commands of 100 facts, like batches of an offline sync. The first fact of
        // a worker locks the key of its head while it does not exist (HOLDLOCK), until its command ends: short commands keep the wait of the other new
        // workers short.
        // Diagnosis of the intermittent timeout of this seeding (#606): each batch is written to sec006.txt in JORNADA_SQL_LOG_DIR, through the allowlist
        // (batch: worker, batch, ordinal, start, end, duration; failure: also the phase and every error of the SqlException), and a read-only watcher looks
        // once at the waits and locks of this database when a batch passes 10 s. Only counters reach the output of the test (finding 5114994206 of the review
        // of #607). It only observes: the locks, the volume, the concurrency and the timeout are the same.
        var diagnosis = DiagnosticFile.InLogFolder("sec006.txt");
        diagnosis.Row("kind", "worker", "batch", "ordinal", "start", "end_or_n", "duration_ms", "phase", "number", "state", "class", "line", "frame", "frame_line");
        var failures = 0;
        var ordinals = 0;
        var watched = 0;
        var watchers = new ConcurrentBag<Task>();
        try
        {
            await Task.WhenAll(employees.Select((employee, worker) => Task.Run(
                async () =>
                {
                    for (var batch = 0; batch < 10; batch++)
                    {
                        var first = (batch * 100) + 1;
                        var ordinal = Interlocked.Increment(ref ordinals);
                        var current = first;
                        var started = SystemClock.Instance.GetCurrentInstant();
                        var elapsed = Stopwatch.StartNew();
                        using var done = new CancellationTokenSource();
                        watchers.Add(WatchSlowBatchAsync(diagnosis, database.ConnectionString, ordinal, () => Interlocked.Exchange(ref watched, 1) == 0, done.Token));
                        // The watcher of a batch that fails before 10 s is cancelled too, so it never photographs a batch that is not slow nor takes the
                        // single turn of watching (hallazgo 5115054772 de la revisión de #607).
                        try
                        {
                            try
                            {
                                var result = await RunAsync(services, async (ledger, cancellationToken) =>
                                {
                                    for (var n = first; n < first + 100; n++)
                                    {
                                        current = n;
                                        await ledger.AppendAsync(Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), new JsonObject { ["n"] = n }), cancellationToken);
                                    }

                                    return 100;
                                });
                                result.IsSuccess.ShouldBeTrue();
                            }
                            catch (Exception exception) when (LogSqlFailure(diagnosis, exception, [worker, batch, ordinal, started, current, elapsed.ElapsedMilliseconds], ref failures))
                            {
                            }
                        }
                        finally
                        {
                            await done.CancelAsync();
                        }

                        diagnosis.Row("batch", worker, batch, ordinal, started, SystemClock.Instance.GetCurrentInstant(), elapsed.ElapsedMilliseconds);
                    }
                },
                Cancellation)));
        }
        finally
        {
            await Task.WhenAll(watchers);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"SEC-006 diagnosis: {ordinals} batches, {failures} SQL failures, watcher {(watched == 1 ? "ran" : "not needed")}, file {(diagnosis.Path is null ? "off" : "sec006.txt")}");
        }

        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM integ.LedgerEntry;")).ShouldBe(10_000);
        }

        foreach (var employee in employees)
        {
            var chain = await ReadChainAsync(database, employee.Value);
            ChainVerifier.Verify(TestDatabase.TenantA.Value, employee.Value, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        }

        // The owner of the database (a DBA in an emergency) disables the protection and changes one byte of the body of the entry 613 of the seventh worker:
        // {"n":613} becomes {"n":614}. The bytes stay canonical; only the chain notices.
        var victim = employees[6];
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await AppendOnlyTests.ExecuteAsync(connection, """
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                UPDATE integ.LedgerEntry
                SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"n":613}', '"n":614}') AS varbinary(4000))
                WHERE TenantId = @tenant AND EmployeeId = @employee AND Seq = 613;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                """.Replace("@employee", $"'{victim.Value}'", StringComparison.Ordinal));
        }

        foreach (var employee in employees)
        {
            var chain = await ReadChainAsync(database, employee.Value);
            var verification = ChainVerifier.Verify(TestDatabase.TenantA.Value, employee.Value, chain.Entries, chain.Head);
            if (employee == victim)
            {
                verification.IsValid.ShouldBeFalse();
                verification.BrokenAtSeq.ShouldBe(613);
                verification.Break.ShouldBe(ChainBreak.EntryHashMismatch);
                verification.Count.ShouldBe(612);
            }
            else
            {
                verification.IsValid.ShouldBeTrue("one worker's broken chain never touches the chain of another");
            }
        }
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_an_entry_is_append_only_and_of_the_head_only_its_position_changes_for_the_application_and_its_genesis_never_for_the_owner()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        await AppendAsync(services, Fact(EmployeeId.From(Guid.CreateVersion7()), LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []));
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE integ.LedgerEntry SET EmployerId = TenantId;"))).Number
                .ShouldBe(229, "UPDATE of an entry is denied to the application");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM integ.LedgerEntry;"))).Number
                .ShouldBe(229, "DELETE of an entry is denied to the application");
            foreach (var frozen in new[] { "GenesisHash = LastEntryHash", "EmployeeId = TenantId" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE integ.ChainHead SET {frozen};"))).Number.ShouldBe(230, frozen);
            }

            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM integ.ChainHead;"))).Number
                .ShouldBe(229, "a head is never deleted (06 §7.3: it stays after the archive)");
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE integ.ChainHead SET LastSeq = LastSeq, UpdatedAtUtc = UpdatedAtUtc;"))
                .ShouldBe(1, "the application moves the head (a head moved back is a HeadMismatch for the verifier and its next append hits PK_LedgerEntry)");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE integ.LedgerEntry SET EmployerId = TenantId;"))).Number
            .ShouldBe(51000, "the trigger stops even the owner");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM integ.LedgerEntry;"))).Number.ShouldBe(51000);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE integ.ChainHead SET GenesisHash = LastEntryHash;"))).Number
            .ShouldBe(51001, "the genesis of a chain never changes, not even for the owner");

        // Row-level security: another tenant sees neither the head nor the entry.
        await using var other = await database.OpenAsync(TestDatabase.TenantB);
        (await ScalarAsync(other, "SELECT COUNT(*) FROM integ.ChainHead;")).ShouldBe(0);
        (await ScalarAsync(other, "SELECT COUNT(*) FROM integ.LedgerEntry;")).ShouldBe(0);
    }

    [Fact]
    public async Task The_same_fact_chained_at_the_same_time_in_the_chains_of_two_workers_gets_one_entry_and_the_second_is_refused_as_a_duplicate_fact()
    {
        // Read committed snapshot: the second command does not see the uncommitted entry of the first, so it reaches the unique index of the fact (2601).
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, readCommittedSnapshot: true);
        await using var services = Services(database, clock: SystemClock.Instance);
        var first = EmployeeId.From(Guid.CreateVersion7());
        var second = EmployeeId.From(Guid.CreateVersion7());

        // Both workers already have a head: the lock of one head never makes the other wait, so the two commands meet only at the index of the fact.
        await AppendAsync(services, Fact(first, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []));
        await AppendAsync(services, Fact(second, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []));
        var source = Guid.CreateVersion7();
        var chained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = Task.Run(
            () => RunAsync(services, async (ledger, cancellationToken) =>
            {
                await ledger.AppendAsync(Fact(first, LedgerEntryTypes.PunchRecorded, source, []), cancellationToken);
                chained.SetResult();
                await release.Task.WaitAsync(cancellationToken);
                return 1;
            }),
            Cancellation);
        await chained.Task.WaitAsync(Cancellation);
        var racer = Task.Run(
            () => RunAsync(services, async (ledger, cancellationToken) =>
            {
                await ledger.AppendAsync(Fact(second, LedgerEntryTypes.PunchRecorded, source, []), cancellationToken);
                return 1;
            }),
            Cancellation);

        await WaitUntilBlockedAsync(database, racer);
        release.SetResult();

        (await holder).IsSuccess.ShouldBeTrue();
        var refused = await Should.ThrowAsync<InvalidOperationException>(racer);
        refused.Message.ShouldContain("at the same time in the chain of another worker");
        refused.GetBaseException().ShouldBeOfType<SqlException>().Number.ShouldBe(2601, "the unique index of the fact, never a key of the chain");
        (await ReadChainAsync(database, first.Value)).Entries.Count.ShouldBe(2);
        var untouched = await ReadChainAsync(database, second.Value);
        untouched.Entries.Count.ShouldBe(1, "the entry of the refused command rolled back with it");
        untouched.Head.LastSeq.ShouldBe(1);
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task A_head_moved_back_outside_the_application_is_an_integrity_incident_and_not_a_duplicate_fact_and_nothing_is_chained()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true);
        await using var services = Services(database);
        var employee = EmployeeId.From(Guid.CreateVersion7());
        await AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []));
        await AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), []));

        // The owner moves the head back to its first entry (a restore of the head alone, or a tail about to be rewritten): its triggers allow the position.
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE integ.ChainHead
                SET LastSeq = 1, LastEntryHash = (SELECT EntryHash FROM integ.LedgerEntry WHERE EmployeeId = @employee AND Seq = 1)
                WHERE EmployeeId = @employee;
                """;
            command.Parameters.AddWithValue("@employee", employee.Value);
            (await command.ExecuteNonQueryAsync(Cancellation)).ShouldBe(1);
        }

        var incident = await Should.ThrowAsync<ChainHeadMismatchException>(() => AppendAsync(services, Fact(employee, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), [])));
        incident.GetBaseException().ShouldBeOfType<SqlException>().Number.ShouldBe(2627, "the primary key of the entries: the seq 2 is taken");
        incident.Message.ShouldNotContain(employee.Value.ToString(), Case.Insensitive);

        var chain = await ReadChainAsync(database, employee.Value);
        chain.Entries.Count.ShouldBe(2, "nothing was chained");
        chain.Head.LastSeq.ShouldBe(1, "the head stays where the owner left it, for the investigation");
        var verification = ChainVerifier.Verify(TestDatabase.TenantA.Value, employee.Value, chain.Entries, chain.Head);
        verification.IsValid.ShouldBeFalse("the verifier also sees a head behind its entries");
    }

    /// <summary>Waits until a request of this database waits on a lock: the insert of the second command, in the gap of the race.</summary>
    private static async Task WaitUntilBlockedAsync(TestDatabase database, Task racer)
    {
        await using var observer = await database.OpenAsync();
        await using var command = observer.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id <> 0 AND database_id = DB_ID();";
        for (var attempt = 0; attempt < 300; attempt++)
        {
            racer.IsCompleted.ShouldBeFalse("the second command ended before it reached the insert: it did not go through the race");
            if ((int)(await command.ExecuteScalarAsync(Cancellation))! > 0)
            {
                return;
            }

            await Task.Delay(50, Cancellation);
        }

        throw new TimeoutException("The second command never waited on the uncommitted entry of the first.");
    }

    private static LedgerFact Fact(EmployeeId employee, string type, Guid source, JsonObject body) => new(employee, Employer, type, source, body);

    /// <summary>Chains a fact in its own scope and command of tenant A (or of <paramref name="tenant"/>), as a handler does.</summary>
    private static async Task<LedgerReceipt> AppendAsync(ServiceProvider services, LedgerFact fact, TenantId? tenant = null)
    {
        LedgerReceipt? receipt = null;
        var result = await RunAsync(
            services,
            async (ledger, cancellationToken) =>
            {
                receipt = await ledger.AppendAsync(fact, cancellationToken);
                return 1;
            },
            tenant);
        result.IsSuccess.ShouldBeTrue();
        return receipt.ShouldNotBeNull();
    }

    private static async Task<IReadOnlyDictionary<EmployeeId, ChainCut>> HeadsAsync(ServiceProvider services, TenantId tenant, IReadOnlyCollection<EmployeeId> employees)
    {
        using var scope = TenantScope.Begin(tenant);
        await using var request = services.CreateAsyncScope();
        return await request.ServiceProvider.GetRequiredService<IIntegrityLedger>().GetChainHeadsAsync(employees, Cancellation);
    }

    private static async Task<IReadOnlyDictionary<long, ReadOnlyMemory<byte>>> EntryHashesAsync(
        ServiceProvider services, TenantId tenant, EmployeeId employee, IReadOnlyCollection<long> seqs)
    {
        using var scope = TenantScope.Begin(tenant);
        await using var request = services.CreateAsyncScope();
        return await request.ServiceProvider.GetRequiredService<IIntegrityLedger>().GetEntryHashesAsync(employee, seqs, Cancellation);
    }

    /// <summary>
    /// Writes to <paramref name="diagnosis"/> every error of the <see cref="SqlException"/> inside <paramref name="exception"/>, with the batch and its phase,
    /// and returns false (the exception goes on as it was): the lookup of the head throws the SqlException itself; SaveChanges (the insert of the head or the
    /// entry, a RangeI-N against a RangeS-U) wraps it in a DbUpdateException (finding 5114913923 of the review of #607).
    /// </summary>
    internal static bool LogSqlFailure(DiagnosticFile diagnosis, Exception exception, object?[] batch, ref int failures)
    {
        // Where in IntegrityLedger the failure came from, by the innermost frame of it in the trace (its method and line): the lookup of the head, the
        // FindAsync after the lock and the begin/commit of the unit of work are told apart (hallazgo 5116324536 de la revisión de #607).
        var (frame, frameLine) = LedgerFrame(exception);
        var save = false;
        for (Exception? inner = exception; inner is not null; inner = inner.InnerException)
        {
            save |= inner is Microsoft.EntityFrameworkCore.DbUpdateException;
            if (inner is SqlException sql)
            {
                Interlocked.Increment(ref failures);
                foreach (var error in sql.Errors.Cast<SqlError>())
                {
                    diagnosis.Row(["failure", .. batch, save ? "save" : frame is null ? "other" : "ledger", error.Number, error.State, error.Class, error.LineNumber,
                        frame, frameLine]);
                }

                return false;
            }
        }

        return false;
    }

    /// <summary>The method and line of the innermost frame of IntegrityLedger in the trace of <paramref name="exception"/>, if any (an async method
    /// shows as its state machine, whose name carries the method).</summary>
    internal static (string? Method, int? Line) LedgerFrame(Exception exception)
    {
        foreach (var frame in new System.Diagnostics.StackTrace(exception, fNeedFileInfo: true).GetFrames())
        {
            var type = frame.GetMethod()?.DeclaringType;
            if (type?.Name == "IntegrityLedger")
            {
                return (frame.GetMethod()!.Name, frame.GetFileLineNumber() is > 0 and var line ? line : null);
            }

            if (type?.DeclaringType?.Name == "IntegrityLedger" && type.Name.StartsWith('<') && type.Name.IndexOf('>', StringComparison.Ordinal) is > 1 and var end)
            {
                return (type.Name[1..end], frame.GetFileLineNumber() is > 0 and var line ? line : null);
            }
        }

        return (null, null);
    }

    /// <summary>
    /// If the batch has not ended after 10 s, and no other batch of the test was watched, reads once, with another connection, the requests, waiting tasks and
    /// locks of this database, the schedulers and the operators of the plan of the blocked queries, as an allowlist projection, and writes them to
    /// <paramref name="diagnosis"/>. Never throws.
    /// </summary>
    private static async Task WatchSlowBatchAsync(DiagnosticFile diagnosis, string connectionString, int ordinal, Func<bool> first, CancellationToken done)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), done);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!first())
        {
            return;
        }

        // Only numbers and identifiers, through the allowlist of SqlDiagnostics: never the text of a query, a parameter or a message.
        string[] queries =
        [
            """
            SELECT r.session_id, r.status, r.command, r.wait_type, r.wait_time, LEFT(r.wait_resource, CHARINDEX(':', r.wait_resource + ':') - 1) AS wait_resource_type,
                r.blocking_session_id, r.cpu_time, r.total_elapsed_time
            FROM sys.dm_exec_requests r WHERE r.database_id = DB_ID();
            """,
            """
            SELECT w.session_id, w.exec_context_id, w.wait_duration_ms, w.wait_type, w.blocking_session_id
            FROM sys.dm_os_waiting_tasks w JOIN sys.dm_exec_sessions s ON s.session_id = w.session_id WHERE s.database_id = DB_ID();
            """,
            """
            SELECT scheduler_id, current_tasks_count, runnable_tasks_count, active_workers_count, work_queue_count, pending_disk_io_count, load_factor
            FROM sys.dm_os_schedulers WHERE status = N'VISIBLE ONLINE';
            """,
            // Grouped, with its count: one row per lock would fill the 2 000 lines of sec006.txt with a batch of 100 facts per transaction and 10
            // workers (3 KEY X per fact); last, so a truncation never hides the schedulers (hallazgo 5115816472 de la revisión de #607).
            """
            SELECT l.request_session_id, l.resource_type, REPLACE(l.request_mode, '-', '_') AS request_mode, l.request_status, l.request_owner_type,
                OBJECT_NAME(p.object_id) AS object_name, i.name AS index_name, COUNT_BIG(*) AS locks
            FROM sys.dm_tran_locks l
            LEFT JOIN sys.partitions p ON p.hobt_id = l.resource_associated_entity_id
            LEFT JOIN sys.indexes i ON i.object_id = p.object_id AND i.index_id = p.index_id
            WHERE l.resource_database_id = DB_ID()
            GROUP BY l.request_session_id, l.resource_type, l.request_mode, l.request_status, l.request_owner_type, p.object_id, i.name
            ORDER BY l.request_session_id, locks DESC;
            """,
        ];
        diagnosis.Row("watch", ordinal);
        foreach (var query in queries)
        {
            diagnosis.Projected(await SqlDiagnostics.QueryAsync(connectionString, query, CancellationToken.None));
        }

        // The plan of the blocked lookups: its operators and the table and index each one reads (the XML stays in memory).
        try
        {
            var (_, plans, truncated) = await SqlDiagnostics.ReadAsync(
                connectionString,
                """
                SELECT r.session_id, CAST(p.query_plan AS nvarchar(max)) FROM sys.dm_exec_requests r CROSS APPLY sys.dm_exec_query_plan(r.plan_handle) p
                WHERE r.database_id = DB_ID() AND r.blocking_session_id <> 0 AND p.query_plan IS NOT NULL;
                """,
                CancellationToken.None,
                static plan => [.. SqlDiagnostics.PlanOperators(plan[0], (string)plan[1]!)],
                maxRows: 20);
            diagnosis.Projected(SqlDiagnostics.Table(
                ["session_id", "physical_op", "logical_op", "table", "index"], plans.SelectMany(static operators => operators.Cast<object?[]>()), truncated));
        }
#pragma warning disable CA1031 // A diagnosis that fails must not fail the test.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            diagnosis.Projected(SqlDiagnostics.Failure(exception));
        }
    }

    private static async Task<Result<int>> RunAsync(
        ServiceProvider services, Func<IIntegrityLedger, CancellationToken, Task<Result<int>>> command, TenantId? tenantId = null)
    {
        using var tenant = TenantScope.Begin(tenantId ?? TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        var ledger = scope.ServiceProvider.GetRequiredService<IIntegrityLedger>();
        return await scope.ServiceProvider.GetRequiredService<IUnitOfWork>()
            .ExecuteInTransactionAsync(cancellationToken => command(ledger, cancellationToken), Cancellation);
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

    private sealed class NoOneInScope : IEmployeeScopeFilter
    {
        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope) => static employee => false;

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) => ValueTask.FromResult(false);

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<EmployeeId>>([]);
    }

    internal sealed record StoredChain(
        IReadOnlyList<StoredLedgerEntry> Entries,
        IReadOnlyList<(string Type, Guid Source, Guid Employer, DateTime RecordedAt)> Columns,
        ChainHeadDeclaration Head,
        byte[] GenesisHash);

    /// <summary>The chain of a worker as the database keeps it, read with plain SQL through row-level security, in ascending seq.</summary>
    internal static async Task<StoredChain> ReadChainAsync(TestDatabase database, Guid employee)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var entries = new List<StoredLedgerEntry>();
        var columns = new List<(string, Guid, Guid, DateTime)>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT Seq, CanonicalBytes, PrevHash, EntryHash, EntryType, SourceId, EmployerId, RecordedAtUtc
                FROM integ.LedgerEntry WHERE EmployeeId = @employee ORDER BY Seq;
                """;
            command.Parameters.AddWithValue("@employee", employee);
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            while (await reader.ReadAsync(Cancellation))
            {
                entries.Add(new StoredLedgerEntry(reader.GetInt64(0), (byte[])reader[1], (byte[])reader[2], (byte[])reader[3]));
                columns.Add((reader.GetString(4), reader.GetGuid(5), reader.GetGuid(6), reader.GetDateTime(7)));
            }
        }

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT LastSeq, LastEntryHash, GenesisHash FROM integ.ChainHead WHERE EmployeeId = @employee;";
            command.Parameters.AddWithValue("@employee", employee);
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            (await reader.ReadAsync(Cancellation)).ShouldBeTrue("the head of the chain exists");
            return new StoredChain(entries, columns, new ChainHeadDeclaration(reader.GetInt64(0), (byte[])reader[1]), (byte[])reader[2]);
        }
    }

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Cancellation);
    }
}
