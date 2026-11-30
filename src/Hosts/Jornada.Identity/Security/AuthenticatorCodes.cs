using System.Globalization;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Jornada.Identity.Security;

/// <summary>
/// Checks a code of the authenticator app (RFC 6238) and refuses one already accepted while it is still valid: Identity accepts a code for a few 30-second
/// steps around now and keeps no record, so an observed code could be replayed.
/// </summary>
internal sealed class AuthenticatorCodes(UserManager<JornadaUser> users, TimeProvider timeProvider)
{
    private const string Provider = "Jornada";
    private const string LastCodeName = "LastAuthenticatorCode";

    // Longer than the window in which Identity accepts a code.
    private static readonly TimeSpan ReuseWindow = TimeSpan.FromMinutes(5);

    /// <summary>Whether the code is valid now and was not used before; an accepted code is remembered.</summary>
    public async Task<bool> VerifyAsync(JornadaUser user, string typed)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(typed);
        var code = new string([.. typed.Where(char.IsAsciiDigit)]);
        var now = timeProvider.GetUtcNow();
        if (await WasUsedAsync(user, code, now).ConfigureAwait(false)
            || !await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code).ConfigureAwait(false))
        {
            return false;
        }

        await users.SetAuthenticationTokenAsync(user, Provider, LastCodeName, code + "|" + now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))
            .ConfigureAwait(false);
        return true;
    }

    private async Task<bool> WasUsedAsync(JornadaUser user, string code, DateTimeOffset now)
    {
        var last = await users.GetAuthenticationTokenAsync(user, Provider, LastCodeName).ConfigureAwait(false);
        return last?.Split('|') is [var usedCode, var usedAt]
            && usedCode == code
            && long.TryParse(usedAt, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && now - DateTimeOffset.FromUnixTimeSeconds(seconds) < ReuseWindow;
    }
}
