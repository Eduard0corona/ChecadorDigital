using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Integrity.Evidence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The rules of the segments, the base days and the proven days of the evidence of a package (BLK-F1-030 part 30c, ADR-IMP-010 point 5) on chains in
/// memory: no database. The same rules on the real ledger, with the proofs and the anchors checked by the verifier, are in <c>IntegrityEvidenceTests</c>.
/// </summary>
public sealed class EvidencePlannerTests
{
    private static readonly EmployeeId One = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-000000000001"));

    private static readonly EmployeeId Two = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-000000000002"));

    private static readonly EmployeeId Three = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-000000000003"));

    private static readonly DateOnly First = new(2027, 3, 1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The chain of One: D0 [1, 2], D1 [3, 4], D2 none, D3 [5, 6], D4 [7], D5 [8, 9], D6 [10], D8 [11].
    private static Chains MainChain() => new Chains()
        .Add(One, 0, 1, 2).Add(One, 1, 3, 4).Add(One, 3, 5, 6).Add(One, 4, 7).Add(One, 5, 8, 9).Add(One, 6, 10).Add(One, 8, 11);

    [Fact]
    public async Task A_period_that_starts_at_the_first_day_of_the_chain_is_one_segment_from_the_genesis_with_a_proof_of_each_anchored_day()
    {
        var chain = (await PlanAsync(MainChain(), 0, 1, (0, 5), Request(One, 11))).ShouldHaveSingleItem();
        chain.Employee.ShouldBe(One);
        chain.Segments.ShouldBe([Segment(1, 4, null)]);
        chain.ProvenDays.ShouldBe([Proven(0, 2), Proven(1, 4)]);
        chain.UnprovenDays.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_segment_after_the_genesis_starts_at_the_first_entry_of_a_day_and_its_base_is_the_last_entry_of_the_day_before_with_entries()
    {
        // D2 has no entries: the base of the period D2..D4 is the leaf of D1, and D2 adds nothing.
        var chain = (await PlanAsync(MainChain(), 2, 4, (0, 5), Request(One, 11))).ShouldHaveSingleItem();
        chain.Segments.ShouldBe([Segment(5, 7, 1)]);
        chain.ProvenDays.ShouldBe([Proven(1, 4), Proven(3, 6), Proven(4, 7)]);
        chain.UnprovenDays.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_referenced_entry_outside_the_period_brings_its_whole_day_as_a_second_segment_and_days_that_meet_merge()
    {
        // Apart: the day of entry 9 (D5) does not touch the period D1..D1.
        var apart = (await PlanAsync(MainChain(), 1, 1, (0, 5), Request(One, 11, 9))).ShouldHaveSingleItem();
        apart.Segments.ShouldBe([Segment(3, 4, 0), Segment(8, 9, 4)]);
        apart.ProvenDays.ShouldBe([Proven(0, 2), Proven(1, 4), Proven(4, 7), Proven(5, 9)]);

        // Touching: the day of entry 5 (D3) starts right after the period ends (seq 4), so they are one segment.
        var touching = (await PlanAsync(MainChain(), 1, 1, (0, 5), Request(One, 11, 5))).ShouldHaveSingleItem();
        touching.Segments.ShouldBe([Segment(3, 6, 0)]);
        touching.ProvenDays.ShouldBe([Proven(0, 2), Proven(1, 4), Proven(3, 6)]);

        // A referenced entry inside the period adds nothing.
        (await PlanAsync(MainChain(), 1, 1, (0, 5), Request(One, 11, 3))).ShouldHaveSingleItem().Segments.ShouldBe([Segment(3, 4, 0)]);
    }

    [Fact]
    public async Task Nothing_after_the_cut_goes_in_and_a_day_the_cut_goes_through_has_no_proof()
    {
        // Cut at 8, the first entry of D5: D5 is in up to 8, and its leaf (9) is after the cut.
        var chain = (await PlanAsync(MainChain(), 4, 5, (0, 5), Request(One, 8))).ShouldHaveSingleItem();
        chain.Segments.ShouldBe([Segment(7, 8, 3)]);
        chain.ProvenDays.ShouldBe([Proven(3, 6), Proven(4, 7)]);
        chain.UnprovenDays.ShouldBe([L(5)]);

        // A day whose first entry is after the cut is not in the package.
        (await PlanAsync(MainChain(), 5, 6, (0, 5), Request(One, 7))).ShouldHaveSingleItem().Segments.ShouldBeEmpty();
    }

    [Fact]
    public async Task Days_after_the_last_anchored_day_carry_their_entries_without_a_proof_and_a_base_on_such_a_day_takes_that_day_too()
    {
        // The tail D5..D9 after the last anchor D5: the base of the period is the leaf of D4.
        var tail = (await PlanAsync(MainChain(), 5, 9, (0, 5), Request(One, 11))).ShouldHaveSingleItem();
        tail.Segments.ShouldBe([Segment(8, 11, 4)]);
        tail.ProvenDays.ShouldBe([Proven(4, 7), Proven(5, 9)]);
        tail.UnprovenDays.ShouldBe([L(6), L(8)]);

        // The period D8..D8 starts after an entry of D6, which is not anchored: the segment takes D6, whose base is the leaf of D5.
        var extended = (await PlanAsync(MainChain(), 8, 8, (0, 5), Request(One, 11))).ShouldHaveSingleItem();
        extended.Segments.ShouldBe([Segment(10, 11, 5)]);
        extended.ProvenDays.ShouldBe([Proven(5, 9)]);
        extended.UnprovenDays.ShouldBe([L(6), L(8)]);

        // Anchored only up to D1: the segment of D4 goes back day by day to the leaf of D1.
        var behind = (await PlanAsync(MainChain(), 4, 4, (0, 1), Request(One, 11))).ShouldHaveSingleItem();
        behind.Segments.ShouldBe([Segment(5, 7, 1)]);
        behind.ProvenDays.ShouldBe([Proven(1, 4)]);
        behind.UnprovenDays.ShouldBe([L(3), L(4)]);

        // Nothing anchored yet: back to the genesis, without proofs.
        var none = (await PlanAsync(MainChain(), 3, 3, null, Request(One, 11))).ShouldHaveSingleItem();
        none.Segments.ShouldBe([Segment(1, 6, null)]);
        none.ProvenDays.ShouldBeEmpty();
        none.UnprovenDays.ShouldBe([L(0), L(1), L(3)]);
    }

    [Fact]
    public async Task An_entry_before_a_segment_that_a_clock_did_not_leave_as_the_last_of_its_day_is_no_base_and_the_segment_takes_its_day()
    {
        // D0 [1, 3] and D1 [2, 4]: entry 3 was recorded on D0 after entry 2 on D1. The base of D1 would be 1, which is not the leaf of D0 (3).
        var skewed = new Chains().Add(One, 0, 1, 3).Add(One, 1, 2, 4);
        var chain = (await PlanAsync(skewed, 1, 1, (0, 1), Request(One, 4))).ShouldHaveSingleItem();
        chain.Segments.ShouldBe([Segment(1, 4, null)]);
        chain.ProvenDays.ShouldBe([Proven(0, 3), Proven(1, 4)]);

        // D0 [1, 2], D1 [3, 5], D2 [4, 6]: the segment of D2 goes through 5 (of D1, which gets no proof of its own) and its base 3 is not the leaf of D1.
        var through = new Chains().Add(One, 0, 1, 2).Add(One, 1, 3, 5).Add(One, 2, 4, 6);
        var other = (await PlanAsync(through, 2, 2, (0, 2), Request(One, 6))).ShouldHaveSingleItem();
        other.Segments.ShouldBe([Segment(3, 6, 0)]);
        other.ProvenDays.ShouldBe([Proven(0, 2), Proven(1, 5), Proven(2, 6)]);

        // Anchored only up to D1: the same segment, and D2, not anchored, carries its entries without a proof.
        var day = (await PlanAsync(through, 2, 2, (0, 1), Request(One, 6))).ShouldHaveSingleItem();
        day.Segments.ShouldBe([Segment(3, 6, 0)]);
        day.ProvenDays.ShouldBe([Proven(0, 2), Proven(1, 5)]);
        day.UnprovenDays.ShouldBe([L(2)]);
    }

    [Fact]
    public async Task Each_chain_is_planned_on_its_own_in_the_order_of_the_manifest_and_one_without_entries_in_the_days_has_no_segment()
    {
        var chains = MainChain().Add(Two, 0, 1).Add(Three, 3, 1, 2);
        var plan = await PlanAsync(chains, 2, 4, (0, 5), Request(Three, 2), Request(Two, 1), Request(One, 11));
        plan.Select(static chain => chain.Employee).ShouldBe([One, Two, Three]);
        plan[1].Segments.ShouldBeEmpty();
        plan[1].ProvenDays.ShouldBeEmpty();
        plan[1].UnprovenDays.ShouldBeEmpty();
        plan[2].Segments.ShouldBe([Segment(1, 2, null)]);
        plan[2].ProvenDays.ShouldBe([Proven(3, 2)]);
    }

    [Fact]
    public async Task The_reads_are_batched_by_round_whatever_the_number_of_chains()
    {
        // One reads its period, its referenced entry and two rounds of bases; the reads of 200 chains like it are the same in number.
        var single = MainChain();
        await PlanAsync(single, 8, 8, (0, 5), Request(One, 11, 11));
        var many = new Chains();
        List<ChainEvidenceRequest> requests = [];
        for (var index = 0; index < IIntegrityEvidence.MaxChains; index++)
        {
            var employee = EmployeeId.From(Guid.Parse($"0199e000-0000-7000-8000-{index + 1:D12}"));
            many.Add(employee, 0, 1, 2).Add(employee, 1, 3, 4).Add(employee, 3, 5, 6).Add(employee, 4, 7).Add(employee, 5, 8, 9).Add(employee, 6, 10).Add(employee, 8, 11);
            requests.Add(Request(employee, 11, 11));
        }

        var plan = await PlanAsync(many, 8, 8, (0, 5), [.. requests]);
        plan.Count.ShouldBe(IIntegrityEvidence.MaxChains);
        plan.ShouldAllBe(chain => chain.Segments.Count == 1 && chain.Segments[0] == Segment(10, 11, 5));
        many.Reads.ShouldBe(single.Reads);
        single.Reads.ShouldBeLessThanOrEqualTo(6);
    }

    [Fact]
    public async Task The_same_chains_give_the_same_plan()
    {
        var first = await PlanAsync(MainChain(), 2, 4, (0, 5), Request(One, 11, 11));
        var second = await PlanAsync(MainChain(), 2, 4, (0, 5), Request(One, 11, 11));
        Render(first).ShouldBe(Render(second));
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task An_entry_up_to_the_cut_that_the_chain_does_not_have_stops_the_plan_without_naming_the_worker_in_the_message()
    {
        var exception = await Should.ThrowAsync<EvidenceIntegrityException>(() => PlanAsync(MainChain(), 1, 1, (0, 5), Request(One, 12, 12)));
        exception.Seq.ShouldBe(12);
        exception.Employee.ShouldBe(One);
        exception.Message.ShouldNotContain(One.Value.ToString());
    }

    [Fact]
    public void A_request_out_of_its_form_is_refused()
    {
        var days = new EvidenceDays(L(0), L(1));
        Should.Throw<ArgumentException>(() => EvidencePlanner.Validate(new EvidenceDays(L(1), L(0)), [Request(One, 1)]));
        Should.Throw<ArgumentException>(() => EvidencePlanner.Validate(days, [Request(One, 1), Request(One, 2)]));
        Should.Throw<ArgumentException>(() => EvidencePlanner.Validate(days, [Request(EmployeeId.From(Guid.Empty), 1)]));
        Should.Throw<ArgumentException>(() => EvidencePlanner.Validate(days, [Request(One, 0)]));
        Should.Throw<ArgumentException>(() => EvidencePlanner.Validate(days, [Request(One, Jcs.MaxSafeInteger + 1)]));
        Should.Throw<ArgumentException>(() => EvidencePlanner.Validate(days, [new ChainEvidenceRequest(One, new ChainCut(1, new byte[31]), [])]));
        Should.Throw<ArgumentException>(() => EvidencePlanner.Validate(days, [Request(One, 3, 0)]));
        Should.Throw<ArgumentException>(() => EvidencePlanner.Validate(days, [Request(One, 3, 4)]));
        Should.Throw<ArgumentException>(() => EvidencePlanner.Validate(
            days, [.. Enumerable.Range(1, IIntegrityEvidence.MaxChains + 1).Select(static index => Request(EmployeeId.From(Guid.Parse($"0199e000-0000-7000-8000-{index:D12}")), 1))]));
        EvidencePlanner.Validate(days, [Request(One, 3, 1, 3), Request(Two, 1)]);
        EvidencePlanner.Validate(days, []);
    }

    private static Task<IReadOnlyList<ChainEvidence>> PlanAsync(Chains chains, int from, int to, (int First, int Last)? anchored, params ChainEvidenceRequest[] requests) =>
        EvidencePlanner.PlanAsync(
            new EvidenceDays(L(from), L(to)), requests, anchored is { } range ? new AnchoredRange(D(range.First), D(range.Last)) : null, chains, Token);

    private static ChainEvidenceRequest Request(EmployeeId employee, long cut, params long[] referenced) =>
        new(employee, new ChainCut(cut, new byte[LedgerV1.HashLength]), referenced);

    private static LedgerSegment Segment(long from, long to, int? baseDay) => new(from, to, baseDay is { } day ? L(day) : null);

    private static ProvenDay Proven(int day, long leaf) => new(L(day), leaf);

    private static DateOnly D(int day) => First.AddDays(day);

    private static LocalDate L(int day) => LocalDate.FromDateOnly(D(day));

    private static string Render(IEnumerable<ChainEvidence> chains) => string.Join(
        "\n",
        chains.Select(static chain => $"{chain.Employee.Value}: {string.Join(" ", chain.Segments)} | {string.Join(" ", chain.ProvenDays)} | {string.Join(" ", chain.UnprovenDays)}"));

    /// <summary>Chains in memory: the <c>seq</c> of each worker on each UTC day.</summary>
    private sealed class Chains : IChainDays
    {
        private readonly Dictionary<EmployeeId, SortedDictionary<long, DateOnly>> _chains = [];

        /// <summary>The reads so far (both kinds).</summary>
        public int Reads { get; private set; }

        public Chains Add(EmployeeId employee, int day, params long[] seqs)
        {
            if (!_chains.TryGetValue(employee, out var chain))
            {
                _chains[employee] = chain = [];
            }

            foreach (var seq in seqs)
            {
                chain.Add(seq, D(day));
            }

            return this;
        }

        public Task<IReadOnlyDictionary<(EmployeeId Employee, long Seq), DateOnly>> DaysOfAsync(
            IReadOnlyCollection<(EmployeeId Employee, long Seq)> entries, CancellationToken cancellationToken)
        {
            Reads++;
            var days = new Dictionary<(EmployeeId Employee, long Seq), DateOnly>();
            foreach (var (employee, seq) in entries)
            {
                if (_chains.TryGetValue(employee, out var chain) && chain.TryGetValue(seq, out var day))
                {
                    days[(employee, seq)] = day;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<(EmployeeId Employee, long Seq), DateOnly>>(days);
        }

        public Task<IReadOnlyDictionary<(EmployeeId Employee, DateOnly Day), IReadOnlyList<long>>> EntriesOfAsync(
            IReadOnlyCollection<(EmployeeId Employee, DateOnly Day)> days, CancellationToken cancellationToken)
        {
            Reads++;
            var entries = new Dictionary<(EmployeeId Employee, DateOnly Day), IReadOnlyList<long>>();
            foreach (var (employee, day) in days)
            {
                if (_chains.TryGetValue(employee, out var chain) && chain.Where(pair => pair.Value == day).Select(static pair => pair.Key).ToList() is { Count: > 0 } seqs)
                {
                    entries[(employee, day)] = seqs;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<(EmployeeId Employee, DateOnly Day), IReadOnlyList<long>>>(entries);
        }
    }
}
