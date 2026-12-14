using System.Buffers.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The acts on the agreement of a page of workers for the package of an authority export (<see cref="IAgreementEvidence"/>, BLK-F1-030 part 30f) on real
/// SQL Server 2022: the entries <c>AgreementAccepted</c> chained with the body Compliance writes (<see cref="AnswerAgreementHandler.Body"/>), of the employer
/// asked and up to the cut of each chain, each read back from its canonical bytes with its <c>seq</c>, its <c>recordedAt</c> and its <c>entryHash</c>; only
/// those of the tenant of the scope (row-level security and the filter of EF), and an entry that no longer chains or whose body is not an act stops the read.
/// </summary>
/// <remarks>
/// The world of every test, tenant A, employers E1 and E2 (D<i>n</i> is 2027-03-01 plus <i>n</i> days):
/// <list type="bullet">
/// <item>Ana: 1 punch (D0), 2 v1 accepted on the app (D0), 3 v2 declined on the web (D1), 4 punch (D2), 5 an act on the agreement of E2 (D2), 6 v2
/// accepted on paper before HR (D3);</item>
/// <item>Beto: 1 v1 accepted by the collective contract (D1), 2 to 5 punches (D2, D3), 6 v2 accepted on the app (D3);</item>
/// <item>Carla: 1 punch (D0), no act;</item>
/// <item>Dora: 1 v1 accepted on the app (D1), never asked;</item>
/// <item>tenant B: a worker with the id of Ana, 1 and 2 punches (D0, D1), 3 an act on its own agreement (D2), 4 to 6 punches (D3).</item>
/// </list>
/// </remarks>
public sealed class AgreementEvidenceTests(SqlServerFixture sql, TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private static readonly Guid EmployerOne = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static readonly Guid EmployerTwo = Guid.Parse("0199c000-0000-7000-8000-0000000000e2");

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-0000000000a1"));

    private static readonly EmployeeId Beto = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-0000000000a2"));

    private static readonly EmployeeId Carla = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-0000000000a3"));

    private static readonly EmployeeId Dora = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-0000000000a4"));

    private static readonly LocalDate First = new(2027, 3, 1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-040")]
    public async Task The_acts_on_the_agreement_of_the_employer_come_up_to_the_cut_of_each_chain_with_their_entry_as_the_chain_records_it()
    {
        var (world, chains) = await WorldAsync();
        var ana = chains[(TestDatabase.TenantA, Ana)];
        var beto = chains[(TestDatabase.TenantA, Beto)];

        // The page of an export, in any order: the acts of E1 by worker in the order of the manifest and then by seq; none of Carla, who has none, nor of
        // Dora, who was not asked, nor the act of Ana on the agreement of E2.
        var acts = await ActsAsync(world, TestDatabase.TenantA, EmployerOne, Cut(chains, Carla), Cut(chains, Beto), Cut(chains, Ana));
        acts.Select(static act => (act.Employee, act.Seq)).ShouldBe([(Ana, 2L), (Ana, 3L), (Ana, 6L), (Beto, 1L), (Beto, 6L)]);
        foreach (var act in acts)
        {
            var chain = act.Employee == Ana ? ana : beto;
            var receipt = chain.Receipts[(int)act.Seq - 1];
            var chained = chain.Acts[act.Seq];
            act.EntryHash.ToArray().ShouldBe(receipt.EntryHash.ToArray());
            act.RecordedAt.ShouldBe(receipt.RecordedAt);
            (act.ActId, act.AgreementVersionId, act.Action, act.Channel).ShouldBe((chained.Id, chained.AgreementVersionId, chained.Action, chained.Channel));
            act.ContentSha256.ToArray().ShouldBe(chained.ContentSha256);
        }

        // The act of Ana on the agreement of E2 is only in the page of E2.
        (await ActsAsync(world, TestDatabase.TenantA, EmployerTwo, Cut(chains, Ana), Cut(chains, Beto))).Select(static act => (act.Employee, act.Seq))
            .ShouldBe([(Ana, 5L)]);

        // An act after the cut of its chain is not given, even under the cut of another chain of the page: both chains have an act at seq 6, and only the
        // one of the chain cut at 6 or later comes.
        (await ActsAsync(world, TestDatabase.TenantA, EmployerOne, Cut(chains, Ana, 3), Cut(chains, Beto))).Select(static act => (act.Employee, act.Seq))
            .ShouldBe([(Ana, 2L), (Ana, 3L), (Beto, 1L), (Beto, 6L)]);
        (await ActsAsync(world, TestDatabase.TenantA, EmployerOne, Cut(chains, Ana), Cut(chains, Beto, 5))).Select(static act => (act.Employee, act.Seq))
            .ShouldBe([(Ana, 2L), (Ana, 3L), (Ana, 6L), (Beto, 1L)]);
        (await ActsAsync(world, TestDatabase.TenantA, EmployerOne)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("SEC", "SEC-009")]
    [Trait("TST", "TST-040")]
    public async Task Each_tenant_reads_only_its_own_acts_and_nothing_is_read_outside_a_tenant_or_beyond_a_page()
    {
        var (world, chains) = await WorldAsync();

        // B has a worker with the id of Ana of A, with a chain as long as hers: only row-level security and the filter of EF keep A's acts (2, 3, 6) out.
        var inB = await ActsAsync(world, TestDatabase.TenantB, EmployerOne, Cut(chains, Ana, tenant: TestDatabase.TenantB));
        inB.Select(static act => (act.Employee, act.Seq)).ShouldBe([(Ana, 3L)]);
        inB[0].AgreementVersionId.ShouldBe(chains[(TestDatabase.TenantB, Ana)].Acts[3].AgreementVersionId);
        var inA = await ActsAsync(world, TestDatabase.TenantA, EmployerOne, Cut(chains, Ana));
        inA.Select(static act => act.Seq).ShouldBe([2L, 3L, 6L]);
        inA.ShouldNotContain(act => act.ActId == inB[0].ActId);

        // Outside a tenant scope nothing is read; a page has at most MaxEmployees workers, each with a cut from seq 1.
        await using (var scope = world.Database.Services.CreateAsyncScope())
        {
            await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IAgreementEvidence>()
                .GetAgreementActsAsync(EmployerOne, new Dictionary<EmployeeId, ChainCut> { [Ana] = Cut(chains, Ana).Cut }, Token));
        }

        var tooMany = Enumerable.Range(1, IAgreementEvidence.MaxEmployees + 1)
            .Select(static index => (EmployeeId.From(Guid.Parse($"0199e000-0000-7000-8000-{index:D12}")), new ChainCut(1, new byte[32])))
            .ToArray();
        await Should.ThrowAsync<ArgumentException>(() => ActsAsync(world, TestDatabase.TenantA, EmployerOne, tooMany));
        await Should.ThrowAsync<ArgumentException>(() => ActsAsync(world, TestDatabase.TenantA, EmployerOne, (Ana, new ChainCut(0, new byte[32]))));
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task An_entry_that_no_longer_chains_or_whose_body_is_not_an_act_stops_the_read_without_naming_the_worker()
    {
        var (world, chains) = await WorldAsync();

        // Entry 3 of Ana rewritten by the owner of the database, the append-only trigger disabled for the statement: a decline that now says accepted.
        await using (var connection = await world.Database.OpenAsync(TestDatabase.TenantA))
        {
            var changed = await AppendOnlyTests.ExecuteAsync(connection, $"""
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                UPDATE integ.LedgerEntry
                SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"Declined"', '"Accepted"') AS varbinary(4000))
                WHERE TenantId = @tenant AND EmployeeId = '{Ana.Value}' AND Seq = 3;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                """);
            changed.ShouldBe(1);
        }

        var tampered = await Should.ThrowAsync<EvidenceIntegrityException>(() => ActsAsync(world, TestDatabase.TenantA, EmployerOne, Cut(chains, Ana)));
        (tampered.Employee, tampered.Seq, tampered.Day).ShouldBe(((EmployeeId?)Ana, (long?)3, (LocalDate?)First.PlusDays(1)));
        tampered.Message.ShouldNotContain(Ana.Value.ToString());
        (await ActsAsync(world, TestDatabase.TenantA, EmployerOne, Cut(chains, Ana, 2))).ShouldHaveSingleItem().Seq.ShouldBe(2, "an act before it still reads");

        // An entry of the type chained with a body that is not an act (a hash of 16 bytes): the package cannot say what was accepted, so it stops.
        world.Clock.Now = At(4, 9);
        var act = Act(Beto, "Accepted", "App", 9);
        var body = AnswerAgreementHandler.Body(act);
        body["contentSha256"] = Base64Url.EncodeToString(new byte[16]);
        var receipt = await AppendAsync(world, TestDatabase.TenantA, Beto, EmployerOne, LedgerEntryTypes.AgreementAccepted, act.Id, body);
        var malformed = await Should.ThrowAsync<EvidenceIntegrityException>(
            () => ActsAsync(world, TestDatabase.TenantA, EmployerOne, (Beto, new ChainCut(receipt.Seq, receipt.EntryHash))));
        (malformed.Employee, malformed.Seq).ShouldBe(((EmployeeId?)Beto, (long?)7));
        malformed.Message.ShouldNotContain(Beto.Value.ToString());
    }

    // Builds the world of the remarks; each chain with its receipts (index i is seq i + 1) and its acts by seq.
    private async Task<(AnchorWorld World, Dictionary<(TenantId, EmployeeId), Chain> Chains)> WorldAsync()
    {
        var world = await AnchorWorld.CreateAsync(sql, azurite, At(0, 0));
        var chains = new Dictionary<(TenantId, EmployeeId), Chain>();
        Chain Of(TenantId tenant, EmployeeId employee) =>
            chains.TryGetValue((tenant, employee), out var chain) ? chain : chains[(tenant, employee)] = new Chain([], []);

        async Task PunchAsync(TenantId tenant, EmployeeId employee, int day, int hour)
        {
            world.Clock.Now = At(day, hour);
            var chain = Of(tenant, employee);
            var receipt = await AppendAsync(world, tenant, employee, EmployerOne, hour < 12 ? "ClockIn" : "ClockOut");
            receipt.Seq.ShouldBe(chain.Receipts.Count + 1);
            chain.Receipts.Add(receipt);
        }

        async Task AnswerAsync(TenantId tenant, EmployeeId employee, Guid employer, int day, int hour, AgreementAcceptance act)
        {
            world.Clock.Now = At(day, hour);
            var chain = Of(tenant, employee);
            var receipt = await AppendAsync(world, tenant, employee, employer, LedgerEntryTypes.AgreementAccepted, act.Id, AnswerAgreementHandler.Body(act));
            receipt.Seq.ShouldBe(chain.Receipts.Count + 1);
            chain.Receipts.Add(receipt);
            chain.Acts[receipt.Seq] = act;
        }

        var a = TestDatabase.TenantA;
        var b = TestDatabase.TenantB;
        await PunchAsync(a, Ana, 0, 8);
        await PunchAsync(a, Carla, 0, 8);
        await AnswerAsync(a, Ana, EmployerOne, 0, 9, Act(Ana, "Accepted", "App", 1, device: Guid.CreateVersion7(), ip: true));
        await PunchAsync(b, Ana, 0, 10);
        await AnswerAsync(a, Ana, EmployerOne, 1, 10, Act(Ana, "Declined", "Web", 2, ip: true));
        await AnswerAsync(a, Beto, EmployerOne, 1, 11, Act(Beto, "Accepted", "Cct", 1, ip: true));
        await AnswerAsync(a, Dora, EmployerOne, 1, 12, Act(Dora, "Accepted", "App", 1));
        await PunchAsync(b, Ana, 1, 10);
        await PunchAsync(a, Ana, 2, 8);
        await AnswerAsync(b, Ana, EmployerOne, 2, 9, Act(Ana, "Accepted", "App", 9));
        await AnswerAsync(a, Ana, EmployerTwo, 2, 11, Act(Ana, "Accepted", "App", 21));
        await AnswerAsync(a, Ana, EmployerOne, 3, 12, Act(Ana, "Accepted", "Paper", 2, ip: true));
        await PunchAsync(b, Ana, 3, 8);
        await PunchAsync(b, Ana, 3, 13);
        await PunchAsync(b, Ana, 3, 17);
        await PunchAsync(a, Beto, 2, 8);
        await PunchAsync(a, Beto, 2, 17);
        await PunchAsync(a, Beto, 3, 8);
        await PunchAsync(a, Beto, 3, 13);
        await AnswerAsync(a, Beto, EmployerOne, 3, 14, Act(Beto, "Accepted", "App", 2));
        return (world, chains);
    }

    private static async Task<IReadOnlyList<ChainedAgreementAct>> ActsAsync(
        AnchorWorld world, TenantId tenant, Guid employer, params (EmployeeId Employee, ChainCut Cut)[] chains)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAgreementEvidence>()
            .GetAgreementActsAsync(employer, chains.ToDictionary(static chain => chain.Employee, static chain => chain.Cut), Token);
    }

    // The cut of a chain at its head, or at seq.
    private static (EmployeeId Employee, ChainCut Cut) Cut(
        Dictionary<(TenantId, EmployeeId), Chain> chains, EmployeeId employee, long? seq = null, TenantId? tenant = null)
    {
        var receipts = chains[(tenant ?? TestDatabase.TenantA, employee)].Receipts;
        var receipt = receipts[(int)(seq ?? receipts.Count) - 1];
        return (employee, new ChainCut(receipt.Seq, receipt.EntryHash));
    }

    // An act as Compliance keeps it; only what its body chains matters here. The SHA-256 of the text of version n is 32 bytes of n.
    private static AgreementAcceptance Act(EmployeeId employee, string action, string channel, int version, Guid? device = null, bool ip = false) => new()
    {
        Id = Guid.CreateVersion7(),
        EmployeeId = employee,
        AgreementVersionId = Guid.Parse($"0199f000-0000-7000-8000-0000000fe{version:000}"),
        Action = action,
        Channel = channel,
        ContentSha256 = [.. Enumerable.Repeat((byte)version, 32)],
        DeviceId = device,
        IpCommitment = ip ? [.. Enumerable.Repeat((byte)0x1F, 32)] : null,
    };

    private static Instant At(int day, int hour) => First.PlusDays(day).AtMidnight().InUtc().ToInstant() + Duration.FromHours(hour);

    private sealed record Chain(List<LedgerReceipt> Receipts, Dictionary<long, AgreementAcceptance> Acts);
}
