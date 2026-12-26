using Jornada.Modules.TimeTracking.Domain.Devices;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Devices;

/// <summary>The machine of a device (06 ENT-EmployeeDevice), who may end it, the self unlink (RF-MAR-006 CA3) and the revocation against a capture (SEC-018, RF-VER-013 CA2).</summary>
public sealed class DeviceStatusMachineTests
{
    private static readonly Instant BoundAt = Instant.FromUtc(2027, 1, 15, 15, 2, 30);
    private static readonly Instant RevokedAt = Instant.FromUtc(2027, 2, 1, 18, 0);

    public static TheoryData<string, string, string?> EveryStatusAndReason()
    {
        var data = new TheoryData<string, string, string?>
        {
            { "Active", "Replaced", "Replaced" },
            { "Active", "Lost", "Revoked" },
            { "Active", "AdminRevoked", "Revoked" },
            { "Active", "Termination", "Revoked" },
        };
        foreach (var from in new[] { "Revoked", "Replaced" })
        {
            foreach (var reason in Enum.GetNames<DeviceRevokedReason>())
            {
                data.Add(from, reason, null);
            }
        }

        return data;
    }

    [Fact]
    public void The_words_are_the_ones_of_06()
    {
        Enum.GetNames<DeviceStatus>().ShouldBe(["Active", "Revoked", "Replaced"]);
        Enum.GetNames<DeviceRevokedReason>().ShouldBe(["Replaced", "Lost", "AdminRevoked", "Termination"]);
    }

    [Theory]
    [MemberData(nameof(EveryStatusAndReason))]
    public void Only_an_active_device_ends_and_revoked_and_replaced_are_terminal(string from, string reason, string? to) =>
        (DeviceStatusMachine.Next(Enum.Parse<DeviceStatus>(from), Enum.Parse<DeviceRevokedReason>(reason))?.ToString()).ShouldBe(to);

    [Fact]
    public void One_transition_per_reason_and_none_leaves_a_device_as_it_was()
    {
        DeviceStatusMachine.Transitions.Select(static transition => transition.Reason).ShouldBe(Enum.GetValues<DeviceRevokedReason>(), ignoreOrder: true);
        DeviceStatusMachine.Transitions.ShouldAllBe(static transition => transition.From == DeviceStatus.Active && transition.To != DeviceStatus.Active);
    }

    [Fact]
    public void The_worker_unlinks_as_lost_HR_revokes_for_loss_or_another_reason_and_the_system_replaces_or_terminates()
    {
        string[] Given(DeviceRevoker actor) =>
            [.. Enum.GetValues<DeviceRevokedReason>().Where(reason => DeviceStatusMachine.MayGive(actor, reason)).Select(static reason => reason.ToString())];

        Given(DeviceRevoker.Worker).ShouldBe(["Lost"]);
        Given(DeviceRevoker.HumanResources).ShouldBe(["Lost", "AdminRevoked"]);
        Given(DeviceRevoker.System).ShouldBe(["Replaced", "Termination"]);
    }

    [Fact]
    public void The_worker_cannot_unlink_a_device_with_declared_pending_punches_nor_one_that_is_not_active()
    {
        DeviceStatusMachine.SelfRevoke(DeviceStatus.Active, 0).ShouldBeNull();
        DeviceStatusMachine.SelfRevoke(DeviceStatus.Active, 1).ShouldBe(SelfRevokeRefusal.PendingPunches);
        DeviceStatusMachine.SelfRevoke(DeviceStatus.Revoked, 0).ShouldBe(SelfRevokeRefusal.NotActive);
        DeviceStatusMachine.SelfRevoke(DeviceStatus.Replaced, 4).ShouldBe(SelfRevokeRefusal.NotActive);
        Should.Throw<ArgumentOutOfRangeException>(() => DeviceStatusMachine.SelfRevoke(DeviceStatus.Active, -1));
    }

    [Theory]
    [InlineData("Revoked")]
    [InlineData("Replaced")]
    public void A_capture_before_the_revocation_is_accepted_with_the_signal_and_one_at_or_after_it_is_an_attempt(string status)
    {
        var device = Enum.Parse<DeviceStatus>(status);

        DeviceStatusMachine.AtCapture(device, BoundAt, RevokedAt, RevokedAt - Duration.FromMilliseconds(1)).ShouldBe(DeviceAtCapture.RevokedAfterCapture);
        DeviceStatusMachine.AtCapture(device, BoundAt, RevokedAt, RevokedAt).ShouldBe(DeviceAtCapture.RevokedBeforeCapture);
        DeviceStatusMachine.AtCapture(device, BoundAt, RevokedAt, RevokedAt + Duration.FromDays(1)).ShouldBe(DeviceAtCapture.RevokedBeforeCapture);
    }

    [Fact]
    public void An_active_device_adds_nothing_and_one_that_ended_needs_its_instant()
    {
        DeviceStatusMachine.AtCapture(DeviceStatus.Active, BoundAt, null, RevokedAt).ShouldBe(DeviceAtCapture.Active);
        Should.Throw<ArgumentException>(() => DeviceStatusMachine.AtCapture(DeviceStatus.Revoked, BoundAt, null, RevokedAt));
    }

    [Theory]
    [InlineData("Active")]
    [InlineData("Revoked")]
    [InlineData("Replaced")]
    public void A_capture_before_the_binding_is_classified_apart_and_one_at_the_binding_is_inside_it(string status)
    {
        var device = Enum.Parse<DeviceStatus>(status);
        var revokedAt = device == DeviceStatus.Active ? (Instant?)null : RevokedAt;
        var inside = device == DeviceStatus.Active ? DeviceAtCapture.Active : DeviceAtCapture.RevokedAfterCapture;

        DeviceStatusMachine.AtCapture(device, BoundAt, revokedAt, BoundAt - Duration.FromMilliseconds(1)).ShouldBe(DeviceAtCapture.BeforeBinding);
        DeviceStatusMachine.AtCapture(device, BoundAt, revokedAt, BoundAt - Duration.FromDays(400)).ShouldBe(DeviceAtCapture.BeforeBinding);
        DeviceStatusMachine.AtCapture(device, BoundAt, revokedAt, BoundAt).ShouldBe(inside);
    }

    [Fact]
    public void A_device_that_stopped_before_it_was_bound_is_a_bug_of_the_caller()
    {
        Should.Throw<ArgumentException>(() =>
            DeviceStatusMachine.AtCapture(DeviceStatus.Revoked, BoundAt, BoundAt - Duration.FromMilliseconds(1), BoundAt));
    }
}
