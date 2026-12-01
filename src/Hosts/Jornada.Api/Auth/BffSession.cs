using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace Jornada.Api.Auth;

/// <summary>
/// The life of a session of the BFF after its sign-in: 12 hours at most (05 §8.2), and a check with Jornada.Identity when its access token expires (every
/// 15 minutes of use): the refresh succeeds only while the account is active, its membership in the tenant too and its security stamp unchanged (SEC-026),
/// so a disabled account, a revoked membership or a new password ends the web session within that time. A session that cannot be confirmed ends.
/// </summary>
internal static class BffSession
{
    /// <summary>The item with the start of the session (Unix seconds).</summary>
    public const string StartedItem = "jornada_started";

    // A refresh some seconds before the access token expires, so a request does not reach the API with a token about to expire.
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(30);

    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var now = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
        if (!context.Properties.Items.TryGetValue(StartedItem, out var started)
            || !long.TryParse(started, NumberStyles.None, CultureInfo.InvariantCulture, out var startedSeconds)
            || now - DateTimeOffset.FromUnixTimeSeconds(startedSeconds) >= BffAuthentication.AbsoluteTimeout)
        {
            await EndAsync(context).ConfigureAwait(false);
            return;
        }

        if (DateTimeOffset.TryParse(context.Properties.GetTokenValue("expires_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expiresAt)
            && now < expiresAt - RefreshMargin)
        {
            return;
        }

        var tokens = context.HttpContext.RequestServices.GetRequiredService<BffTokens>();
        if (context.Properties.GetTokenValue("refresh_token") is not { Length: > 0 } refreshToken
            || await tokens.RefreshAsync(refreshToken, context.HttpContext.RequestAborted).ConfigureAwait(false) is not { } refreshed)
        {
            await EndAsync(context).ConfigureAwait(false);
            return;
        }

        context.Properties.UpdateTokenValue("access_token", refreshed.AccessToken);
        context.Properties.UpdateTokenValue("refresh_token", refreshed.RefreshToken);
        context.Properties.UpdateTokenValue("expires_at", refreshed.ExpiresAt.ToString("o", CultureInfo.InvariantCulture));
        context.ShouldRenew = true;
    }

    private static async Task EndAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(BffAuthentication.CookieScheme).ConfigureAwait(false);
    }
}

/// <summary>The tokens refreshed for a session: the new access and refresh tokens and when the access token expires.</summary>
internal sealed record RefreshedTokens(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt);

/// <summary>
/// The calls of the BFF to the token and revocation endpoints of Jornada.Identity, with the credentials of its client and the backchannel of its OIDC
/// handler. A refresh token is good for one use (SEC-026: a reuse revokes its whole family), and a page sends several requests at once with the same
/// cookie: the refreshes of one session are serialized and the answer is remembered for a minute, so the requests that arrive with the old cookie get the
/// same new tokens instead of reusing the spent refresh token.
/// </summary>
/// <remarks>
/// SUPUESTO: one instance of the API, or affinity of the session to its instance (ARR affinity in App Service). Two instances refreshing the same session at
/// once would reuse the refresh token, which revokes the family: the session ends (it fails closed) and the person signs in again.
/// </remarks>
internal sealed class BffTokens(IOptionsMonitor<OpenIdConnectOptions> oidc, TimeProvider timeProvider)
{
    private const int Stripes = 64;

    private static readonly TimeSpan Remembered = TimeSpan.FromMinutes(1);

    // Striped locks: the refreshes of a session take the lock of its refresh token, and the number of locks never grows.
    private readonly SemaphoreSlim[] _locks = [.. Enumerable.Range(0, Stripes).Select(static _ => new SemaphoreSlim(1, 1))];
    private readonly Dictionary<string, (RefreshedTokens Tokens, DateTimeOffset Until)> _recent = new(StringComparer.Ordinal);

