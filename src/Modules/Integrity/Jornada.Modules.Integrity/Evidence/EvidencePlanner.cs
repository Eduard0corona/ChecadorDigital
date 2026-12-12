using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using NodaTime;

namespace Jornada.Modules.Integrity.Evidence;

/// <summary>
/// Where <see cref="EvidencePlanner"/> reads the chains: the entries of <c>integ.LedgerEntry</c> (<see cref="LedgerChainDays"/>), or a chain in memory in
/// the tests. Only the <c>seq</c> and the UTC day of the <c>recordedAt</c> of each entry, never its bytes.
/// </summary>
internal interface IChainDays
{
    /// <summary>The UTC day of each entry asked; an entry the chain does not have is not in the answer.</summary>
    /// <param name="entries">The entries, by worker and <c>seq</c>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyDictionary<(EmployeeId Employee, long Seq), DateOnly>> DaysOfAsync(
        IReadOnlyCollection<(EmployeeId Employee, long Seq)> entries, CancellationToken cancellationToken);

    /// <summary>
    /// The <c>seq</c> of every entry of each worker recorded on each UTC day asked, ascending, after the cut too; a day without entries of the worker is not
    /// in the answer.
    /// </summary>
    /// <param name="days">The days, by worker.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyDictionary<(EmployeeId Employee, DateOnly Day), IReadOnlyList<long>>> EntriesOfAsync(
        IReadOnlyCollection<(EmployeeId Employee, DateOnly Day)> days, CancellationToken cancellationToken);
}

/// <summary>
/// The anchored UTC days of the tenant: the contiguous range that <c>AnchorDailyRootsJob</c> indexes day after day in <c>integ.DailyAnchor</c>, or none.
/// </summary>
/// <param name="First">The first anchored day.</param>
/// <param name="Last">The last anchored day.</param>
internal sealed record AnchoredRange(DateOnly First, DateOnly Last)
{
    /// <summary>Whether <paramref name="day"/> is anchored.</summary>
    public bool Contains(DateOnly day) => First <= day && day <= Last;
}

/// <summary>
/// Plans what the evidence package carries of each chain (05 §5.7, ADR-IMP-010 point 5; BLK-F1-030 part 30c), the rules of <see cref="ChainEvidence"/>:
/// the UTC days of the period with entries up to the cut and the day of each referenced entry, as segments of whole days; then, round after round, the base
/// of each segment (the entry before it) must be the leaf of an anchored day, or the segment takes that day too. Every round reads in batch for all the
/// chains of the page: the days of the entries before the segments, then the entries of the days not read yet.
/// </summary>
internal static class EvidencePlanner
{
    /// <summary>Plans the chains of a page.</summary>
    /// <param name="days">The UTC days of the period, with its margin.</param>
    /// <param name="chains">The chains, already checked (<see cref="Validate"/>).</param>
    /// <param name="anchored">The anchored days of the tenant, or null when none is.</param>
    /// <param name="reader">Where the entries are read.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <exception cref="EvidenceIntegrityException">An entry up to a cut is missing.</exception>
    public static async Task<IReadOnlyList<ChainEvidence>> PlanAsync(
        EvidenceDays days,
        IReadOnlyCollection<ChainEvidenceRequest> chains,
        AnchoredRange? anchored,
        IChainDays reader,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(chains);
        ArgumentNullException.ThrowIfNull(reader);
        var from = days.From.ToDateOnly();
        var to = days.To.ToDateOnly();
        var plans = chains.Select(static chain => new ChainPlan(chain)).ToList();

        // The days of the period: every one, for every chain; the reader groups them into ranges.
        List<(EmployeeId, DateOnly)> period = [];
        foreach (var plan in plans)
        {
            for (var day = from; day <= to; day = day.AddDays(1))
            {
                period.Add((plan.Employee, day));
            }
        }

        await LoadDaysAsync(plans, period, reader, cancellationToken).ConfigureAwait(false);
        foreach (var plan in plans)
        {
            plan.IncludeKnown(from, to);
        }

        // The day of each referenced entry, whole.
        var referenced = plans.SelectMany(static plan => plan.Request.ReferencedSeqs.Distinct().Select(seq => (plan, seq))).ToList();
        await LoadEntryDaysAsync(plans, [.. referenced.Select(static item => (item.plan.Employee, item.seq))], reader, cancellationToken).ConfigureAwait(false);
        await LoadDaysAsync(plans, [.. referenced.Select(static item => (item.plan.Employee, item.plan.DayOf(item.seq)))], reader, cancellationToken)
            .ConfigureAwait(false);
        foreach (var (plan, seq) in referenced)
        {
            plan.Include(plan.DayOf(seq));
        }

        // The bases, until every segment starts at the genesis or after the anchored leaf of its day.
        while (true)
        {
            var bases = plans.SelectMany(static plan => plan.Segments().Where(static segment => segment.From > 1).Select(segment => (plan, seq: segment.From - 1))).ToList();
            await LoadEntryDaysAsync(plans, [.. bases.Select(static item => (item.plan.Employee, item.seq))], reader, cancellationToken).ConfigureAwait(false);
            await LoadDaysAsync(plans, [.. bases.Select(static item => (item.plan.Employee, item.plan.DayOf(item.seq)))], reader, cancellationToken)
                .ConfigureAwait(false);
            var grown = false;
            foreach (var (plan, seq) in bases)
            {
                var day = plan.DayOf(seq);
                if (!plan.IsBase(day, seq, anchored))
                {
                    plan.Include(day);
                    grown = true;
                }
            }

            if (!grown)
            {
                break;
            }
        }

        return [.. plans.Select(plan => plan.Evidence(anchored)).OrderBy(static chain => chain.Employee.Value, Comparer<Guid>.Create(AnchorV1.CompareIds))];
    }

