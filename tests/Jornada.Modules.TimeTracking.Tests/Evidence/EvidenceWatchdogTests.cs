using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Evidence;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Evidence;

/// <summary>When <c>EvidenceNotReceived</c> is due and when a photo arrived late (RN-143, D35, 06 §3.6.1; the predicates of TST-082, whose job, chained
/// signal and races are of a later part).</summary>
public sealed class EvidenceWatchdogTests
{
    private static readonly Instant Capture = Instant.FromUtc(2026, 12, 26, 15, 30);

    [Fact]
    public void Evidence_not_received_is_due_strictly_after_the_offline_window_plus_7_days()
    {
        var window = Duration.FromHours(72);
        var due = EvidenceWatchdog.DueAt(Capture, window);

        due.ShouldBe(Capture + Duration.FromHours(72) + Duration.FromDays(7));
        EvidenceWatchdog.NotReceived(true, EvidenceStatus.AwaitingUpload, Capture, window, due).ShouldBeNull();
        EvidenceWatchdog.NotReceived(true, EvidenceStatus.AwaitingUpload, Capture, window, due + Duration.Epsilon)
            .ShouldBe(new RiskSignal(RiskSignalCode.EvidenceNotReceived, Severity.Medium));
    }

    [Fact]
    public void A_photo_stored_after_the_deadline_arrived_late_and_one_stored_at_the_deadline_is_on_time()
    {
        var window = Duration.FromHours(72);
        var due = EvidenceWatchdog.DueAt(Capture, window);

        EvidenceWatchdog.ArrivedLate(Capture, Capture, window).ShouldBeFalse();
        EvidenceWatchdog.ArrivedLate(due, Capture, window).ShouldBeFalse();
        EvidenceWatchdog.ArrivedLate(due + Duration.Epsilon, Capture, window).ShouldBeTrue();
        EvidenceWatchdog.ArrivedLate(due + Duration.FromDays(30), Capture, Duration.FromHours(168)).ShouldBeTrue();
        Should.Throw<ArgumentOutOfRangeException>(() => EvidenceWatchdog.ArrivedLate(due, Capture, Duration.FromHours(169)));
    }

    [Theory]
    [InlineData(true, nameof(EvidenceStatus.AwaitingUpload), true)]
    [InlineData(true, nameof(EvidenceStatus.HashMismatch), true)]
    [InlineData(true, nameof(EvidenceStatus.Stored), false)]
    [InlineData(true, nameof(EvidenceStatus.Reencoded), false)]
    [InlineData(true, nameof(EvidenceStatus.Deleted), false)]
    [InlineData(false, nameof(EvidenceStatus.AwaitingUpload), false)]
    [InlineData(false, nameof(EvidenceStatus.HashMismatch), false)]
    public void Only_a_required_photo_that_has_not_arrived_is_chased(bool required, string status, bool due)
    {
        var late = Capture + Duration.FromDays(30);

        (EvidenceWatchdog.NotReceived(required, Enum.Parse<EvidenceStatus>(status), Capture, Duration.FromHours(72), late) is not null).ShouldBe(due);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(168, true)]
    [InlineData(0, false)]
    [InlineData(169, false)]
    public void The_offline_window_is_the_one_the_policy_allows_from_1_to_168_hours(int hours, bool allowed)
    {
        var window = Duration.FromHours(hours);

        if (allowed)
        {
            EvidenceWatchdog.DueAt(Capture, window).ShouldBe(Capture + window + EvidenceWatchdog.Grace);
        }
        else
        {
            Should.Throw<ArgumentOutOfRangeException>(() => EvidenceWatchdog.DueAt(Capture, window));
            Should.Throw<ArgumentOutOfRangeException>(() => EvidenceWatchdog.NotReceived(true, EvidenceStatus.AwaitingUpload, Capture, window, Capture));
        }

        Should.Throw<ArgumentOutOfRangeException>(() => EvidenceWatchdog.DueAt(Capture, Duration.FromHours(1) - Duration.Epsilon));
        Should.Throw<ArgumentOutOfRangeException>(() => EvidenceWatchdog.DueAt(Capture, Duration.FromHours(168) + Duration.Epsilon));
    }
}
