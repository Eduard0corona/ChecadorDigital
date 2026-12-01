using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Jornada.Identity.Security;

/// <summary>
/// The passkeys of an account whose second factor is off are not a factor yet, and none of them may become one later (SEC-024): a passkey saved by an
/// enrolment that failed afterwards (perhaps of someone else who knew the password) would otherwise start to count when the person turns on any factor.
/// The sign-in that leads to an enrolment removes them, as it renews the key of the app, and both enrolments remove every other one right before the factor
/// turns on, so at that moment only the passkey created by that same request remains.
/// </summary>
internal static class EnrolmentPasskeys
{
    /// <summary>Removes the passkeys of the account except <paramref name="keep"/>; fails as soon as one removal fails.</summary>
    public static async Task<IdentityResult> RemoveAllExceptAsync(UserManager<JornadaUser> users, JornadaUser user, UserPasskeyInfo? keep = null)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(user);
        foreach (var passkey in await users.GetPasskeysAsync(user).ConfigureAwait(false))
        {
            if (keep is not null && passkey.CredentialId.AsSpan().SequenceEqual(keep.CredentialId))
            {
                continue;
            }

            var removed = await users.RemovePasskeyAsync(user, passkey.CredentialId).ConfigureAwait(false);
            if (!removed.Succeeded)
            {
                return removed;
            }
        }

        return IdentityResult.Success;
    }
}