    /// <summary>Checks the chains of a page as <see cref="IIntegrityEvidence.GetChainsAsync"/> takes them.</summary>
    /// <exception cref="ArgumentException">See <see cref="IIntegrityEvidence.GetChainsAsync"/>.</exception>
    public static void Validate(EvidenceDays days, IReadOnlyCollection<ChainEvidenceRequest> chains)
    {
        ValidateDays(days);
        ArgumentNullException.ThrowIfNull(chains);
        if (chains.Count > IIntegrityEvidence.MaxChains)
        {
            throw new ArgumentException($"At most {IIntegrityEvidence.MaxChains} chains are planned at once.", nameof(chains));
        }

        var employees = new HashSet<EmployeeId>();
        foreach (var chain in chains)
        {
            ArgumentNullException.ThrowIfNull(chain, nameof(chains));
            ArgumentNullException.ThrowIfNull(chain.Cut, nameof(chains));
            ArgumentNullException.ThrowIfNull(chain.ReferencedSeqs, nameof(chains));
            if (chain.Employee.Value == Guid.Empty || !employees.Add(chain.Employee))
            {
                throw new ArgumentException("Each chain names its worker, and a worker is planned once.", nameof(chains));
            }

            if (chain.Cut.LastSeq < 1 || chain.Cut.LastSeq > Jcs.MaxSafeInteger || chain.Cut.LastEntryHash.Length != LedgerV1.HashLength)
            {
                throw new ArgumentException("The cut of a chain is its last seq, from 1, and the hash of 32 bytes of that entry.", nameof(chains));
            }

            if (chain.ReferencedSeqs.Any(seq => seq < 1 || seq > chain.Cut.LastSeq))
            {
                throw new ArgumentException("A referenced entry is in the chain up to its cut: a seq from 1 to the cut.", nameof(chains));
            }
        }
    }

    /// <summary>Checks the days of an export.</summary>
    /// <exception cref="ArgumentException">The first day is after the last one.</exception>
    public static void ValidateDays(EvidenceDays days)
    {
        ArgumentNullException.ThrowIfNull(days);
        if (days.From > days.To)
        {
            throw new ArgumentException("The first day of an export is not after its last day.", nameof(days));
        }
    }

    // The days of the entries asked that the plans do not know yet.
    private static async Task LoadEntryDaysAsync(
        List<ChainPlan> plans, List<(EmployeeId Employee, long Seq)> entries, IChainDays reader, CancellationToken cancellationToken)
    {
        var byEmployee = plans.ToDictionary(static plan => plan.Employee);
        var missing = entries.Where(entry => !byEmployee[entry.Employee].KnowsSeq(entry.Seq)).Distinct().ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var found = await reader.DaysOfAsync(missing, cancellationToken).ConfigureAwait(false);
        foreach (var entry in missing)
        {
            if (!found.TryGetValue(entry, out var day))
            {
                // The cut says the chain has this entry: it is missing, or it is not of this worker.
                throw new EvidenceIntegrityException(
                    $"The entry {entry.Seq} of a chain is missing although its cut is after it (SEC-006).", null, entry.Employee, entry.Seq);
            }

            byEmployee[entry.Employee].SetDayOf(entry.Seq, day);
        }
    }

    // The entries of the days asked that the plans have not read yet.
    private static async Task LoadDaysAsync(
        List<ChainPlan> plans, List<(EmployeeId Employee, DateOnly Day)> days, IChainDays reader, CancellationToken cancellationToken)
    {
        var byEmployee = plans.ToDictionary(static plan => plan.Employee);
        var missing = days.Where(day => !byEmployee[day.Employee].HasRead(day.Day)).Distinct().ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var found = await reader.EntriesOfAsync(missing, cancellationToken).ConfigureAwait(false);
        foreach (var (employee, day) in missing)
        {
            byEmployee[employee].SetEntries(day, found.TryGetValue((employee, day), out var seqs) ? seqs : []);
        }
    }

