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
}
