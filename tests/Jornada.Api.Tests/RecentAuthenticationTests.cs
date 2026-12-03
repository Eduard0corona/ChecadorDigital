using System.Globalization;
using System.Security.Claims;
using Jornada.Api.Auth;
using NodaTime;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The recent authentication of 05 §8.3 (<see cref="RecentAuthentication"/>): an <c>auth_time</c> of at most 10 minutes, read from the principal, failing
/// closed on anything else; and the challenge of 07 §1.3. The pipeline (the 401 with its header, before the idempotency) is covered by the integration
/// tests of <c>/role-assignments</c>.
/// </summary>
public sealed class RecentAuthenticationTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 3, 18, 0);

    [Theory]
    [InlineData(0, true)]
    [InlineData(599, true)]
    [InlineData(600, true)]
    [InlineData(601, false)]
    [InlineData(86_400, false)]
    [InlineData(-300, true)]
    [InlineData(-301, false)]
    public void An_authentication_counts_as_recent_for_ten_minutes_and_a_little_ahead_of_the_clock(int secondsAgo, bool recent) =>
        RecentAuthentication.IsRecent(Person(AuthTime(Now - Duration.FromSeconds(secondsAgo))), Now).ShouldBe(recent);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("-5")]
    [InlineData("1.5")]
    [InlineData("99999999999999999999")]
    [InlineData("9223372036854775807")]
    public void Without_a_number_of_seconds_the_authentication_is_not_recent(string? authTime) =>
        RecentAuthentication.IsRecent(Person(authTime), Now).ShouldBeFalse();

    [Fact]
    public void An_anonymous_principal_is_never_recent_even_with_the_claim()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity([new Claim("auth_time", AuthTime(Now))]));

        RecentAuthentication.IsRecent(anonymous, Now).ShouldBeFalse();
    }

    [Fact]
    public void The_challenge_is_the_one_of_07_with_the_window_in_seconds() =>
        RecentAuthentication.Challenge.ShouldBe("Bearer error=\"insufficient_user_authentication\", max_age=600");

    private static string AuthTime(Instant instant) => instant.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    private static ClaimsPrincipal Person(string? authTime) =>
        new(new ClaimsIdentity(authTime is null ? [new Claim("sub", "u")] : [new Claim("sub", "u"), new Claim("auth_time", authTime)], authenticationType: "Bearer"));
}