    /// <summary>What the plan knows of one chain: the entries of the days it read, the day of the entries it looked up, and the days it includes.</summary>
    private sealed class ChainPlan(ChainEvidenceRequest request)
    {
        // The entries of each day read, ascending, after the cut too; empty for a day without entries.
        private readonly Dictionary<DateOnly, IReadOnlyList<long>> _days = [];
        private readonly Dictionary<long, DateOnly> _dayOf = [];
        private readonly SortedSet<DateOnly> _included = [];

        public ChainEvidenceRequest Request => request;

        public EmployeeId Employee => request.Employee;

        private long Cut => request.Cut.LastSeq;

        public bool HasRead(DateOnly day) => _days.ContainsKey(day);

        public bool KnowsSeq(long seq) => _dayOf.ContainsKey(seq);

        public DateOnly DayOf(long seq) => _dayOf[seq];

        public void SetDayOf(long seq, DateOnly day) => _dayOf[seq] = day;

        public void SetEntries(DateOnly day, IReadOnlyList<long> seqs)
        {
            _days[day] = seqs;
            foreach (var seq in seqs)
            {
                _dayOf[seq] = day;
            }
        }

        // The days of the period with entries up to the cut.
        public void IncludeKnown(DateOnly from, DateOnly to)
        {
            foreach (var (day, seqs) in _days)
            {
                if (from <= day && day <= to && seqs.Count > 0 && seqs[0] <= Cut)
                {
                    _included.Add(day);
                }
            }
        }

        // A day whose entries up to the cut go in the package; the day of an entry up to the cut always has one.
        public void Include(DateOnly day)
        {
            if (_days[day].Count == 0 || _days[day][0] > Cut)
            {
                throw new InvalidOperationException("A day is included only with entries up to the cut.");
            }

            _included.Add(day);
        }

        // The entry before a segment is its base when its day is anchored and it is the last entry of the worker that day: the leaf of the anchor.
        public bool IsBase(DateOnly day, long seq, AnchoredRange? anchored) =>
            anchored is { } range && range.Contains(day) && _days[day] is { Count: > 0 } seqs && seqs[^1] == seq;

        // Each included day from its first entry to its last one up to the cut; days that meet or touch merge.
        public List<(long From, long To)> Segments()
        {
            var ranges = _included.Select(day => (From: _days[day][0], To: LastUpToCut(_days[day]))).OrderBy(static range => range.From).ToList();
            List<(long From, long To)> merged = [];
            foreach (var range in ranges)
            {
                if (merged.Count > 0 && range.From <= merged[^1].To + 1)
                {
                    merged[^1] = (merged[^1].From, Math.Max(merged[^1].To, range.To));
                }
                else
                {
                    merged.Add(range);
                }
            }

            return merged;
        }

        public ChainEvidence Evidence(AnchoredRange? anchored)
        {
            var segments = Segments();
            var proven = new SortedDictionary<DateOnly, long>();
            List<LedgerSegment> result = [];
            foreach (var (from, to) in segments)
            {
                LocalDate? baseDate = null;
                if (from > 1)
                {
                    var day = _dayOf[from - 1];
                    baseDate = LocalDate.FromDateOnly(day);
                    Prove(proven, day, from - 1);
                }

                result.Add(new LedgerSegment(from, to, baseDate));
            }

            List<LocalDate> unproven = [];
            foreach (var day in _included)
            {
                var seqs = _days[day];
                if (anchored is { } range && range.Contains(day) && seqs[^1] <= Cut)
                {
                    Prove(proven, day, seqs[^1]);
                }
                else
                {
                    unproven.Add(LocalDate.FromDateOnly(day));
                }
            }

            return new ChainEvidence(
                Employee,
                request.Cut,
                result,
                [.. proven.Select(static pair => new ProvenDay(LocalDate.FromDateOnly(pair.Key), pair.Value))],
                unproven);
        }

        private static void Prove(SortedDictionary<DateOnly, long> proven, DateOnly day, long leaf)
        {
            // A day has one leaf per worker in the package: a base day is never a day of a segment, and two segments never share a base day (the base is
            // the last entry of its day).
            if (proven.TryGetValue(day, out var other) && other != leaf)
            {
                throw new InvalidOperationException("Two leaves of one worker on the same day in the plan of a chain.");
            }

            proven[day] = leaf;
        }

        private long LastUpToCut(IReadOnlyList<long> seqs)
        {
            var last = seqs[0];
            foreach (var seq in seqs)
            {
                if (seq <= Cut)
                {
                    last = seq;
                }
            }

            return last;
        }
    }
}
