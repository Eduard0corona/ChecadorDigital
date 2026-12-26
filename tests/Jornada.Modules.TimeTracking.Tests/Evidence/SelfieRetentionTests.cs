using Jornada.Modules.TimeTracking.Domain.Evidence;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Evidence;

/// <summary>How long a selfie is kept (D27, 06 <c>PunchEvidence.RetainUntilUtc</c>, 08 §8).</summary>
public sealed class SelfieRetentionTests
{
    private static readonly Instant Capture = Instant.FromUtc(2026, 12, 26, 15, 30);

    [Fact]
    public void R_selfie_is_90_days_by_default_and_30_to_180_are_allowed()
    {
        (SelfieRetention.DefaultDays, SelfieRetention.MinDays, SelfieRetention.MaxDays).ShouldBe((90, 30, 180));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(90)]
    [InlineData(180)]
    public void The_photo_is_kept_from_the_capture_for_the_days_of_the_policy(int days)
    {
        SelfieRetention.RetainUntil(Capture, days).ShouldBe(Capture + Duration.FromDays(days));
    }

    [Theory]
    [InlineData(29)]
    [InlineData(181)]
    [InlineData(0)]
    [InlineData(-90)]
    public void A_policy_outside_30_to_180_days_is_refused(int days)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => SelfieRetention.RetainUntil(Capture, days));
    }

    [Fact]
    public void A_hold_only_extends_the_retention_to_the_latest_of_all_and_never_shortens_it()
    {
        var until = SelfieRetention.RetainUntil(Capture, 90);
        var later = until + Duration.FromDays(10);

        SelfieRetention.Extend(until, []).ShouldBe(SelfieKeptUntil.At(until));
        SelfieRetention.Extend(until, [until - Duration.FromDays(60)]).ShouldBe(SelfieKeptUntil.At(until));
        SelfieRetention.Extend(until, [later, until + Duration.FromDays(3), until - Duration.FromDays(1)]).ShouldBe(SelfieKeptUntil.At(later));
        SelfieRetention.Extend(until, [until + Duration.Epsilon]).Until.ShouldBe(until + Duration.Epsilon);
        SelfieRetention.Extend(until, [later]).IsWithoutEnd.ShouldBeFalse();
    }

    [Fact]
    public void An_open_hold_without_an_end_date_keeps_the_photo_without_end_and_no_end_is_invented_for_it()
    {
        var until = SelfieRetention.RetainUntil(Capture, 90);

        var kept = SelfieRetention.Extend(until, [until + Duration.FromDays(10), null, until - Duration.FromDays(1)]);

        kept.ShouldBe(SelfieKeptUntil.WithoutEnd);
        kept.IsWithoutEnd.ShouldBeTrue();
        kept.Until.ShouldBeNull();
        SelfieRetention.Extend(until, [null]).ShouldBe(SelfieKeptUntil.WithoutEnd);
        SelfieRetention.IsKept(kept, until + Duration.FromDays(36_500)).ShouldBeTrue();
        default(SelfieKeptUntil).ShouldBe(SelfieKeptUntil.WithoutEnd);
    }

    [Fact]
    public void The_retain_until_instant_is_the_first_at_which_the_photo_is_no_longer_kept()
    {
        var until = SelfieRetention.RetainUntil(Capture, 90);

        SelfieRetention.IsKept(until, until - Duration.Epsilon).ShouldBeTrue();
        SelfieRetention.IsKept(until, until).ShouldBeFalse();
        SelfieRetention.IsKept(SelfieKeptUntil.At(until), until - Duration.Epsilon).ShouldBeTrue();
        SelfieRetention.IsKept(SelfieKeptUntil.At(until), until).ShouldBeFalse();
    }
}
