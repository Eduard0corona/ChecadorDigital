using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Corrections;

/// <summary>What a correction proposes (06 ENT-PunchCorrection, 07 <c>POST /corrections</c>): its kind, its workday, the punch and the proposed values.</summary>
/// <param name="Kind">What it changes.</param>
/// <param name="WorkdayDate">The workday it corrects.</param>
/// <param name="TargetPunchId">The punch it corrects; null only for <see cref="CorrectionKind.AddPunch"/>.</param>
/// <param name="Type">The proposed type: <see cref="CorrectionKind.AddPunch"/> and <see cref="CorrectionKind.ChangeType"/>.</param>
/// <param name="OccurredAt">The proposed time: <see cref="CorrectionKind.AddPunch"/> and <see cref="CorrectionKind.ChangeTime"/>.</param>
/// <param name="ProposedWorkdayDate">The proposed workday: <see cref="CorrectionKind.ReassignWorkdayDate"/>.</param>
internal sealed record ProposedChange(
    CorrectionKind Kind,
    LocalDate WorkdayDate,
    Guid? TargetPunchId,
    PunchType? Type,
    Instant? OccurredAt,
    LocalDate? ProposedWorkdayDate);

/// <summary>A field of the proposal that RN-160 refuses, by its name in 07, with its message in es-MX.</summary>
/// <param name="Field">The field in the body of 07 (<c>targetPunchId</c>, <c>proposed.occurredAt</c>…).</param>
/// <param name="Message">What is wrong with it.</param>
internal readonly record struct ProposalError(string Field, string Message);

/// <summary>
/// RN-160 on the shape of a proposal, pure, as the check constraints of 06 (<c>CK_PunchCorrection_Shape</c>, <c>CK_PunchCorrection_ProposedNotFuture</c>):
/// each kind carries the values it changes; the proposed time is not after now; and <c>ReassignWorkdayDate</c> goes only to the day before or after.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 06 asks each kind only for the values it needs. A value the kind does not use is refused here instead of being ignored: a
/// <c>ChangeTime</c> that also carries a type would read as two changes, and the worker accepts exactly what they see (RN-161).
/// </remarks>
internal static class CorrectionShape
{
    /// <summary>The name of the punch in the body of 07.</summary>
    public const string TargetField = "targetPunchId";

    /// <summary>The name of the proposed type in the body of 07.</summary>
    public const string TypeField = "proposed.punchType";

    /// <summary>The name of the proposed time in the body of 07.</summary>
    public const string OccurredAtField = "proposed.occurredAt";

    /// <summary>The name of the proposed workday in the body of 07.</summary>
    public const string WorkdayDateField = "proposed.workdayDate";

    /// <summary>The errors of <paramref name="change"/>; empty when it has the shape of its kind.</summary>
    /// <param name="change">What is proposed.</param>
    /// <param name="now">The trusted time of the proposal (06 <c>ProposedAtUtc</c>).</param>
    public static IReadOnlyList<ProposalError> Check(ProposedChange change, Instant now)
    {
        ArgumentNullException.ThrowIfNull(change);
        var (target, type, time, date) = Uses(change.Kind);
        var errors = new List<ProposalError>();
        Expect(errors, TargetField, change.TargetPunchId is not null, target);
        Expect(errors, TypeField, change.Type is not null, type);
        Expect(errors, OccurredAtField, change.OccurredAt is not null, time);
        Expect(errors, WorkdayDateField, change.ProposedWorkdayDate is not null, date);
        if (time && change.OccurredAt is { } at && at > now)
        {
            errors.Add(new(OccurredAtField, "La hora propuesta no puede ser posterior a la hora actual."));
        }

        if (date && change.ProposedWorkdayDate is { } proposed && Math.Abs(Period.Between(change.WorkdayDate, proposed, PeriodUnits.Days).Days) != 1)
        {
            errors.Add(new(WorkdayDateField, "Solo puede reasignarse al día anterior o al siguiente de la jornada."));
        }

        return errors;
    }

    /// <summary>Which values a kind carries: the punch, the type, the time and the workday (06 <c>CK_PunchCorrection_Shape</c>).</summary>
    public static (bool Target, bool Type, bool Time, bool WorkdayDate) Uses(CorrectionKind kind) => kind switch
    {
        CorrectionKind.AddPunch => (false, true, true, false),
        CorrectionKind.ChangeTime => (true, false, true, false),
        CorrectionKind.ChangeType => (true, true, false, false),
        CorrectionKind.InvalidatePunch => (true, false, false, false),
        CorrectionKind.ReassignWorkdayDate => (true, false, false, true),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A kind of 06 ENT-PunchCorrection."),
    };

    private static void Expect(List<ProposalError> errors, string field, bool present, bool used)
    {
        if (used && !present)
        {
            errors.Add(new(field, "Este tipo de corrección lo requiere."));
        }
        else if (!used && present)
        {
            errors.Add(new(field, "Este tipo de corrección no lo lleva."));
        }
    }
}
