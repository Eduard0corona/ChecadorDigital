using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>RN-162: the value in force of a punch is its original with the applied corrections, in the order of their resolution, and its flags.</summary>
public sealed class EffectiveValueTests
{
    private static readonly Instant SixPm = Instant.FromUtc(2027, 1, 15, 0, 0);

    private static readonly Instant Applied = Instant.FromUtc(2027, 1, 16, 15, 0);

    private static readonly PunchValue Original = new(PunchType.ClockOut, SixPm, null, Invalidated: false);

    [Fact]
    public void RF_COR_001_an_accepted_correction_from_18_00_to_19_00_gives_19_00_corrected_and_the_original_stays()
    {
        var effective = EffectiveValue.Of(Original, [Time(SixPm + Duration.FromHours(1), Applied)]);

        effective.Value.ShouldBe(Original with { At = SixPm + Duration.FromHours(1) });
        effective.Corrected.ShouldBeTrue();
        effective.Disputed.ShouldBeFalse();
        Original.At.ShouldBe(SixPm, "P-1: the original is never touched");
    }

    [Fact]
    public void Without_applied_corrections_the_value_is_the_original()
    {
        EffectiveValue.Of(Original, []).ShouldBe(new EffectivePunch(Original, Corrected: false, Disputed: false));
    }

    [Fact]
    public void The_corrections_apply_in_the_order_of_their_resolution_whatever_the_order_they_are_given()
    {
        var first = Time(SixPm + Duration.FromHours(1), Applied);
        var second = Time(SixPm + Duration.FromHours(2), Applied + Duration.FromDays(1));

        EffectiveValue.Of(Original, [second, first]).Value.At.ShouldBe(SixPm + Duration.FromHours(2));
        var tie = first with { CorrectionId = Guid.Parse("ffffffff-0000-7000-8000-000000000000"), OccurredAt = SixPm + Duration.FromHours(3) };
        EffectiveValue.Of(Original, [tie, first]).Value.At.ShouldBe(SixPm + Duration.FromHours(3), "the same instant: by id");
    }

    [Fact]
    public void Each_kind_changes_its_own_value()
    {
        EffectiveValue.Of(Original, [Correction(CorrectionKind.ChangeType, type: PunchType.BreakStart)]).Value.Type.ShouldBe(PunchType.BreakStart);
        EffectiveValue.Of(Original, [Correction(CorrectionKind.ReassignWorkdayDate, date: new LocalDate(2027, 1, 13))]).Value
            .ShouldBe(Original with { WorkdayDate = new LocalDate(2027, 1, 13) }, "RN-004: the date changes only by correction");
        EffectiveValue.Of(Original, [Correction(CorrectionKind.InvalidatePunch)]).Value.ShouldBe(Original with { Invalidated = true });
        var created = EffectiveValue.Of(Original, [Correction(CorrectionKind.AddPunch, type: PunchType.ClockOut, at: SixPm)]);
        created.Value.ShouldBe(Original, "the punch an AddPunch created has the proposed value as its original");
        created.Corrected.ShouldBeTrue("it exists by a correction");
    }

    [Fact]
    [Trait("TST", "TST-067")]
    public void A_value_resolved_by_the_employer_is_disputed_while_it_is_in_force()
    {
        var resolved = Time(SixPm + Duration.FromHours(1), Applied, employer: true);

        EffectiveValue.Of(Original, [resolved]).Disputed.ShouldBeTrue("RN-164");
        EffectiveValue.Of(Original, [resolved, Correction(CorrectionKind.ChangeType, type: PunchType.BreakStart, appliedAt: Applied + Duration.FromDays(1))])
            .Disputed.ShouldBeTrue("its time still comes from the dispute");
        EffectiveValue.Of(Original, [resolved, Time(SixPm + Duration.FromMinutes(30), Applied + Duration.FromDays(1))])
            .ShouldBe(new EffectivePunch(Original with { At = SixPm + Duration.FromMinutes(30) }, Corrected: true, Disputed: false), "the worker later agreed to another time");
        EffectiveValue.Of(Original, [Correction(CorrectionKind.InvalidatePunch, employer: true)]).Disputed.ShouldBeTrue();
        EffectiveValue.Of(Original, [Correction(CorrectionKind.ReassignWorkdayDate, date: new LocalDate(2027, 1, 13), employer: true)]).Disputed.ShouldBeTrue();
    }

    [Fact]
    public void An_applied_correction_without_a_value_of_its_kind_is_a_mistake_of_the_caller()
    {
        Should.Throw<ArgumentException>(() => EffectiveValue.Of(Original, [Correction(CorrectionKind.ChangeTime)]));
        Should.Throw<ArgumentException>(() => EffectiveValue.Of(Original, [Correction(CorrectionKind.ChangeType)]));
        Should.Throw<ArgumentException>(() => EffectiveValue.Of(Original, [Correction(CorrectionKind.ReassignWorkdayDate)]));
    }

    private static AppliedCorrection Time(Instant at, Instant appliedAt, bool employer = false) =>
        Correction(CorrectionKind.ChangeTime, at: at, appliedAt: appliedAt, employer: employer);

    private static AppliedCorrection Correction(
        CorrectionKind kind,
        PunchType? type = null,
        Instant? at = null,
        LocalDate? date = null,
        Instant? appliedAt = null,
        bool employer = false) =>
        new(Guid.Parse("0193c1d0-0000-7000-8000-00000000000a"), kind, type, at, date, employer, appliedAt ?? Applied);
}
