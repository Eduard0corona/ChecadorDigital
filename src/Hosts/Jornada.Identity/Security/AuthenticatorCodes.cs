using System.Globalization;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Jornada.Identity.Security;

/// <summary>
/// Checks a code of the authenticator app (RFC 6238) and accepts each code once: Identity accepts a code for a few 30-second steps around now and keeps
/// no record, so an observed code could be replayed. Every code accepted in the window is remembered (not just the last one: a code A stays valid after a
/// newer code B), and the record is saved with the concurrency stamp of the account, so of two requests with the same code at once only one is accepted.
/// </summary>
internal sealed class AuthenticatorCodes(UserManager<JornadaUser> users, TimeProvider timeProvider)
{
    private const string Provider = "Jornada";
    private const string UsedCodesName = "UsedAuthenticatorCodes";

    // Longer than the window in which Identity accepts a code.
    private static readonly TimeSpan ReuseWindow = TimeSpan.FromMinutes(5);

    /// <summary>Whether the code is valid now and was not accepted before; an accepted code is remembered.</summary>
    public async Task<bool> VerifyAsync(JornadaUser user, string typed)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(typed);
        var code = new string([.. typed.Where(char.IsAsciiDigit)]);
        var now = timeProvider.GetUtcNow();
        var used = Parse(await users.GetAuthenticationTokenAsync(user, Provider, UsedCodesName).ConfigureAwait(false))
            .Where(entry => now - entry.At < ReuseWindow)
            .ToList();
        if (used.Exists(entry => entry.Code == code)
            || !await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code).ConfigureAwait(false))
        {
            return false;
        }

        used.Add((code, now));
        var saved = await users.SetAuthenticationTokenAsync(user, Provider, UsedCodesName, Format(used)).ConfigureAwait(false);
        return saved.Succeeded;
    }

    private static IEnumerable<(string Code, DateTimeOffset At)> Parse(string? value) =>
        (value ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(static entry => entry.Split('|'))
            .Where(static parts => parts.Length == 2 && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .Select(static parts => (parts[0], DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture))));

    private static string Format(IEnumerable<(string Code, DateTimeOffset At)> used) =>
        string.Join(';', used.Select(static entry => entry.Code + "|" + entry.At.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
}
