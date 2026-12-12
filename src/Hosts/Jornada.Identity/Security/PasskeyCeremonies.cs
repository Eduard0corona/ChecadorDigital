using System.Globalization;
using System.Security.Cryptography;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

namespace Jornada.Identity.Security;

/// <summary>
/// The two WebAuthn ceremonies of a passkey as the second factor (SEC-024: TOTP or passkeys; 05 §8.3): creating one during the enrolment and using one
/// after the password. The checks are those of ASP.NET Core Identity (<see cref="IPasskeyHandler{TUser}"/>: challenge, origin, RP ID, signature, user
/// verification required); this class keeps the state between the options and the answer of the browser.
/// </summary>
/// <remarks>
/// <see cref="SignInManager{TUser}"/> keeps that state in the cookie of the pending sign-in and replaces it, which would end the pending sign-in bound to the
/// security stamp (<c>PendingSignIn</c>); and its passkey sign-in skips the second factor and records <c>amr</c> = <c>pwd</c>. Here the state lives in its own
/// short protected cookie (<c>__Host-jornada-passkey</c>), bound to the account and the ceremony, and it is spent by the first answer: an answer replayed,
/// or meant for another account, finds no state. The checks of the account here (state, user of the result) repeat those of Identity on purpose (defense
/// in depth): through the pages they cannot fail alone.
/// </remarks>
internal sealed class PasskeyCeremonies(
    IPasskeyHandler<JornadaUser> handler,
    UserManager<JornadaUser> users,
    IDataProtectionProvider protection,
    TimeProvider timeProvider)
{
    /// <summary>The name of the cookie with the state of the ceremony.</summary>
    public const string CookieName = "__Host-jornada-passkey";

    /// <summary>How long the person has to answer the authenticator (the timeout Identity suggests to the browser is 5 minutes too).</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private const string Creation = "create";
    private const string Request = "get";

    private readonly IDataProtector protector = protection.CreateProtector("Jornada.Identity.PasskeyCeremony.v1");

    /// <summary>The options of <c>navigator.credentials.create()</c> for a new passkey of the account.</summary>
    public async Task<string> CreationOptionsAsync(HttpContext context, JornadaUser user)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(user);

        // The name the authenticator shows in its list of accounts: the e-mail of the person, or the user name of an account without one.
        var name = await users.GetEmailAsync(user).ConfigureAwait(false) ?? await users.GetUserNameAsync(user).ConfigureAwait(false) ?? user.Id.ToString();
        var result = await handler.MakeCreationOptionsAsync(new PasskeyUserEntity { Id = user.Id.ToString(), Name = name, DisplayName = name }, context)
            .ConfigureAwait(false);
        Store(context, Creation, user, result.AttestationState);
        return result.CreationOptionsJson;
    }

    /// <summary>The new passkey when the answer of the browser is valid for these options and this account; null otherwise.</summary>
    public async Task<UserPasskeyInfo?> AttestAsync(HttpContext context, JornadaUser user, string credentialJson)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(user);
        if (Take(context, Creation, user) is not { } state)
        {
            return null;
        }

        var result = await handler.PerformAttestationAsync(new PasskeyAttestationContext
        {
            HttpContext = context,
            CredentialJson = credentialJson,
            AttestationState = state,
        }).ConfigureAwait(false);
        return result.Succeeded && result.UserEntity.Id == user.Id.ToString() ? result.Passkey : null;
    }

    /// <summary>The options of <c>navigator.credentials.get()</c> for the passkeys of the account.</summary>
    public async Task<string> RequestOptionsAsync(HttpContext context, JornadaUser user)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(user);
        var result = await handler.MakeRequestOptionsAsync(user, context).ConfigureAwait(false);
        Store(context, Request, user, result.AssertionState);
        return result.RequestOptionsJson;
    }

    /// <summary>The passkey used, with its new signature counter, when the answer is valid for these options and belongs to this account; null otherwise.</summary>
    public async Task<UserPasskeyInfo?> AssertAsync(HttpContext context, JornadaUser user, string credentialJson)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(user);
        if (Take(context, Request, user) is not { } state)
        {
            return null;
        }

        var result = await handler.PerformAssertionAsync(new PasskeyAssertionContext
        {
            HttpContext = context,
            CredentialJson = credentialJson,
            AssertionState = state,
        }).ConfigureAwait(false);
        return result.Succeeded && result.User.Id == user.Id ? result.Passkey : null;
    }

    private void Store(HttpContext context, string ceremony, JornadaUser user, string? state)
    {
        var payload = string.Join(
            '|',
            ceremony,
            user.Id.ToString("D", CultureInfo.InvariantCulture),
            timeProvider.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            state ?? string.Empty);
        context.Response.Cookies.Append(CookieName, protector.Protect(payload), new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            MaxAge = Lifetime,
            IsEssential = true,
        });
    }

    // The state of the ceremony, spent on the first read whatever its content.
    private string? Take(HttpContext context, string ceremony, JornadaUser user)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var cookie) || string.IsNullOrEmpty(cookie))
        {
            return null;
        }

        context.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, Path = "/", SameSite = SameSiteMode.Strict });
        string payload;
        try
        {
            payload = protector.Unprotect(cookie);
        }
        catch (CryptographicException)
        {
            return null;
        }

        var parts = payload.Split('|', 4);
        return parts.Length == 4
            && parts[0] == ceremony
            && parts[1] == user.Id.ToString("D", CultureInfo.InvariantCulture)
            && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && timeProvider.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(seconds) < Lifetime
            && parts[3].Length > 0
                ? parts[3]
                : null;
    }
}
