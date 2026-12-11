using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Anchors;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The proof of inclusion of a worker in a daily anchor (07 API-Integrity <c>GET /integrity/proofs</c>, 05 §5.6, SEC-007; BLK-F1-015 part 15f-2) on real
/// SQL Server 2022 and a real Blob service (Azurite): the days are anchored by <c>AnchorDailyRootsJob</c>, and every proof is checked with
/// <see cref="MerkleTree.VerifyInclusion"/> against the <c>anchor.json</c> read back from the container, as a verifier outside the service would do it.
/// The authorization and the shape of the HTTP answer are in <c>StructureEndpointsTests.Proofs</c>.
/// </summary>
public sealed class InclusionProofTests(SqlServerFixture sql, TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private static readonly Guid EmployerOne = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static readonly Guid EmployerTwo = Guid.Parse("0199c000-0000-7000-8000-0000000000e2");

    private static readonly EmployeeId WorkerOne = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000001"));

    private static readonly EmployeeId WorkerTwo = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000002"));

    private static readonly EmployeeId WorkerThree = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000003"));

    private static readonly EmployeeId WorkerFour = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000004"));

    private static readonly EmployeeId WorkerFive = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000005"));

    private static readonly DateOnly Day = new(2027, 1, 14);

    private const string DayText = "2027-01-14";

    [Fact]
    [Trait("SEC", "SEC-007")]
    public async Task Each_worker_of_an_anchored_day_has_a_proof_of_its_last_entry_that_verifies_against_the_anchor_json_in_WORM()
    {
        var world = await WorldAsync();
        var last = await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(1);

        // What a verifier holds: the document of the day from the WORM account, and its SHA-256.
        var anchorPath = await PathAsync(world, TestDatabase.TenantA, store => store.AnchorPath(Day));
        var bytes = await ContentAsync(world.Container, anchorPath);
        var document = AnchorDocumentV1.Parse(bytes);
        document.Employers.Count.ShouldBe(2);

        foreach (var (worker, (employer, receipt)) in last)
        {
            var proof = (await ProofAsync(world, TestDatabase.TenantA, EmployeeScope.WholeTenant, worker.Value, DayText)).Value;
            proof.EmployeeId.ShouldBe(worker.Value);
            proof.Date.ShouldBe(DayText);
            proof.EmployerId.ShouldBe(employer, "the employer of the last entry of the day");
            proof.Leaf.ShouldBe(new ProofLeafView(worker.Value, receipt.Seq, Convert.ToHexStringLower(receipt.EntryHash.Span)));
            proof.AnchorBlob.ShouldBe(anchorPath);
            proof.AnchorSha256.ShouldBe(Convert.ToHexStringLower(AnchorDocumentV1.Sha256(bytes)));
            proof.TenantRoot.ShouldBe(Convert.ToHexStringLower(document.TenantRoot.Span));
            proof.TenantLeafCount.ShouldBe(document.Employers.Count + 1, "the employers and the audit head");

            var element = document.Employers[proof.EmployerIndex];
            element.Employer.ShouldBe(employer);
            proof.EmployerRoot.ShouldBe(Convert.ToHexStringLower(element.Root.Span));
            proof.LeafCount.ShouldBe(element.LeafCount);

            // RFC 9162 §2.1.3.2 with nothing but the proof and the document: the leaf is in the tree of its employer, and that employer in the tenantRoot.
            var leaf = new AnchorLeafV1(proof.Leaf.Employee, proof.Leaf.Seq, Convert.FromHexString(proof.Leaf.EntryHash));
            MerkleTree.VerifyInclusion(leaf.Hash(), proof.LeafIndex, proof.LeafCount, Path(proof.AuditPath), element.Root.Span).ShouldBeTrue();
            MerkleTree.VerifyInclusion(
                MerkleTree.LeafHash(element.CanonicalBytes()), proof.EmployerIndex, proof.TenantLeafCount, Path(proof.TenantPath), document.TenantRoot.Span)
                .ShouldBeTrue();
            MerkleTree.VerifyInclusion(leaf.Hash(), proof.LeafIndex, proof.LeafCount, Path(proof.AuditPath), document.TenantRoot.Span)
                .ShouldBeFalse("the audit path reaches the root of the employer, not the tenantRoot");
        }

        // The worker who moved during the day has a leaf under each employer; the proof is of the last one, which is also in the leaves file of WORM.
        var moved = (await ProofAsync(world, TestDatabase.TenantA, EmployeeScope.WholeTenant, WorkerFour.Value, DayText)).Value;
        moved.EmployerId.ShouldBe(EmployerTwo);
        var leavesPath = await PathAsync(world, TestDatabase.TenantA, store => store.LeavesPath(Day, EmployerTwo));
        AnchorV1.ParseLeavesFile(Gunzip(await ContentAsync(world.Container, leavesPath)))[moved.LeafIndex].Seq.ShouldBe(moved.Leaf.Seq);
    }

    [Fact]
    [Trait("SEC", "SEC-007")]
    public async Task There_is_no_proof_outside_the_scope_without_entries_that_day_or_for_a_day_not_anchored_and_none_once_the_ledger_no_longer_gives_the_anchor()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);

        // Tenant B has the same worker id that day, under the same employer id, and its own anchor of the day: so a proof asked in B reads the ledger and
        // the roots of B, and only row-level security and the filter of EF keep those of A out (invariant 1).
        world.Clock.Now = At(Day, 12, 0);
        var inB = await AppendAsync(world, TestDatabase.TenantB, WorkerOne, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day.AddDays(1), 8, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day.AddDays(1), 9, 0);
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(1, "the day after is not over");
        (await AnchorAsync(world, TestDatabase.TenantB)).ShouldBe(1);

        var scoped = EmployeeScope.OwnRecordsOf(WorkerTwo);
        (await ProofAsync(world, TestDatabase.TenantA, scoped, WorkerOne.Value, DayText)).Error.ShouldNotBeNull().Code.ShouldBe(ErrorCodes.NotFound, "outside the scope");
        (await ProofAsync(world, TestDatabase.TenantA, EmployeeScope.WholeTenant, WorkerFive.Value, DayText)).Error.ShouldNotBeNull().Code.ShouldBe(ErrorCodes.NotFound, "no entry that day");
        (await ProofAsync(world, TestDatabase.TenantA, EmployeeScope.WholeTenant, WorkerOne.Value, "2027-01-15")).Error.ShouldNotBeNull().Code
            .ShouldBe(ErrorCodes.NotFound, "a day not anchored yet");
        var proofInB = (await ProofAsync(world, TestDatabase.TenantB, EmployeeScope.WholeTenant, WorkerOne.Value, DayText)).Value;
        proofInB.Leaf.ShouldBe(new ProofLeafView(WorkerOne.Value, inB.Seq, Convert.ToHexStringLower(inB.EntryHash.Span)), "the entry of B, not the last one of A");
        proofInB.LeafCount.ShouldBe(1, "no leaf of A under the same employer id");
        proofInB.TenantLeafCount.ShouldBe(2, "the one employer of B and its audit head: no root of A");
        (await ProofAsync(world, TestDatabase.TenantB, EmployeeScope.WholeTenant, WorkerTwo.Value, DayText)).Error.ShouldNotBeNull().Code
            .ShouldBe(ErrorCodes.NotFound, "B has its anchor of the day, and the entries of A are not in its ledger");

        // A valid entry recorded in the day already anchored (a clock moved back): the tree of its employer no longer gives the anchored root, so no proof
        // of that employer verifies; the other employer and its proofs are untouched.
        world.Clock.Now = At(Day, 20, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockOut");
        foreach (var worker in new[] { WorkerOne, WorkerTwo })
        {
            var refused = await ProofAsync(world, TestDatabase.TenantA, EmployeeScope.WholeTenant, worker.Value, DayText);
            refused.IsFailure.ShouldBeTrue();
            refused.Error.ShouldNotBeNull().Code.ShouldBe(ReadProofHandler.AnchorMismatch);
            refused.Error.ShouldNotBeNull().Type.ShouldBe(ErrorType.Conflict);
        }

        (await ProofAsync(world, TestDatabase.TenantA, EmployeeScope.WholeTenant, WorkerThree.Value, DayText)).IsSuccess.ShouldBeTrue();
        (await ProofAsync(world, TestDatabase.TenantB, EmployeeScope.WholeTenant, WorkerOne.Value, DayText)).IsSuccess.ShouldBeTrue("the entry of A moves no root of B");
    }

    [Fact]
    public async Task The_query_of_a_proof_names_the_worker_and_a_day_of_the_form_of_the_anchor()
    {
        var world = await WorldAsync();
        foreach (var (employee, date, field) in new (Guid?, string?, string)[]
        {
            (null, DayText, "employeeId"),
            (Guid.Empty, DayText, "employeeId"),
            (WorkerOne.Value, null, "date"),
            (WorkerOne.Value, "14/01/2027", "date"),
            (WorkerOne.Value, "2027-02-30", "date"),
        })
        {
            var refused = await ProofAsync(world, TestDatabase.TenantA, EmployeeScope.WholeTenant, employee, date);
            refused.Error.ShouldNotBeNull().Code.ShouldBe(ErrorCodes.ValidationFailed);
            refused.Error.ShouldNotBeNull().FieldErrors.ShouldNotBeNull().Keys.ShouldBe([field]);
        }
    }

    // The day of DayOne: the last entry of each worker, with its employer. The first worker chains twice, and the fourth moves from the first employer to
    // the second during the day.
    private static async Task<Dictionary<EmployeeId, (Guid Employer, LedgerReceiptView Receipt)>> DayOneAsync(AnchorWorld world)
    {
        world.Clock.Now = At(Day, 8, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day, 8, 1);
        var two = await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day, 8, 2);
        var three = await AppendAsync(world, TestDatabase.TenantA, WorkerThree, EmployerTwo, "ClockIn");
        world.Clock.Now = At(Day, 9, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerFour, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day, 15, 0);
        var four = await AppendAsync(world, TestDatabase.TenantA, WorkerFour, EmployerTwo, "ClockIn");
        world.Clock.Now = At(Day, 17, 0);
        var one = await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockOut");
        return new()
        {
            [WorkerOne] = (EmployerOne, new(one.Seq, one.EntryHash)),
            [WorkerTwo] = (EmployerOne, new(two.Seq, two.EntryHash)),
            [WorkerThree] = (EmployerTwo, new(three.Seq, three.EntryHash)),
            [WorkerFour] = (EmployerTwo, new(four.Seq, four.EntryHash)),
        };
    }

    // The query through the dispatcher of the module, as the endpoint sends it, in the scope of the tenant.
    private static async Task<Result<InclusionProof>> ProofAsync(AnchorWorld world, TenantId tenant, EmployeeScope scope, Guid? employee, string? date)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var services = world.Database.Services.CreateAsyncScope();
        return await services.ServiceProvider.GetRequiredService<IDispatcher>().Query(new ReadProofQuery(scope, employee, date), TestContext.Current.CancellationToken);
    }

    private static byte[][] Path(IReadOnlyList<string> hashes) => [.. hashes.Select(Convert.FromHexString)];

    private static Instant At(DateOnly day, int hour, int minute) => Instant.FromUtc(day.Year, day.Month, day.Day, hour, minute);

    private Task<AnchorWorld> WorldAsync() => AnchorWorld.CreateAsync(sql, azurite, At(Day, 0, 0));

    private sealed record LedgerReceiptView(long Seq, ReadOnlyMemory<byte> EntryHash);
}