    /// <summary>The new tokens, or null when Jornada.Identity refuses the refresh token or cannot be reached.</summary>
    public async Task<RefreshedTokens?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var (key, stripe) = Identify(refreshToken);
        var gate = _locks[stripe];
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = timeProvider.GetUtcNow();
            lock (_recent)
            {
                if (_recent.TryGetValue(key, out var remembered) && remembered.Until > now)
                {
                    return remembered.Tokens;
                }
            }

            var refreshed = await RequestRefreshAsync(refreshToken, now, cancellationToken).ConfigureAwait(false);
            if (refreshed is not null)
            {
                lock (_recent)
                {
                    foreach (var stale in _recent.Where(entry => entry.Value.Until <= now).Select(static entry => entry.Key).ToList())
                    {
                        _recent.Remove(stale);
                    }

                    _recent[key] = (refreshed, now + Remembered);
                }
            }

            return refreshed;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// The key of a refresh token in the remembered answers (its SHA-256, never the token) and its lock. The lock comes from the first byte of the hash, so
    /// every one of the stripes is used: a hexadecimal character would only reach 16 of them, and a slow refresh would hold up a sixteenth of all sessions.
    /// </summary>
    internal static (string Key, int Stripe) Identify(string refreshToken)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken));
        return (Convert.ToHexString(hash), hash[0] % Stripes);
    }

    /// <summary>Revokes the refresh token, and with it its family (07 §3: the sign-out revokes the refresh). Whether Jornada.Identity confirmed it.</summary>
    public async Task<bool> RevokeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var options = oidc.Get(BffAuthentication.OidcScheme);
        if (options.ConfigurationManager is null)
        {
            return false;
        }

        try
        {
            var configuration = await options.ConfigurationManager.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Post, configuration.RevocationEndpoint)
            {
                Content = Form(options, new() { ["token"] = refreshToken, ["token_type_hint"] = "refresh_token" }),
            };
            using var response = await options.Backchannel.SendAsync(request, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception exception) when (IsProviderFailure(exception, cancellationToken))
        {
            return false;
        }
    }

    private async Task<RefreshedTokens?> RequestRefreshAsync(string refreshToken, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var options = oidc.Get(BffAuthentication.OidcScheme);
        if (options.ConfigurationManager is null)
        {
            return null;
        }

        try
        {
            var configuration = await options.ConfigurationManager.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Post, configuration.TokenEndpoint)
            {
                Content = Form(options, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken }),
            };
            using var response = await options.Backchannel.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false));
            var root = json.RootElement;
            return root.TryGetProperty("access_token", out var access) && access.GetString() is { Length: > 0 } accessToken
                && root.TryGetProperty("refresh_token", out var refresh) && refresh.GetString() is { Length: > 0 } newRefreshToken
                && root.TryGetProperty("expires_in", out var expiresIn) && expiresIn.TryGetInt32(out var seconds)
                ? new RefreshedTokens(accessToken, newRefreshToken, now.AddSeconds(seconds))
                : null;
        }
        catch (Exception exception) when (IsProviderFailure(exception, cancellationToken))
        {
            return null;
        }
    }

    /// <summary>
    /// A failure of Jornada.Identity, not of this request: unreachable, a timeout of the backchannel, no metadata yet, or an answer that is not JSON. The
    /// session is then treated as not confirmed (it ends with 401, never a 500), and a sign-out still ends its cookie.
    /// </summary>
    public static bool IsProviderFailure(Exception exception, CancellationToken cancellationToken) => exception switch
    {
        HttpRequestException or InvalidOperationException or JsonException => true,
        TaskCanceledException => !cancellationToken.IsCancellationRequested,
        _ => false,
    };

    private static FormUrlEncodedContent Form(OpenIdConnectOptions options, Dictionary<string, string> fields)
    {
        fields["client_id"] = options.ClientId ?? JornadaOidc.BffClientId;
        fields["client_secret"] = options.ClientSecret ?? string.Empty;
        return new FormUrlEncodedContent(fields);
    }
}
