using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The employer an attempt without a labour relation in force is chained under (<c>InactiveEmployment</c>, RF-MAR-001 CA3): every entry of the chain names
/// one, the leaf of its daily Merkle root (05 §5.4, 06 ENT-LedgerEntry <c>EmployerId</c>), and the attempt has none in force.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (PREGUNTA ABIERTA Q8 of the note): the relation nearest the attempt. After a termination (or between two relations), the last one that
/// started by the date of the attempt: the one the worker was terminated from. Before the first hire, the first one. The date is the one of the instant in
/// the zone of the latest adscription started by then (the first one, before any), as <c>GetPunchContextAsync</c> reads it. Every worker has a relation and
/// an adscription from their hire (BLK-F1-002), so only a worker the tenant does not have gives null.
/// </remarks>
internal static class AttemptEmployer
{
    /// <summary>The employer of the relation nearest <paramref name="instant"/>, or null without any relation or adscription.</summary>
    public static Guid? Of(EmployeePlacements placements, Instant instant)
    {
        ArgumentNullException.ThrowIfNull(placements);
        if (placements.Employments.Count == 0 || placements.Adscriptions.Count == 0)
        {
            return null;
        }

        var dated = placements.Adscriptions
            .Select(adscription => new DatedAdscription(adscription, instant.InZone(JornadaTzdb.Provider[adscription.TimeZone]).Date))
            .ToList();
        var date = (dated.Where(static item => item.Adscription.ValidFrom <= item.Date).MaxBy(static item => item.Adscription.ValidFrom)
                    ?? dated.MinBy(static item => item.Adscription.ValidFrom)!).Date;
        var relation = placements.Employments.Where(period => period.HireDate <= date).MaxBy(static period => period.HireDate)
                       ?? placements.Employments.MinBy(static period => period.HireDate)!;
        return relation.EmployerId;
    }

    private sealed record DatedAdscription(AdscriptionPeriod Adscription, LocalDate Date);
}
