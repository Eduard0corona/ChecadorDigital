using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The evidence of the package of an authority export (<see cref="IIntegrityEvidence"/>, BLK-F1-030 part 30c) on real SQL Server 2022 and a real Blob
/// service (Azurite): chains over several UTC days, some of them anchored by <c>AnchorDailyRootsJob</c>, and everything the contract gives checked with
/// <c>Jornada.Verifier</c> alone, as a third party would check the package: each proof with <see cref="ProofV1.Verify(ReadOnlyMemory{byte}, ReadOnlyMemory{byte})"/>
/// against the <c>anchor.json</c> given, each segment recomputed from the leaf of its base proof (or the genesis) up to the hash of the cut.
/// </summary>
/// <remarks>
/// The world of every test, tenant A, employers E1 and E2 (D<i>n</i> is 2027-03-01 plus <i>n</i> days):
/// <list type="bullet">
/// <item>Main: D0 [1, 2], D1 [3, 4], D2 none, D3 [5, 6], D4 [7], D5 [8, 9], D6 [10], D8 [11];</item>
/// <item>Idle: D0 [1];</item>
/// <item>Mover: D3 [1 under E1, 2 under E2];</item>
/// <item>Skewed: D3 [1, 3], D4 [2, 4] (entry 3 recorded on D3 after entry 2 on D4: a clock moved back);</item>
/// <item>tenant B: a worker with the id of Main, D3 [1].</item>
/// </list>
/// Anchored at D6 00:10: A from D0 to D5 and B from D3 to D5; D6 and later are not anchored.
/// </remarks>
public sealed class IntegrityEvidenceTests(SqlServerFixture sql, TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private static readonly Guid EmployerOne = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static readonly Guid EmployerTwo = Guid.Parse("0199c000-0000-7000-8000-0000000000e2");

    private static readonly EmployeeId Main = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-000000000001"));

    private static readonly EmployeeId Idle = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-000000000002"));

    private static readonly EmployeeId Mover = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-000000000003"));

    private static readonly EmployeeId Skewed = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-000000000004"));

    private static readonly DateOnly First = new(2027, 3, 1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("SEC", "SEC-009")]
    [Trait("TST", "TST-080")]
    public async Task The_evidence_of_a_period_verifies_with_the_verifier_alone_and_twice_it_gives_the_same_bytes()
    {
        var (world, chains) = await WorldAsync();

        // The period D2..D4 (D2 without entries), with Main's entry 11 (D8) referenced by a row of the package; the chains are given out of order.
        ChainEvidenceRequest[] requests =
        [
            Request(chains, Skewed, 4), Request(chains, Idle, 1), Request(chains, Main, 11, 11), Request(chains, Mover, 2),
        ];
        var package = await EvidenceAsync(world, TestDatabase.TenantA, 2, 4, requests);
        package.Chains.Select(static chain => chain.Employee).ShouldBe([Main, Idle, Mover, Skewed], "the order of the manifest");

        // Main: the period from the first entry of D3, based on the leaf of D1; entry 11 brings D8, whose entry before (10, of D6) is not anchored, so
        // the segment takes D6 and is based on the leaf of D5. D6 and D8 carry no proof.
        var main = package.Chains[0];
        main.Segments.ShouldBe([Segment(5, 7, 1), Segment(10, 11, 5)]);
        main.ProvenDays.ShouldBe([Proven(1, 4), Proven(3, 6), Proven(4, 7), Proven(5, 9)]);
        main.UnprovenDays.ShouldBe([L(6), L(8)]);

        // Idle has no entry in these days: nothing of its chain.
        package.Chains[1].Segments.ShouldBeEmpty();
        package.Chains[1].ProvenDays.ShouldBeEmpty();
        package.Ledgers[Idle].ShouldBeEmpty();

        // Mover changed employer on D3: its leaf is the last entry of the day, under the second employer (ADR-IMP-010 point 3).
        package.Chains[2].Segments.ShouldBe([Segment(1, 2, null)]);
        package.Chains[2].ProvenDays.ShouldBe([Proven(3, 2)]);
        ProofV1.Parse(package.Proofs.Single(proof => proof.Employee == Mover).CanonicalBytes).Employer.ShouldBe(EmployerTwo);

        // Skewed: D4 starts at entry 2, whose entry before (1) is not the leaf of D3 (3), so the segment takes D3 and starts at the genesis.
        package.Chains[3].Segments.ShouldBe([Segment(1, 4, null)]);
        package.Chains[3].ProvenDays.ShouldBe([Proven(3, 3), Proven(4, 4)]);

        // The anchors run from the first base day (D1) to the last anchored day (D5), D2 included.
        var anchors = package.Anchors.ShouldNotBeNull();
        (anchors.From, anchors.To).ShouldBe((L(1), L(5)));
        package.Proofs.Select(static proof => (proof.Date, proof.Employee)).ShouldBe(
            [(L(1), Main), (L(3), Main), (L(3), Mover), (L(3), Skewed), (L(4), Main), (L(4), Skewed), (L(5), Main)], "by day and then by worker");

        VerifyWithTheVerifierAlone(TestDatabase.TenantA, package);

        // TST-080: the same cut, days and references give the same bytes.
        Render(await EvidenceAsync(world, TestDatabase.TenantA, 2, 4, requests)).ShouldBe(Render(package));
    }

    [Fact]
    [Trait("SEC", "SEC-009")]
    public async Task A_segment_starts_at_the_genesis_stops_at_the_cut_and_the_days_after_the_last_anchor_carry_no_proof()
    {
        var (world, chains) = await WorldAsync();

        // The first days of the chain: one segment from the genesis, and the anchors from the first anchored day (chained to the genesis of the tenant).
        var genesis = await EvidenceAsync(world, TestDatabase.TenantA, 0, 1, Request(chains, Main, 11));
        genesis.Chains.ShouldHaveSingleItem().Segments.ShouldBe([Segment(1, 4, null)]);
        genesis.Chains[0].ProvenDays.ShouldBe([Proven(0, 2), Proven(1, 4)]);
        (genesis.Anchors.ShouldNotBeNull().From, genesis.Anchors.To).ShouldBe((L(0), L(1)));
        VerifyWithTheVerifierAlone(TestDatabase.TenantA, genesis);

        // A cut at entry 8, the first of D5: nothing after it, and D5, whose leaf (9) is after the cut, has no proof; the segment ends at the cut hash.
        var cut = await EvidenceAsync(world, TestDatabase.TenantA, 4, 5, Request(chains, Main, 8));
        cut.Chains.ShouldHaveSingleItem().Segments.ShouldBe([Segment(7, 8, 3)]);
        cut.Chains[0].ProvenDays.ShouldBe([Proven(3, 6), Proven(4, 7)]);
        cut.Chains[0].UnprovenDays.ShouldBe([L(5)]);
        PackageV1.ParseLedgerLines(cut.Ledgers[Main]).Count.ShouldBe(2);
        (cut.Anchors.ShouldNotBeNull().From, cut.Anchors.To).ShouldBe((L(3), L(5)));
        VerifyWithTheVerifierAlone(TestDatabase.TenantA, cut);

        // The tail D5..D9 after the last anchored day: its entries go in, linked to the leaf of D4 and to the cut, without a proof of their own.
        var tail = await EvidenceAsync(world, TestDatabase.TenantA, 5, 9, Request(chains, Main, 11));
        tail.Chains.ShouldHaveSingleItem().Segments.ShouldBe([Segment(8, 11, 4)]);
        tail.Chains[0].ProvenDays.ShouldBe([Proven(4, 7), Proven(5, 9)]);
        tail.Chains[0].UnprovenDays.ShouldBe([L(6), L(8)]);
        (tail.Anchors.ShouldNotBeNull().From, tail.Anchors.To).ShouldBe((L(4), L(5)));
        VerifyWithTheVerifierAlone(TestDatabase.TenantA, tail);

        // Days without entries: no segment, and their anchors still go in while they are anchored; none at all once no day of the package is.
        var quiet = await EvidenceAsync(world, TestDatabase.TenantA, 2, 3, Request(chains, Idle, 1));
        quiet.Chains.ShouldHaveSingleItem().Segments.ShouldBeEmpty();
        quiet.Proofs.ShouldBeEmpty();
        quiet.Anchors.ShouldNotBeNull().Days.Select(static day => day.Date).ShouldBe([L(2), L(3)]);
        VerifyWithTheVerifierAlone(TestDatabase.TenantA, quiet);
        var later = await EvidenceAsync(world, TestDatabase.TenantA, 9, 10, Request(chains, Main, 11));
        later.Chains.ShouldHaveSingleItem().Segments.ShouldBeEmpty();
        later.Anchors.ShouldBeNull();
    }

    [Fact]
    [Trait("SEC", "SEC-009")]
    public async Task Each_tenant_gives_only_its_own_chain_proofs_and_anchors()
    {
        var (world, chains) = await WorldAsync();

        // B has a worker with the id of Main of A, recorded on D3, and its own anchors: only row-level security and the filter of EF keep A out.
        var inB = await EvidenceAsync(world, TestDatabase.TenantB, 2, 4, RequestIn(chains, TestDatabase.TenantB, Main, 1));
        inB.Chains.ShouldHaveSingleItem().Segments.ShouldBe([Segment(1, 1, null)]);
        inB.Chains[0].ProvenDays.ShouldBe([Proven(3, 1)]);
        var anchorsOfB = inB.Anchors.ShouldNotBeNull();
        (anchorsOfB.From, anchorsOfB.To).ShouldBe((L(3), L(4)), "B is anchored from D3");
        VerifyWithTheVerifierAlone(TestDatabase.TenantB, inB);

        var inA = await EvidenceAsync(world, TestDatabase.TenantA, 3, 3, Request(chains, Main, 11));
        VerifyWithTheVerifierAlone(TestDatabase.TenantA, inA);
        var anchorOfA = inA.Anchors.ShouldNotBeNull().Days.Single(day => day.Date == L(3)).CanonicalBytes;
        anchorsOfB.Days[0].CanonicalBytes.ToArray().ShouldNotBe(anchorOfA.ToArray());
        ProofV1.Verify(inB.Proofs.ShouldHaveSingleItem().CanonicalBytes, anchorOfA).IsValid.ShouldBeFalse("a proof of B never verifies against an anchor of A");

        // Asked in B with the cut of A, an entry of A is an entry B does not have: an integrity failure, never the bytes of A.
        var missing = await Should.ThrowAsync<EvidenceIntegrityException>(() => EvidenceAsync(world, TestDatabase.TenantB, 2, 4, Request(chains, Main, 11, 11)));
        missing.Seq.ShouldBe(11);
        missing.Message.ShouldNotContain(Main.Value.ToString());

        // Outside a tenant scope nothing is read.
        await using var scope = world.Database.Services.CreateAsyncScope();
        await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IIntegrityEvidence>()
            .GetChainsAsync(new EvidenceDays(L(2), L(4)), [Request(chains, Main, 11)], Token));
    }

    [Fact]
    [Trait("SEC", "SEC-007")]
    public async Task An_anchor_json_in_WORM_that_is_not_the_one_SQL_indexes_or_a_ledger_that_no_longer_gives_an_anchored_root_stops_the_evidence()
    {
        var (world, chains) = await WorldAsync();

        // D3 of A replaced in the container (Azurite has no immutability) by the document of D4: its SHA-256 is not the AnchorSha256 of its row.
        var d4 = await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, D(4)));
        await world.Container.GetBlobClient(Name(TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, D(3))))
            .UploadAsync(BinaryData.FromBytes(d4), overwrite: true, Token);
        var replaced = await Should.ThrowAsync<EvidenceIntegrityException>(() => EvidenceAsync(world, TestDatabase.TenantA, 2, 4, Request(chains, Main, 11)));
        replaced.Day.ShouldBe(L(3));

        // D5 missing from the container: the anchors of the tail are read once each, and the missing one stops them.
        await world.Container.GetBlobClient(Name(TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, D(5)))).DeleteAsync(cancellationToken: Token);
        var deleted = await Should.ThrowAsync<EvidenceIntegrityException>(() => EvidenceAsync(world, TestDatabase.TenantA, 5, 9, Request(chains, Main, 11)));
        deleted.Day.ShouldBe(L(5));

        // An entry recorded on D1 after D1 was anchored (a clock moved back): the tree of the first employer that day no longer gives its anchored root, so
        // its proofs stop; the proof of D0 was already given.
        world.Clock.Now = At(D(1), 12, 0);
        await AppendAsync(world, TestDatabase.TenantA, Idle, EmployerOne, "ClockOut");
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = world.Database.Services.CreateAsyncScope();
            var evidence = scope.ServiceProvider.GetRequiredService<IIntegrityEvidence>();
            var plan = await evidence.GetChainsAsync(new EvidenceDays(L(0), L(1)), [Request(chains, Main, 11)], Token);
            plan.ShouldHaveSingleItem().ProvenDays.ShouldBe([Proven(0, 2), Proven(1, 4)]);
            List<EvidenceProof> given = [];
            var stale = await Should.ThrowAsync<EvidenceIntegrityException>(async () =>
            {
                await foreach (var proof in evidence.ReadProofsAsync(plan, Token))
                {
                    given.Add(proof);
                }
            });
            stale.Day.ShouldBe(L(1));
            given.Select(static proof => proof.Date).ShouldBe([L(0)]);
        }
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task A_cut_whose_hash_is_not_the_one_of_its_entry_stops_the_ledger_without_naming_the_worker_in_the_message()
    {
        var (world, chains) = await WorldAsync();

        // The head the export read says entry 7 of Main has the hash of entry 6: the segment 5..7 verifies line by line, but it does not end at the cut.
        var wrong = new ChainEvidenceRequest(Main, new ChainCut(7, chains[(TestDatabase.TenantA, Main)][5].EntryHash), []);
        var exception = await Should.ThrowAsync<EvidenceIntegrityException>(() => EvidenceAsync(world, TestDatabase.TenantA, 2, 4, wrong));
        exception.Employee.ShouldBe(Main);
        exception.Seq.ShouldBe(7);
        exception.Day.ShouldBeNull();
        exception.Message.ShouldNotContain(Main.Value.ToString());

        // The right head gives the same segment.
        var right = await EvidenceAsync(world, TestDatabase.TenantA, 2, 4, Request(chains, Main, 7));
        right.Chains.ShouldHaveSingleItem().Segments.ShouldBe([Segment(5, 7, 1)]);
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task A_stored_entry_that_no_longer_chains_stops_the_ledger_without_naming_the_worker_in_the_message()
    {
        var (world, chains) = await WorldAsync();

        // Entry 6 of Main (D3, 17:00) rewritten by the owner of the database, the append-only trigger disabled for the statement: its bytes no longer give
        // its EntryHash, so ChainVerifier stops the page at it (the DENY UPDATE of the application role is not weakened).
        await using (var connection = await world.Database.OpenAsync(TestDatabase.TenantA))
        {
            var changed = await AppendOnlyTests.ExecuteAsync(connection, $"""
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                UPDATE integ.LedgerEntry
                SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"ClockOut"', '"ClockOff"') AS varbinary(4000))
                WHERE TenantId = @tenant AND EmployeeId = '{Main.Value}' AND Seq = 6;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                """);
            changed.ShouldBe(1);
        }

        var exception = await Should.ThrowAsync<EvidenceIntegrityException>(() => EvidenceAsync(world, TestDatabase.TenantA, 2, 4, Request(chains, Main, 7)));
        exception.Employee.ShouldBe(Main);
        exception.Seq.ShouldBe(6);
        exception.Day.ShouldBeNull();
        exception.Message.ShouldNotContain(Main.Value.ToString());

        // A segment that does not reach entry 6 still verifies: the failure is the entry, not the chain as a whole.
        var before = await EvidenceAsync(world, TestDatabase.TenantA, 0, 1, Request(chains, Main, 4));
        before.Chains.ShouldHaveSingleItem().Segments.ShouldBe([Segment(1, 4, null)]);
        VerifyWithTheVerifierAlone(TestDatabase.TenantA, before);
    }

    // Builds the world of the remarks and returns the receipts of each chain (index i is seq i + 1), with those of B under the key (B, Main).
    private async Task<(AnchorWorld World, Dictionary<(TenantId, EmployeeId), List<LedgerReceipt>> Chains)> WorldAsync()
    {
        var world = await AnchorWorld.CreateAsync(sql, azurite, At(First, 0, 0));
        var chains = new Dictionary<(TenantId, EmployeeId), List<LedgerReceipt>>();
        async Task AppendAtAsync(TenantId tenant, EmployeeId employee, Guid employer, int day, int hour)
        {
            world.Clock.Now = At(D(day), hour, 0);
            var receipt = await AppendAsync(world, tenant, employee, employer, hour < 12 ? "ClockIn" : "ClockOut");
            if (!chains.TryGetValue((tenant, employee), out var list))
            {
                chains[(tenant, employee)] = list = [];
            }

            receipt.Seq.ShouldBe(list.Count + 1);
            list.Add(receipt);
        }

        var a = TestDatabase.TenantA;
        await AppendAtAsync(a, Main, EmployerOne, 0, 8);
        await AppendAtAsync(a, Idle, EmployerOne, 0, 9);
        await AppendAtAsync(a, Main, EmployerOne, 0, 17);
        await AppendAtAsync(a, Main, EmployerOne, 1, 8);
        await AppendAtAsync(a, Main, EmployerOne, 1, 17);
        await AppendAtAsync(a, Main, EmployerOne, 3, 8);
        await AppendAtAsync(a, Mover, EmployerOne, 3, 9);
        await AppendAtAsync(a, Skewed, EmployerTwo, 3, 10);
        await AppendAtAsync(TestDatabase.TenantB, Main, EmployerOne, 3, 12);
        await AppendAtAsync(a, Mover, EmployerTwo, 3, 15);
        await AppendAtAsync(a, Main, EmployerOne, 3, 17);
        await AppendAtAsync(a, Main, EmployerOne, 4, 8);
        await AppendAtAsync(a, Skewed, EmployerTwo, 4, 10);
        await AppendAtAsync(a, Skewed, EmployerTwo, 3, 20);
        await AppendAtAsync(a, Skewed, EmployerTwo, 4, 12);
        await AppendAtAsync(a, Main, EmployerOne, 5, 8);
        await AppendAtAsync(a, Main, EmployerOne, 5, 17);

        world.Clock.Now = At(D(6), 0, 10);
        (await AnchorAsync(world, a)).ShouldBe(6, "D0..D5");
        (await AnchorAsync(world, TestDatabase.TenantB)).ShouldBe(3, "D3..D5");

        await AppendAtAsync(a, Main, EmployerOne, 6, 8);
        await AppendAtAsync(a, Main, EmployerOne, 8, 8);
        world.Clock.Now = At(D(8), 18, 0);
        return (world, chains);
    }

    // The four calls of an export, in its order, in the scope of the tenant; the ledger of each chain as the bytes of its ledger/{employeeId}.jsonl.
    private static async Task<Package> EvidenceAsync(AnchorWorld world, TenantId tenant, int from, int to, params ChainEvidenceRequest[] requests)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Database.Services.CreateAsyncScope();
        var evidence = scope.ServiceProvider.GetRequiredService<IIntegrityEvidence>();
        var days = new EvidenceDays(L(from), L(to));
        var chains = await evidence.GetChainsAsync(days, requests, Token);
        var ledgers = new Dictionary<EmployeeId, byte[]>();
        foreach (var chain in chains)
        {
            List<ReadOnlyMemory<byte>> lines = [];
            await foreach (var line in evidence.ReadLedgerAsync(chain, Token))
            {
                lines.Add(line);
            }

            ledgers[chain.Employee] = PackageV1.LedgerLines(lines);
        }

        List<EvidenceProof> proofs = [];
        await foreach (var proof in evidence.ReadProofsAsync(chains, Token))
        {
            proofs.Add(proof);
        }

        return new Package(chains, ledgers, proofs, await evidence.GetAnchorsAsync(days, chains, Token));
    }

    /// <summary>
    /// What a third party checks with nothing but the verifier and the files: the anchors chain day after day, each proof proves its leaf in the anchor of
    /// its day, and each segment, recomputed line by line from the leaf of its base proof (or the genesis), is of the tenant and the worker, gives the
    /// leaf of each proven day it holds and, when it ends at the cut, the hash of the cut.
    /// </summary>
    private static void VerifyWithTheVerifierAlone(TenantId tenant, Package package)
    {
        var anchors = new Dictionary<DateOnly, ReadOnlyMemory<byte>>();
        if (package.Anchors is { } range)
        {
            range.Days.Select(static day => day.Date).ShouldBe(Enumerable.Range(0, Period.Between(range.From, range.To, PeriodUnits.Days).Days + 1).Select(range.From.PlusDays));
            ReadOnlyMemory<byte>? before = null;
            foreach (var day in range.Days)
            {
                var document = AnchorDocumentV1.Parse(day.CanonicalBytes);
                (document.Tenant, document.Date).ShouldBe((tenant.Value, day.Date.ToDateOnly()));
                if (before is { } previous)
                {
                    document.PrevAnchorSha256.ToArray().ShouldBe(AnchorDocumentV1.Sha256(previous.Span), "each anchor.json is chained to the one before");
                }

                before = day.CanonicalBytes;
                anchors[day.Date.ToDateOnly()] = day.CanonicalBytes;
            }
        }

        var proofs = new Dictionary<(DateOnly Date, Guid Employee), ProofV1>();
        foreach (var proof in package.Proofs)
        {
            anchors.ShouldContainKey(proof.Date.ToDateOnly(), "the anchor of every proof is in the package");
            ProofV1.Verify(proof.CanonicalBytes, anchors[proof.Date.ToDateOnly()]).Break.ShouldBeNull();
            var parsed = ProofV1.Parse(proof.CanonicalBytes);
            (parsed.Tenant, parsed.Date, parsed.Leaf.Employee).ShouldBe((tenant.Value, proof.Date.ToDateOnly(), proof.Employee.Value));
            proofs.Add((parsed.Date, parsed.Leaf.Employee), parsed);
        }

        package.Proofs.Count.ShouldBe(package.Chains.Sum(static chain => chain.ProvenDays.Count), "one proof per proven day");
        foreach (var chain in package.Chains)
        {
            var employee = chain.Employee.Value;
            var file = package.Ledgers[chain.Employee];
            IReadOnlyList<ReadOnlyMemory<byte>> lines = file.Length == 0 ? [] : PackageV1.ParseLedgerLines(file);
            var hashes = new Dictionary<long, byte[]>();
            var next = 0;
            foreach (var segment in chain.Segments)
            {
                byte[] previous;
                if (segment.BaseDate is { } baseDate)
                {
                    var leaf = proofs[(baseDate.ToDateOnly(), employee)].Leaf;
                    leaf.Seq.ShouldBe(segment.FromSeq - 1, "the base is the leaf of its day");
                    previous = leaf.EntryHash.ToArray();
                }
                else
                {
                    segment.FromSeq.ShouldBe(1);
                    previous = LedgerV1.Genesis(tenant.Value, employee);
                }

                for (var seq = segment.FromSeq; seq <= segment.ToSeq; seq++)
                {
                    var line = lines[next++];
                    var entry = LedgerEntryV1.Parse(line);
                    (entry.Tenant, entry.Employee, entry.Seq).ShouldBe((tenant.Value, employee, seq));
                    previous = LedgerV1.EntryHash(previous, line.Span);
                    hashes[seq] = previous;
                }

                if (segment.ToSeq == chain.Cut.LastSeq)
                {
                    previous.ShouldBe(chain.Cut.LastEntryHash.ToArray(), "the segment that ends at the cut ends at the hash of the cut");
                }
            }

            next.ShouldBe(lines.Count, "every line is of a segment");
            foreach (var proven in chain.ProvenDays)
            {
                var leaf = proofs[(proven.Date.ToDateOnly(), employee)].Leaf;
                leaf.Seq.ShouldBe(proven.LeafSeq);
                if (hashes.TryGetValue(leaf.Seq, out var hash))
                {
                    leaf.EntryHash.ToArray().ShouldBe(hash, "the leaf of a proven day is the entry the chain recomputes");
                }
            }
        }
    }

    // A chain of A cut at its entry cut, with its hash as the head the export read.
    private static ChainEvidenceRequest Request(Dictionary<(TenantId, EmployeeId), List<LedgerReceipt>> chains, EmployeeId employee, long cut, params long[] referenced) =>
        RequestIn(chains, TestDatabase.TenantA, employee, cut, referenced);

    private static ChainEvidenceRequest RequestIn(
        Dictionary<(TenantId, EmployeeId), List<LedgerReceipt>> chains, TenantId tenant, EmployeeId employee, long cut, params long[] referenced) =>
        new(employee, new ChainCut(cut, chains[(tenant, employee)][(int)cut - 1].EntryHash), referenced);

    private static string Render(Package package) => string.Join(
        "\n",
        package.Chains.Select(static chain => $"{chain.Employee.Value}: {string.Join(" ", chain.Segments)} | {string.Join(" ", chain.ProvenDays)} | {string.Join(" ", chain.UnprovenDays)}")
            .Concat(package.Ledgers.OrderBy(static pair => pair.Key.Value).Select(static pair => Convert.ToHexString(pair.Value)))
            .Concat(package.Proofs.Select(static proof => $"{proof.Date} {proof.Employee.Value} {Convert.ToHexString(proof.CanonicalBytes.Span)}"))
            .Concat(package.Anchors?.Days.Select(static day => $"{day.Date} {Convert.ToHexString(day.CanonicalBytes.Span)}") ?? []));

    private static LedgerSegment Segment(long from, long to, int? baseDay) => new(from, to, baseDay is { } day ? L(day) : null);

    private static ProvenDay Proven(int day, long leaf) => new(L(day), leaf);

    private static DateOnly D(int day) => First.AddDays(day);

    private static LocalDate L(int day) => LocalDate.FromDateOnly(D(day));

    private static Instant At(DateOnly day, int hour, int minute) => Instant.FromUtc(day.Year, day.Month, day.Day, hour, minute);

    private static string Name(string path) => AnchorBlobPaths.BlobName(path);

    private sealed record Package(IReadOnlyList<ChainEvidence> Chains, Dictionary<EmployeeId, byte[]> Ledgers, List<EvidenceProof> Proofs, EvidenceAnchors? Anchors);
}
