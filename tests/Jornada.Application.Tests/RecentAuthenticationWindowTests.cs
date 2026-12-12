using System.Globalization;
using System.Security.Claims;
using Jornada.Application.Authorization;
using NodaTime;
using Shouldly;

namespace Jornada.Application.Tests;

/// <summary>
/// The one rule of the recent authentication (05 §8.3) that the host and the modules share (<see cref="RecentAuthenticationWindow"/>; BLK-F1-019 part 19e-1,
/// <c>Correction.reauth_on_accept</c>): when the person authenticated, from <c>auth_time</c>, and whether that is within 10 minutes, failing closed.
/// </summary>
public sealed class RecentAuthenticationWindowTests
{
    private static readonly Instant Now = Instant.FromUtc(2027, 1, 16, 2, 5);

    [Fact]
    public void The_time_of_the_authentication_is_the_auth_time_of_an_authenticated_person()
    {
        var at = Instant.FromUtc(2027, 1, 16, 2, 0);

        RecentAuthenticationWindow.AuthenticatedAt(Person(at.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))).ShouldBe(at);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("-5")]
    [InlineData("1.5")]
    [InlineData("9223372036854775807")]
    public void Without_a_number_of_seconds_an_Instant_holds_there_is_no_time(string? authTime) =>
        RecentAuthenticationWindow.AuthenticatedAt(Person(authTime)).ShouldBeNull();

    [Fact]
    public void An_anonymous_principal_has_no_time_even_with_the_claim() =>
        RecentAuthenticationWindow.AuthenticatedAt(new ClaimsPrincipal(new ClaimsIdentity([new Claim("auth_time", "1800000000")]))).ShouldBeNull();

    [Theory]
    [InlineData(0, true)]
    [InlineData(600, true)]
    [InlineData(601, false)]
    [InlineData(-300, true)]
    [InlineData(-301, false)]
    public void An_authentication_is_recent_for_ten_minutes_and_a_little_ahead_of_the_clock(int secondsAgo, bool recent) =>
        RecentAuthenticationWindow.IsRecent(Now - Duration.FromSeconds(secondsAgo), Now).ShouldBe(recent);

    [Fact]
    public void Without_the_time_of_the_authentication_it_is_never_recent() => RecentAuthenticationWindow.IsRecent(null, Now).ShouldBeFalse();

    [Fact]
    public void The_challenge_says_the_window_in_seconds() =>
        RecentAuthenticationWindow.Challenge.ShouldBe("Bearer error=\"insufficient_user_authentication\", max_age=600");

    private static ClaimsPrincipal Person(string? authTime) =>
        new(new ClaimsIdentity(authTime is null ? [new Claim("sub", "u")] : [new Claim("sub", "u"), new Claim("auth_time", authTime)], authenticationType: "Bearer"));
}
