namespace Jornada.Identity.Activation;

/// <summary>
/// The verified ticket between the authorization endpoint and the activation page (05 §8.4 step 3): a short cookie (<c>__Host-jornada-activation</c>) with
/// the ticket as <see cref="ActivationTickets"/> issued it (already protected and dated), so the ticket travels in the <c>login_hint</c> of the app and never
/// again in a URL, where logs would keep it. <c>SameSite=Lax</c> and not <c>Strict</c>: the redirect chain starts in the app (a cross-site navigation), and a
/// strict cookie would not reach the page; the form of the page carries its antiforgery token.
/// </summary>
internal static class PendingActivation
{
    /// <summary>The name of the cookie.</summary>
    public const string CookieName = "__Host-jornada-activation";

    /// <summary>The ticket lasts 15 minutes once verified; the cookie never outlives it.</summary>
    public static readonly TimeSpan Lifetime = ActivationTickets.VerifiedLifetime;

    /// <summary>Keeps the verified ticket for the activation page.</summary>
    public static void Begin(HttpContext context, string ticket)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrEmpty(ticket);
        context.Response.Cookies.Append(CookieName, ticket, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            MaxAge = Lifetime,
            IsEssential = true,
        });
    }

    /// <summary>The kept ticket, still unchecked (the activation verifies it), or null.</summary>
    public static string? Read(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request.Cookies.TryGetValue(CookieName, out var ticket) && !string.IsNullOrEmpty(ticket) ? ticket : null;
    }

    /// <summary>Ends the pending activation.</summary>
    public static void End(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, Path = "/", SameSite = SameSiteMode.Lax });
    }
}
