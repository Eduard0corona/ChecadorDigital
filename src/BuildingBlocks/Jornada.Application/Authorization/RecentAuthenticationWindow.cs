using System.Globalization;
using System.Security.Claims;
using NodaTime;

namespace Jornada.Application.Authorization;

/// <summary>
/// The recent authentication of 05 §8.3 and 07 §2.2, one rule for the host and the modules: an authentication counts as recent for
/// <see cref="Window"/> after its <c>auth_time</c> (the claim of OpenID Connect Core §2, in the access token and in the session of the web). The host
/// applies it to the operations that always ask for it; a module applies it where a policy decides (RN-162: <c>correction.reauth_on_accept</c>).
/// </summary>
public static class RecentAuthenticationWindow
{
    /// <summary>The claim of OpenID Connect Core §2 with the time of the authentication, in seconds since the epoch.</summary>
    public const string AuthenticationTimeClaim = "auth_time";

    /// <summary>05 §8.3: an authentication counts as recent for 10 minutes (exports, sensitive data, changes of rules, accepting a correction).</summary>
    public static readonly Duration Window = Duration.FromMinutes(10);

    /// <summary>
    /// SUPUESTO: an <c>auth_time</c> ahead of the clock of the API by more than this does not count (the default clock skew of the validation of tokens).
    /// The issuer signs it, so it is not forged; a clock of the issuer far ahead would otherwise make an authentication recent for that long.
    /// </summary>
    public static readonly Duration ClockSkew = Duration.FromMinutes(5);

    /// <summary>The challenge of 07 §1.3: the error of RFC 9470 and the maximum age, in seconds, of the authentication the operation accepts.</summary>
    public static readonly string Challenge = $"Bearer error=\"insufficient_user_authentication\", max_age={(long)Window.TotalSeconds}";

    /// <summary>
    /// When the person authenticated, from <c>auth_time</c>; null for an anonymous principal, without the claim, or with one that is not a number of
    /// seconds an <see cref="Instant"/> can hold.
    /// </summary>
    public static Instant? AuthenticatedAt(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true
            && long.TryParse(user.FindFirst(AuthenticationTimeClaim)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && seconds <= Instant.MaxValue.ToUnixTimeSeconds()
                ? Instant.FromUnixTimeSeconds(seconds)
                : null;
    }

    /// <summary>
    /// Whether an authentication at <paramref name="authenticatedAt"/> is recent at <paramref name="now"/>: at most <see cref="Window"/> old and at most
    /// <see cref="ClockSkew"/> ahead. Without the time it is not: the check fails closed.
    /// </summary>
    public static bool IsRecent(Instant? authenticatedAt, Instant now)
    {
        if (authenticatedAt is not { } at)
        {
            return false;
        }

        var age = now - at;
        return age <= Window && age >= -ClockSkew;
    }
}
