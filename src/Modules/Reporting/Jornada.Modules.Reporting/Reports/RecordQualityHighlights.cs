using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>A work site under the threshold of REP-019 before its view (RF-REP-010 CA1).</summary>
/// <param name="WorkSiteId">The work site of the rows of the cut.</param>
/// <param name="AgreementRate">Its MET-045 <c>%Convenio</c> at the cut.</param>
/// <param name="WithoutAcceptedAgreement">How many of its workers have not accepted the agreement in force at the cut.</param>
/// <param name="Workers">The ones listed, in their order (at most <see cref="RecordQualityHighlights.MaxWorkers"/> among all the highlights).</param>
internal sealed record ReportHighlight(Guid WorkSiteId, MetricValue AgreementRate, int WithoutAcceptedAgreement, IReadOnlyList<ReportHighlightWorker> Workers);

/// <summary>A worker of a highlighted work site and where they stand with the agreement at the cut.</summary>
/// <param name="Employee">The worker.</param>
/// <param name="Status">Without one, declined, or pending the acceptance of a new version.</param>
internal sealed record ReportHighlightWorker(EmployeeId Employee, AgreementStatus Status);

/// <summary>
/// The work sites of REP-019 "por debajo de umbral destacados con su lista" (04 §4, RF-REP-010 CA1; BLK-F1-032 part 32d-2): the ones whose MET-045
/// <c>%Convenio</c> at the cut is red, with the workers of the scope that have not accepted the agreement in force. Pure: the rows already are the ones the
/// caller sees and that pass the filters.
/// </summary>
/// <remarks>
/// <para>
/// SUPUESTO: the threshold is the red of MET-045 in 04 (<c>&lt; 95 %</c>), compared on the exact parts (<c>accepted × 100 &lt; people × 95</c>), with no
/// rounding; 04 S-05 makes the semaphores configurable, but no policy carries them yet (proposed change to 04 and 06). The other semaphores of 04 §3.7
/// (MET-020, 041, 043, 044) are values of the report, not highlights: RF-REP-010 CA1 names only the agreement, and its list is of workers.
/// </para>
/// <para>
/// SUPUESTO: a work site is that of the row of each worker on the cut (the structure of the date, as every filter), so a worker counts in one work site.
/// The worst work sites go first (the lowest rate, then by id) and at most <see cref="MaxWorkSites"/> of them; all together list at most
/// <see cref="MaxWorkers"/> workers (one read of names, S16), and each says how many it has although they do not fit.
/// </para>
/// <para>
/// SUPUESTO: the enforceable date of each employer (RN-240, RN-243) is not weighed yet: before it 04 G6 asks for a neutral semaphore, so the report carries
/// the notice <c>EnforceabilityNotEvaluated</c> and the highlights stay informative (04 §1 principle 10).
/// </para>
/// </remarks>
internal static class RecordQualityHighlights
{
    /// <summary>The red of MET-045 in 04: a <c>%Convenio</c> under this percentage.</summary>
    public const int AgreementThresholdPercent = 95;

    /// <summary>The reason of a work site under <see cref="AgreementThresholdPercent"/>.</summary>
    public const string AgreementBelowThreshold = "AgreementBelowThreshold";

    /// <summary>The most workers all the highlights list (the most names Organization reads at once).</summary>
    public const int MaxWorkers = IOrganizationQueries.MaxEmployeeDisplayNames;

    /// <summary>The most work sites highlighted (the most names of work sites Organization reads at once).</summary>
    public const int MaxWorkSites = IOrganizationQueries.MaxWorkSiteNames;

    /// <summary>The work sites of <paramref name="rows"/> under the threshold at <paramref name="cut"/>, the worst first.</summary>
    /// <param name="rows">The rows of the report.</param>
    /// <param name="cut">The cut of MET-045 of the totals.</param>
    public static IReadOnlyList<ReportHighlight> Of(IEnumerable<FactRow> rows, LocalDate cut)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var under = rows
            .Where(row => row.Date == cut)
            .GroupBy(static row => row.WorkSiteId)
            .Select(site => (Site: site.Key, Rows: site.ToList(), Rate: RecordQualityMetrics.Calculate(site, cut).Agreement.AcceptedRate))
            .Where(static site => IsUnder(site.Rate))
            .OrderBy(static site => site.Rate.Value)
            .ThenBy(static site => site.Site)
            .Take(MaxWorkSites)
            .ToList();

        var room = MaxWorkers;
        List<ReportHighlight> highlights = [];
        foreach (var (site, siteRows, rate) in under)
        {
            // The same people as the denominator of MET-045 (R at the cut, once each), without the ones that accepted.
            List<ReportHighlightWorker> without =
            [
                .. siteRows
                    .Where(static row => MetricSets.InR(row) && row.AgreementStatus is { } status && status != AgreementStatus.Accepted)
                    .GroupBy(static row => row.Employee)
                    .Select(static person => new ReportHighlightWorker(person.Key, person.First().AgreementStatus!.Value))
                    .OrderBy(static worker => Urgency(worker.Status))
                    .ThenBy(static worker => worker.Employee.Value),
            ];
            List<ReportHighlightWorker> listed = [.. without.Take(room)];
            room -= listed.Count;
            highlights.Add(new ReportHighlight(site, rate, without.Count, listed));
        }

        return highlights;
    }

    /// <summary>Whether a <c>%Convenio</c> is under the threshold: false when it has no source or no people.</summary>
    public static bool IsUnder(MetricValue rate) =>
        rate is { IsAvailable: true, Numerator: { } accepted, Denominator: { } people } && people > 0 && accepted * 100 < people * AgreementThresholdPercent;

    // Without one first (they never accepted), then declined, then pending a new version (still tied to the previous one, RN-168).
    private static int Urgency(AgreementStatus status) => status switch
    {
        AgreementStatus.WithoutAgreement => 0,
        AgreementStatus.Declined => 1,
        _ => 2,
    };
}
