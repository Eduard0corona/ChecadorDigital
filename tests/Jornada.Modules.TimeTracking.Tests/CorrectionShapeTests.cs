using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>RN-160 on the shape of a proposal: each kind with its values, no proposed time after now, and a reassignment only to the day before or after.</summary>
public sealed class CorrectionShapeTests
{
    private static readonly LocalDate Day = new(2027, 1, 14);

    private static readonly Instant Now = Instant.FromUtc(2027, 1, 16, 15, 0);

    private static readonly Instant SixPm = Instant.FromUtc(2027, 1, 15, 0, 0);

    private static readonly Guid Punch = Guid.Parse("0193c1d0-4e5f-7a6b-8c7d-9e0f1a2b3c4d");

    [Fact]
    public void Each_kind_with_the_values_of_06_has_its_shape()
    {
        Errors(new(CorrectionKind.AddPunch, Day, null, PunchType.ClockOut, SixPm, null)).ShouldBeEmpty();
        Errors(new(CorrectionKind.ChangeTime, Day, Punch, null, SixPm, null)).ShouldBeEmpty();
        Errors(new(CorrectionKind.ChangeType, Day, Punch, PunchType.BreakEnd, null, null)).ShouldBeEmpty();
        Errors(new(CorrectionKind.InvalidatePunch, Day, Punch, null, null, null)).ShouldBeEmpty();
        Errors(new(CorrectionKind.ReassignWorkdayDate, Day, Punch, null, null, Day.PlusDays(1))).ShouldBeEmpty();
    }

    [Fact]
    public void A_value_the_kind_needs_is_required_and_one_it_does_not_use_is_refused()
    {
        Errors(new(CorrectionKind.AddPunch, Day, Punch, null, null, null)).Select(static error => error.Field).ShouldBe(
            [CorrectionShape.TargetField, CorrectionShape.TypeField, CorrectionShape.OccurredAtField],
            "an added punch corrects no punch and carries its type and its time");
        Errors(new(CorrectionKind.ChangeTime, Day, null, PunchType.ClockIn, SixPm, null)).Select(static error => error.Field)
            .ShouldBe([CorrectionShape.TargetField, CorrectionShape.TypeField], "a new time does not also change the type");
        Errors(new(CorrectionKind.ChangeType, Day, Punch, null, SixPm, null)).Select(static error => error.Field)
            .ShouldBe([CorrectionShape.TypeField, CorrectionShape.OccurredAtField]);
        Errors(new(CorrectionKind.InvalidatePunch, Day, Punch, PunchType.ClockIn, SixPm, Day)).Select(static error => error.Field)
            .ShouldBe([CorrectionShape.TypeField, CorrectionShape.OccurredAtField, CorrectionShape.WorkdayDateField]);
        Errors(new(CorrectionKind.ReassignWorkdayDate, Day, Punch, null, null, null)).Single()
            .ShouldBe(new ProposalError(CorrectionShape.WorkdayDateField, "Este tipo de corrección lo requiere."));
        Errors(new(CorrectionKind.ChangeTime, Day, Punch, PunchType.ClockOut, SixPm, null)).Single()
            .ShouldBe(new ProposalError(CorrectionShape.TypeField, "Este tipo de corrección no lo lleva."));
    }

    [Fact]
    public void The_proposed_time_is_not_after_now()
    {
        Errors(new(CorrectionKind.ChangeTime, Day, Punch, null, Now, null)).ShouldBeEmpty("CK_PunchCorrection_ProposedNotFuture: ≤ the proposal");
        Errors(new(CorrectionKind.AddPunch, Day, null, PunchType.ClockOut, Now + Duration.FromMilliseconds(1), null)).Single()
            .ShouldBe(new ProposalError(CorrectionShape.OccurredAtField, "La hora propuesta no puede ser posterior a la hora actual."));
    }

    [Fact]
    [Trait("TST", "TST-068")]
    public void RN_160_a_reassignment_goes_only_to_the_day_before_or_after_and_one_to_d_plus_2_is_rejected()
    {
        Errors(new(CorrectionKind.ReassignWorkdayDate, Day, Punch, null, null, Day.PlusDays(-1))).ShouldBeEmpty();
        Errors(new(CorrectionKind.ReassignWorkdayDate, Day, Punch, null, null, Day.PlusDays(2))).Single()
            .ShouldBe(new ProposalError(CorrectionShape.WorkdayDateField, "Solo puede reasignarse al día anterior o al siguiente de la jornada."));
        Errors(new(CorrectionKind.ReassignWorkdayDate, Day, Punch, null, null, Day)).Single().Field
            .ShouldBe(CorrectionShape.WorkdayDateField, "the same day is no reassignment");
        Errors(new(CorrectionKind.ReassignWorkdayDate, new LocalDate(2027, 2, 28), Punch, null, null, new LocalDate(2027, 3, 1)))
            .ShouldBeEmpty("days, not the day of the month");
    }

    [Fact]
    public void An_unknown_kind_is_a_mistake_of_the_caller()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => CorrectionShape.Uses((CorrectionKind)9));
    }

    private static IReadOnlyList<ProposalError> Errors(ProposedChange change) => CorrectionShape.Check(change, Now);
}
