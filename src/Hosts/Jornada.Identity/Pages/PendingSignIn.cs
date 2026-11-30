using System.Security.Claims;
using Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace Jornada.Identity.Pages;

/// <summary>
/// The pending sign-in between the password and the second factor (Identity's short-lived cookie <c>__Host-jornada-2fa</c>), bound to the security stamp
/// the account had when the password was verified. Anything that changes the stamp ends every pending sign-in of the account: a new password, the factor
/// turned on, and above all a new authenticator key for an enrolment, so a pending sign-in opened before (perhaps with a leaked password) never sees nor
/// enrols the key that another sign-in is enrolling (SEC-024).
/// </summary>
internal sealed class PendingSignIn(UserManager<JornadaUser> users)
{
    private const string StampClaim = "jornada_stamp";

    /// <summary>Opens the pending sign-in of the account, with its current stamp.</summary>
    public async Task SignInAsync(HttpContext context, JornadaUser user)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(user);
        var pending = new ClaimsIdentity(IdentityConstants.TwoFactorUserIdScheme);
        pending.AddClaim(new Claim(ClaimTypes.Name, user.Id.ToString()));
        pending.AddClaim(new Claim(StampClaim, SecurityStampHash.Of(await users.GetSecurityStampAsync(user).ConfigureAwait(false))));
        await context.SignInAsync(IdentityConstants.TwoFactorUserIdScheme, new ClaimsPrincipal(pending)).ConfigureAwait(false);
    }

    /// <summary>The account of the pending sign-in, or null when there is none or its stamp changed since.</summary>
    public async Task<JornadaUser?> UserAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme).ConfigureAwait(false);
        if (!result.Succeeded
            || result.Principal.FindFirstValue(ClaimTypes.Name) is not { Length: > 0 } id
            || result.Principal.FindFirstValue(StampClaim) is not { Length: > 0 } stamp
            || await users.FindByIdAsync(id).ConfigureAwait(false) is not { } user)
        {
            return null;
        }

        return SecurityStampHash.Of(await users.GetSecurityStampAsync(user).ConfigureAwait(false)) == stamp ? user : null;
    }
}
