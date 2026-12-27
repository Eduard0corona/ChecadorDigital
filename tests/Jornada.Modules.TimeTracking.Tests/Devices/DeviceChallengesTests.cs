using Jornada.Modules.TimeTracking.Domain.Devices;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Devices;

/// <summary>The challenge of a binding: single use, five minutes, bound to the tenant and the user (07 API-Devices, SEC-015).</summary>
public sealed class DeviceChallengesTests
{
    private static readonly Guid Tenant = new("0193a000-0000-7000-8000-000000000001");
    private static readonly Guid User = new("0193a000-0000-7000-8000-000000000002");
    private static readonly Instant Issued = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly DeviceChallenge Fresh = new(new Guid("0193f2b0-1c2d-7e3f-8a9b-0c1d2e3f4a5b"), Tenant, User, Issued, null);

    [Fact]
    public void It_lives_five_minutes_and_has_256_random_bits()
    {
        DeviceChallenges.Lifetime.ShouldBe(Duration.FromMinutes(5));
        DeviceChallenges.ExpiresAt(Fresh).ShouldBe(Issued + Duration.FromMinutes(5));
        DeviceChallenges.NonceBytes.ShouldBe(32);
    }

    [Fact]
    public void The_caller_uses_it_from_its_issue_up_to_not_including_five_minutes_later()
    {
        DeviceChallenges.CanRedeem(Fresh, Tenant, User, Issued).ShouldBeNull();
        DeviceChallenges.CanRedeem(Fresh, Tenant, User, Issued + Duration.FromMinutes(5) - Duration.FromMilliseconds(1)).ShouldBeNull();
        DeviceChallenges.CanRedeem(Fresh, Tenant, User, Issued + Duration.FromMinutes(5)).ShouldBe(DeviceChallengeRefusal.Expired);
        DeviceChallenges.CanRedeem(Fresh, Tenant, User, Issued - Duration.FromMilliseconds(1)).ShouldBe(DeviceChallengeRefusal.Expired);
    }

    [Fact]
    public void Another_tenant_another_user_or_no_challenge_get_the_same_answer()
    {
        DeviceChallenges.CanRedeem(Fresh, Guid.NewGuid(), User, Issued).ShouldBe(DeviceChallengeRefusal.NotIssuedToCaller);
        DeviceChallenges.CanRedeem(Fresh, Tenant, Guid.NewGuid(), Issued).ShouldBe(DeviceChallengeRefusal.NotIssuedToCaller);
        DeviceChallenges.CanRedeem(null, Tenant, User, Issued).ShouldBe(DeviceChallengeRefusal.NotIssuedToCaller);
    }

    [Fact]
    public void It_is_used_once_and_whose_it_is_comes_before_whether_it_was_used_or_in_time()
    {
        var redeemed = Fresh with { RedeemedAt = Issued + Duration.FromSeconds(10) };
        var late = Issued + Duration.FromMinutes(10);

        DeviceChallenges.CanRedeem(redeemed, Tenant, User, Issued + Duration.FromSeconds(20)).ShouldBe(DeviceChallengeRefusal.AlreadyRedeemed);
        DeviceChallenges.CanRedeem(redeemed, Tenant, User, late).ShouldBe(DeviceChallengeRefusal.AlreadyRedeemed);
        DeviceChallenges.CanRedeem(redeemed, Tenant, Guid.NewGuid(), late).ShouldBe(DeviceChallengeRefusal.NotIssuedToCaller);
    }
}
