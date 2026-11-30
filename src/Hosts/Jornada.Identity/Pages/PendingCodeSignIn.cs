using System.Globalization;
using Jornada.Identity.Security;
using Microsoft.AspNetCore.DataProtection;

namespace Jornada.Identity.Pages;

/// <summary>
/// The pending sign-in with a code, between "Correo o celular" and the code (UX-130): a short protected cookie (<c>__Host-jornada-code</c>) with what the
/// person typed and when the last code was asked for. It exists for any identifier, with or without an account, so the next page and its "Reenviar código"
/// behave the same for both (SEC-027, no enumeration); the identifier never travels in a URL, where logs would keep it.
/// </summary>
internal sealed class PendingCodeSignIn(IDataProtectionProvider protection, TimeProvider timeProvider)
{
    /// <summary>The name of the cookie.</summary>
    public const string CookieName = "__Host-jornada-code";

    /// <summary>How long the pending sign-in lasts: enough for a few codes, then the person starts again.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly IDataProtector protector = protection.CreateProtector("Jornada.Identity.PendingCodeSignIn.v1");

    /// <summary>Starts (or restarts, after a new code) the pending sign-in of the identifier.</summary>
    public void Begin(HttpContext context, SignInIdentifier identifier)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(identifier);
        var payload = string.Join(
            '|',
            timeProvider.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            identifier.Channel.ToString(),
            identifier.Value);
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

    /// <summary>The identifier and the time of its last code, or null when there is no pending sign-in or it expired.</summary>
    public (SignInIdentifier Identifier, DateTimeOffset RequestedAt)? Read(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Request.Cookies.TryGetValue(CookieName, out var cookie) || string.IsNullOrEmpty(cookie))
        {
            return null;
        }

        string payload;
        try
        {
            payload = protector.Unprotect(cookie);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }

        var parts = payload.Split('|', 3);
        if (parts.Length != 3
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || !Enum.TryParse<CodeChannel>(parts[1], out var channel))
        {
            return null;
        }

        var requestedAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return timeProvider.GetUtcNow() - requestedAt < Lifetime ? (new SignInIdentifier(parts[2], channel), requestedAt) : null;
    }

    /// <summary>Ends the pending sign-in.</summary>
    public static void End(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, Path = "/", SameSite = SameSiteMode.Strict });
    }
}
