using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Corrections;

/// <summary>The value of a punch that the calculation reads (RN-162): its type, its time, the workday a correction gave it and whether it was invalidated.</summary>
/// <param name="Type">Its type.</param>
/// <param name="At">Its time: the trusted time of the original.</param>
/// <param name="WorkdayDate">The workday a <c>ReassignWorkdayDate</c> gave it; null while the calculation assigns it (RN-004).</param>
/// <param name="Invalidated">Whether an <c>InvalidatePunch</c> took it out of the calculation.</param>
internal readonly record struct PunchValue(PunchType Type, Instant At, LocalDate? WorkdayDate, bool Invalidated);

/// <summary>A correction of a punch that changes its value in force: <c>Accepted</c> or <c>EmployerResolved</c> (RN-162).</summary>
/// <param name="CorrectionId">Its id.</param>
/// <param name="Kind">What it changes.</param>
/// <param name="Type">The type it gives (<c>AddPunch</c>, <c>ChangeType</c>).</param>
/// <param name="OccurredAt">The time it gives (<c>AddPunch</c>, <c>ChangeTime</c>).</param>
/// <param name="WorkdayDate">The workday it gives (<c>ReassignWorkdayDate</c>).</param>
/// <param name="EmployerResolved">Whether HR resolved it without the agreement of the worker (RN-164).</param>
/// <param name="AppliedAt">When it changed status to one that applies it (06 <c>AppliedAtUtc</c>): the order of RN-162.</param>
internal sealed record AppliedCorrection(
    Guid CorrectionId,
    CorrectionKind Kind,
    PunchType? Type,
    Instant? OccurredAt,
    LocalDate? WorkdayDate,
    bool EmployerResolved,
    Instant AppliedAt);

/// <summary>The value in force of a punch and its flags (RN-162).</summary>
/// <param name="Value">The original with the applied corrections.</param>
/// <param name="Corrected">Whether an applied correction changed it, or created it (<c>Corrected</c>).</param>
/// <param name="Disputed">Whether a value in force comes from a correction resolved by the employer (<c>Disputed</c>, RN-164).</param>
internal readonly record struct EffectivePunch(PunchValue Value, bool Corrected, bool Disputed);

/// <summary>
/// RN-162: <c>valor_vigente(punch) = original</c> with the <c>Accepted</c> and <c>EmployerResolved</c> corrections applied in the order of their resolution.
/// Pure: the original never changes (P-1), and a correction pending, rejected, without response or withdrawn changes nothing (RN-165, INV-05). The punch an
/// <c>AddPunch</c> created has that correction among its applied ones: its original is the proposed value, and it is corrected.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> RN-162 marks a punch <c>Disputed</c> "si alguna <c>EmployerResolved</c> afecta el valor vigente". A value resolved by the employer and
/// later changed again by a correction the worker accepted no longer comes from the dispute: the punch is disputed only while one of its values in force
/// (type, time, workday, invalidation) comes from an <c>EmployerResolved</c>.
/// </remarks>
internal static class EffectiveValue
{
    /// <summary>The value in force of a punch.</summary>
    /// <param name="original">Its original value: the punch as it was recorded.</param>
    /// <param name="applied">Its applied corrections, in any order.</param>
    /// <exception cref="ArgumentException">An applied correction lacks a value of its kind.</exception>
    public static EffectivePunch Of(PunchValue original, IEnumerable<AppliedCorrection> applied)
    {
        ArgumentNullException.ThrowIfNull(applied);
        var value = original;
        bool corrected = false, typeDisputed = false, timeDisputed = false, dateDisputed = false, invalidationDisputed = false;
        foreach (var correction in applied.OrderBy(static correction => correction.AppliedAt).ThenBy(static correction => correction.CorrectionId))
        {
            corrected = true;
            var (_, type, time, date) = CorrectionShape.Uses(correction.Kind);
            if (type)
            {
                value = value with { Type = Required(correction.Type) };
                typeDisputed = correction.EmployerResolved;
            }

            if (time)
            {
                value = value with { At = Required(correction.OccurredAt) };
                timeDisputed = correction.EmployerResolved;
            }

            if (date)
            {
                value = value with { WorkdayDate = Required(correction.WorkdayDate) };
                dateDisputed = correction.EmployerResolved;
            }

            if (correction.Kind == CorrectionKind.InvalidatePunch)
            {
                value = value with { Invalidated = true };
                invalidationDisputed = correction.EmployerResolved;
            }
        }

        return new EffectivePunch(value, corrected, typeDisputed || timeDisputed || dateDisputed || invalidationDisputed);
    }

    private static T Required<T>(T? value)
        where T : struct => value ?? throw new ArgumentException("An applied correction carries every value of its kind.", nameof(value));
}
