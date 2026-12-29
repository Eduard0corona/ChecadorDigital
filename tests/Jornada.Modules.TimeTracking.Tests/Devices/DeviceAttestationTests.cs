using Jornada.Modules.TimeTracking.Domain.Devices;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Devices;

/// <summary>The verdict of an attestation, the key storage the server trusts and the offline window it gives (05 §6.1, §6.6; SEC-015; 08 RR-12; D25, D60).</summary>
public sealed class DeviceAttestationTests
{
    [Fact]
    public void The_words_are_the_ones_of_06()
    {
        Enum.GetNames<DevicePlatform>().ShouldBe(["Android", "iOS"]);
        Enum.GetNames<DeviceKeyStorage>().ShouldBe(["StrongBox", "TEE", "SecureEnclave", "Software"]);
        Enum.GetNames<AttestationResult>().ShouldBe(["Verified", "Partial", "Failed", "NotAvailable"]);
    }

    [Theory]
    [InlineData("", "NotAvailable")]
    [InlineData("NotAvailable", "NotAvailable")]
    [InlineData("NotAvailable,NotAvailable", "NotAvailable")]
    [InlineData("Passed", "Verified")]
    [InlineData("Passed,Passed", "Verified")]
    [InlineData("Passed,NotAvailable", "Partial")]
    [InlineData("NotAvailable,Passed", "Partial")]
    [InlineData("Failed", "Failed")]
    [InlineData("Passed,Failed", "Failed")]
    [InlineData("NotAvailable,Failed", "Failed")]
    public void A_failed_check_fails_all_passed_verify_and_no_check_is_never_a_success(string checks, string result) =>
        DeviceAttestation.Combine([.. checks.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<AttestationCheck>)]).ToString().ShouldBe(result);

    [Theory]
    [InlineData("Android", "StrongBox", true)]
    [InlineData("Android", "TEE", true)]
    [InlineData("Android", "Software", true)]
    [InlineData("Android", "SecureEnclave", false)]
    [InlineData("iOS", "SecureEnclave", true)]
    [InlineData("iOS", "Software", true)]
    [InlineData("iOS", "StrongBox", false)]
    [InlineData("iOS", "TEE", false)]
    public void Each_platform_holds_only_its_own_storages(string platform, string storage, bool fits) =>
        DeviceAttestation.Fits(Enum.Parse<DevicePlatform>(platform), Enum.Parse<DeviceKeyStorage>(storage)).ShouldBe(fits);

    [Theory]
    [InlineData("Android", "StrongBox", "StrongBox", "StrongBox")]
    [InlineData("Android", "StrongBox", "TEE", "TEE")]
    [InlineData("Android", "TEE", "StrongBox", "TEE")]
    [InlineData("Android", "TEE", "TEE", "TEE")]
    [InlineData("Android", "TEE", null, "Software")]
    [InlineData("Android", "StrongBox", "Software", "Software")]
    [InlineData("Android", "Software", "TEE", "Software")]
    [InlineData("iOS", "SecureEnclave", "SecureEnclave", "SecureEnclave")]
    [InlineData("iOS", "SecureEnclave", null, "Software")]
    [InlineData("iOS", "Software", null, "Software")]
    public void The_server_trusts_the_weaker_of_the_claim_and_the_proof_and_software_without_proof(string platform, string declared, string? proven, string trusted) =>
        DeviceAttestation.Trusted(Enum.Parse<DevicePlatform>(platform), Enum.Parse<DeviceKeyStorage>(declared), proven is null ? null : Enum.Parse<DeviceKeyStorage>(proven))
            .ToString().ShouldBe(trusted);

    [Fact]
    public void A_storage_the_platform_cannot_hold_is_refused_whether_declared_or_proven()
    {
        Should.Throw<ArgumentException>(() => DeviceAttestation.Trusted(DevicePlatform.iOS, DeviceKeyStorage.StrongBox, null));
        Should.Throw<ArgumentException>(() => DeviceAttestation.Trusted(DevicePlatform.Android, DeviceKeyStorage.TEE, DeviceKeyStorage.SecureEnclave));
    }

    [Theory]
    [InlineData("Software", 72, 24)]
    [InlineData("Software", 168, 24)]
    [InlineData("Software", 24, 24)]
    [InlineData("Software", 12, 12)]
    [InlineData("StrongBox", 72, 72)]
    [InlineData("TEE", 168, 168)]
    [InlineData("SecureEnclave", 1, 1)]
    public void A_software_key_gets_24_hours_at_most_and_a_hardware_key_the_window_of_the_company(string storage, int policyHours, int hours) =>
        DeviceAttestation.OfflineWindow(Enum.Parse<DeviceKeyStorage>(storage), policyHours).ShouldBe(Duration.FromHours(hours));

    [Fact]
    public void The_window_of_the_company_stays_within_1_and_168_hours()
    {
        DeviceAttestation.MaxOfflineWindowHours.ShouldBe(168, "D25: 7 days");
        Should.Throw<ArgumentOutOfRangeException>(() => DeviceAttestation.OfflineWindow(DeviceKeyStorage.TEE, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => DeviceAttestation.OfflineWindow(DeviceKeyStorage.TEE, 169));
    }
}
