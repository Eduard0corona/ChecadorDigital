using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Devices;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Devices;

/// <summary>The decision of a binding and the signals of a bound device (RF-VER-013, SEC-022; 07 <c>POST /devices</c>; 06 §3.6.1).</summary>
public sealed class DeviceBindingTests
{
    private static readonly Guid Old = new("0193c1e2-1111-7222-8333-944455566677");
    private static readonly Guid Older = new("0193c1e2-2222-7222-8333-944455566677");
    private static readonly Instant BoundAt = Instant.FromUtc(2027, 1, 15, 15, 2, 30);

    private static DeviceBindingPolicy One(DeviceChangeApproval approval = DeviceChangeApproval.Automatic) => new(1, approval);

    [Fact]
    public void The_defaults_are_one_device_and_a_change_approved_by_HR()
    {
        DeviceBindingPolicy.Default.ShouldBe(new DeviceBindingPolicy(1, DeviceChangeApproval.HrApproval));
    }

    [Fact]
    public void The_first_device_binds_with_no_change_and_no_approval()
    {
        DeviceBinding.Decide(One(DeviceChangeApproval.HrApproval), [], null, otpVerified: true).ShouldBe(new DeviceBindingDecision(null, null, false, false));
    }

    [Fact]
    public void No_binding_without_a_fresh_OTP_the_first_one_included()
    {
        DeviceBinding.Decide(One(), [], null, otpVerified: false).Refusal.ShouldBe(DeviceBindingRefusal.ReauthenticationRequired);
        DeviceBinding.Decide(One(), [new(Old, DeviceStatus.Active)], Old, otpVerified: false).Refusal.ShouldBe(DeviceBindingRefusal.ReauthenticationRequired);
    }

    [Fact]
    public void At_the_limit_without_a_device_to_replace_the_client_learns_it_before_the_OTP()
    {
        var decision = DeviceBinding.Decide(One(), [new(Old, DeviceStatus.Active)], null, otpVerified: false);

        decision.Refusal.ShouldBe(DeviceBindingRefusal.DeviceLimitReached);
        decision.Binds.ShouldBeFalse();
    }

    [Theory]
    [InlineData("Automatic", false)]
    [InlineData("HrApproval", true)]
    public void Replacing_the_active_device_is_a_change_approved_as_the_policy_says(string approval, bool requiresHr)
    {
        var decision = DeviceBinding.Decide(One(Enum.Parse<DeviceChangeApproval>(approval)), [new(Old, DeviceStatus.Active), new(Older, DeviceStatus.Replaced)], Old, true);

        decision.ShouldBe(new DeviceBindingDecision(null, Old, true, requiresHr));
        decision.Binds.ShouldBeTrue();
    }

    [Fact]
    public void Only_an_active_device_of_the_worker_can_be_replaced_and_that_is_checked_first()
    {
        var devices = new ExistingDevice[] { new(Old, DeviceStatus.Active), new(Older, DeviceStatus.Revoked) };

        DeviceBinding.Decide(One(), devices, Older, false).Refusal.ShouldBe(DeviceBindingRefusal.ReplacedDeviceNotActive);
        DeviceBinding.Decide(One(), devices, Guid.NewGuid(), false).Refusal.ShouldBe(DeviceBindingRefusal.ReplacedDeviceNotActive);
        DeviceBinding.Decide(One(), [], Old, true).Refusal.ShouldBe(DeviceBindingRefusal.ReplacedDeviceNotActive);
    }

    [Fact]
    public void Below_the_limit_a_second_device_binds_as_a_change_and_may_still_replace_one()
    {
        var policy = new DeviceBindingPolicy(2, DeviceChangeApproval.Automatic);
        var devices = new ExistingDevice[] { new(Old, DeviceStatus.Active) };

        DeviceBinding.Decide(policy, devices, null, true).ShouldBe(new DeviceBindingDecision(null, null, true, false));
        DeviceBinding.Decide(policy, devices, Old, true).ShouldBe(new DeviceBindingDecision(null, Old, true, false));
        DeviceBinding.Decide(policy, [new(Old, DeviceStatus.Active), new(Older, DeviceStatus.Active)], null, true).Refusal
            .ShouldBe(DeviceBindingRefusal.DeviceLimitReached);
    }

    [Fact]
    public void A_lowered_limit_revokes_nobody_but_a_new_binding_must_leave_the_worker_within_it()
    {
        var devices = new ExistingDevice[] { new(Old, DeviceStatus.Active), new(Older, DeviceStatus.Active) };

        DeviceBinding.Decide(One(), devices, Old, true).Refusal.ShouldBe(DeviceBindingRefusal.DeviceLimitReached);
    }

    [Theory]
    [InlineData("Revoked", "Automatic", false)]
    [InlineData("Replaced", "HrApproval", true)]
    public void A_worker_whose_only_devices_were_unlinked_binds_without_replacing_but_it_is_still_a_change(string status, string approval, bool requiresHr) =>
        DeviceBinding.Decide(One(Enum.Parse<DeviceChangeApproval>(approval)), [new(Old, Enum.Parse<DeviceStatus>(status))], null, true)
            .ShouldBe(new DeviceBindingDecision(null, null, true, requiresHr));

    [Fact]
    public void A_device_listed_twice_or_a_limit_below_one_is_a_bug_of_the_caller()
    {
        Should.Throw<ArgumentException>(() => DeviceBinding.Decide(One(), [new(Old, DeviceStatus.Active), new(Old, DeviceStatus.Revoked)], null, true));
        Should.Throw<ArgumentOutOfRangeException>(() => DeviceBinding.Decide(new DeviceBindingPolicy(0, DeviceChangeApproval.Automatic), [], null, true));
    }

