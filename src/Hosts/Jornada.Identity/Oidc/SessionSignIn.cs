using System.Globalization;
using System.Security.Claims;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Jornada.Identity.Oidc;

/// <summary>
/// Opens the session of the identity provider with the claims the tokens need from it (05 §8.3): <c>auth_time</c>, when the person authenticated, and
/// <c>amr</c>, how. They live in the session, not in the cookie metadata, because a sliding cookie is re-issued without the person authenticating again.
/// The sign-in pages (part 2 of BLK-F0-006) call it once the credentials, and the second factor when it applies, are verified.
/// </summary>
internal sealed class SessionSignIn(SignInManager<JornadaUser> signInManager, TimeProvider timeProvider)
{
    /// <summary>Signs the person in.</summary>
    /// <param name="user">The verified account.</param>
    /// <param name="methods">The <c>amr</c> values (RFC 8176), e.g. <c>pwd</c>, <c>otp</c>, <c>hwk</c>, <c>mfa</c>.</param>
    public Task SignInAsync(JornadaUser user, params string[] methods)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(methods);
        var claims = new List<Claim>
        {
            new(Claims.AuthenticationTime, timeProvider.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
        };
        claims.AddRange(methods.Select(static method => new Claim(Claims.AuthenticationMethodReference, method)));
        return signInManager.SignInWithClaimsAsync(user, isPersistent: false, claims);
    }

    /// <summary>
    /// Carries <c>auth_time</c> and <c>amr</c> of the session over to the principal the security stamp validator re-creates: they describe the sign-in, and
    /// a principal rebuilt from the account alone would lose them (and with them the reauthentication of 05 §8.3).
    /// </summary>
    public static Task CarryOverAsync(SecurityStampRefreshingPrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.CurrentPrincipal is not { } current || context.NewPrincipal?.Identity is not ClaimsIdentity next)
        {
            return Task.CompletedTask;
        }

        foreach (var type in (string[])[Claims.AuthenticationTime, Claims.AuthenticationMethodReference])
        {
            foreach (var stale in next.FindAll(type).ToList())
            {
                next.RemoveClaim(stale);
            }

            next.AddClaims(current.FindAll(type).Select(static claim => new Claim(claim.Type, claim.Value, claim.ValueType)));
        }

        return Task.CompletedTask;
    }
}