    [Fact]
    public void A_first_device_with_a_proven_hardware_key_adds_no_signal()
    {
        var device = new BoundDeviceFacts(DeviceKeyStorage.StrongBox, AttestationResult.Verified, BoundAt, IsChange: false, RequiresHrApproval: false, HrDecidedAt: null);

        DeviceBinding.Signals(device, BoundAt).ShouldBeEmpty();
        DeviceBinding.Signals(device with { AttestationResult = AttestationResult.Partial }, BoundAt).ShouldBeEmpty();
        DeviceBinding.Signals(device with { AttestationResult = AttestationResult.NotAvailable }, BoundAt).ShouldBeEmpty();
    }

    [Fact]
    public void A_software_key_adds_weak_key_storage_and_a_failed_attestation_device_integrity_failed_with_the_severities_of_06()
    {
        var device = new BoundDeviceFacts(DeviceKeyStorage.Software, AttestationResult.Failed, BoundAt, IsChange: false, RequiresHrApproval: false, HrDecidedAt: null);

        DeviceBinding.Signals(device, BoundAt + Duration.FromDays(90)).ShouldBe(
            [new RiskSignal(RiskSignalCode.WeakKeyStorage, Severity.Low), new RiskSignal(RiskSignalCode.DeviceIntegrityFailed, Severity.Medium)]);
    }

    [Fact]
    public void An_automatic_change_adds_new_device_for_24_hours_after_the_binding()
    {
        var device = new BoundDeviceFacts(DeviceKeyStorage.TEE, AttestationResult.Verified, BoundAt, IsChange: true, RequiresHrApproval: false, HrDecidedAt: null);
        var newDevice = new RiskSignal(RiskSignalCode.NewDevice, Severity.Medium);

        DeviceBinding.Signals(device, BoundAt).ShouldBe([newDevice]);
        DeviceBinding.Signals(device, BoundAt + Duration.FromHours(24) - Duration.FromMilliseconds(1)).ShouldBe([newDevice]);
        DeviceBinding.Signals(device, BoundAt + Duration.FromHours(24)).ShouldBeEmpty();
    }

    [Fact]
    public void A_change_waiting_for_HR_keeps_new_device_past_the_24_hours_after_the_other_signals()
    {
        var device = new BoundDeviceFacts(DeviceKeyStorage.Software, AttestationResult.Failed, BoundAt, IsChange: true, RequiresHrApproval: true, HrDecidedAt: null);

        DeviceBinding.Signals(device, BoundAt + Duration.FromDays(30)).Select(static signal => signal.Code).ShouldBe(
            [RiskSignalCode.WeakKeyStorage, RiskSignalCode.DeviceIntegrityFailed, RiskSignalCode.NewDevice]);
    }

    [Fact]
    public void A_capture_made_while_HR_had_not_decided_keeps_new_device_when_it_syncs_after_the_decision()
    {
        var decidedAt = BoundAt + Duration.FromDays(3);
        var device = new BoundDeviceFacts(DeviceKeyStorage.TEE, AttestationResult.Verified, BoundAt, IsChange: true, RequiresHrApproval: true, HrDecidedAt: decidedAt);
        var newDevice = new RiskSignal(RiskSignalCode.NewDevice, Severity.Medium);

        DeviceBinding.Signals(device, BoundAt + Duration.FromDays(2)).ShouldBe([newDevice]);
        DeviceBinding.Signals(device, decidedAt - Duration.FromMilliseconds(1)).ShouldBe([newDevice]);
        DeviceBinding.Signals(device, decidedAt).ShouldBeEmpty();
        DeviceBinding.Signals(device, decidedAt + Duration.FromDays(30)).ShouldBeEmpty();
    }

    [Fact]
    public void An_approval_inside_the_first_day_does_not_shorten_the_24_hours()
    {
        var device = new BoundDeviceFacts(
            DeviceKeyStorage.TEE, AttestationResult.Verified, BoundAt, IsChange: true, RequiresHrApproval: true, HrDecidedAt: BoundAt + Duration.FromHours(1));

        DeviceBinding.Signals(device, BoundAt + Duration.FromHours(2)).Select(static signal => signal.Code).ShouldBe([RiskSignalCode.NewDevice]);
        DeviceBinding.Signals(device, BoundAt + Duration.FromHours(24)).ShouldBeEmpty();
    }

    [Fact]
    public void A_capture_before_the_binding_is_not_a_new_device_but_keeps_the_signals_of_the_device()
    {
        var device = new BoundDeviceFacts(DeviceKeyStorage.Software, AttestationResult.Verified, BoundAt, IsChange: true, RequiresHrApproval: true, HrDecidedAt: null);

        DeviceBinding.Signals(device, BoundAt - Duration.FromMilliseconds(1)).Select(static signal => signal.Code).ShouldBe([RiskSignalCode.WeakKeyStorage]);
        DeviceBinding.Signals(device, BoundAt).Select(static signal => signal.Code).ShouldBe([RiskSignalCode.WeakKeyStorage, RiskSignalCode.NewDevice]);
    }

    [Fact]
    public void A_decision_of_HR_on_a_change_that_needed_none_or_before_the_binding_is_a_bug_of_the_caller()
    {
        var automatic = new BoundDeviceFacts(DeviceKeyStorage.TEE, AttestationResult.Verified, BoundAt, IsChange: true, RequiresHrApproval: false, HrDecidedAt: BoundAt);
        var early = automatic with { RequiresHrApproval = true, HrDecidedAt = BoundAt - Duration.FromMilliseconds(1) };

        Should.Throw<ArgumentException>(() => DeviceBinding.Signals(automatic, BoundAt));
        Should.Throw<ArgumentException>(() => DeviceBinding.Signals(early, BoundAt));
    }
}
