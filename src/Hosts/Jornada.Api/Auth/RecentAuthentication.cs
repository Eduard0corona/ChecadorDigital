using System.Globalization;
using System.Security.Claims;
using Jornada.Api.Problems;
using Jornada.Api.Session;
using Jornada.Infrastructure.Http;
using Microsoft.AspNetCore.Mvc;
using NodaTime;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Jornada.Api.Auth;

/// <summary>
/// The recent authentication of 05 §8.3 and 07 §2.2: an operation that declares <see cref="RecentAuthenticationMetadata"/> runs only for a person whose
/// authentication (<c>auth_time</c>, in the access token and in the session of the web) is at most <see cref="SessionEndpoints.ReauthenticationWindow"/>
/// old. Otherwise 401 <c>ReauthenticationRequired</c> with <see cref="Challenge"/> (07 §1.3, RFC 9470), and the web asks for the authentication again
/// (<c>/bff/login?reauthenticate=true</c>, <c>max_age=0</c>). It runs after the authorization, so whom the operation does not admit gets their 401 or 403
/// first, and before the idempotency: a 401 is never stored under the key, and the same request sent again after the authentication runs.
/// </summary>
internal static class RecentAuthentication
{
    /// <summary>
    /// SUPUESTO: an <c>auth_time</c> ahead of the clock of the API by more than this does not count (the default clock skew of the validation of tokens).
    /// The issuer signs it, so it is not forged; a clock of the issuer far ahead would otherwise make an authentication recent for that long.
    /// </summary>
    public static readonly Duration ClockSkew = Duration.FromMinutes(5);

    /// <summary>The challenge of 07 §1.3: the error of RFC 9470 and the maximum age, in seconds, of the authentication the operation accepts.</summary>
    public static readonly string Challenge =
        $"Bearer error=\"insufficient_user_authentication\", max_age={(long)SessionEndpoints.ReauthenticationWindow.TotalSeconds}";

    public static IApplicationBuilder UseJornadaRecentAuthentication(this IApplicationBuilder app) => app.Use(static async (context, next) =>
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<RecentAuthenticationMetadata>() is null
            || IsRecent(context.User, context.RequestServices.GetRequiredService<IClock>().GetCurrentInstant()))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        context.Response.Headers.WWWAuthenticate = Challenge;
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "Se requiere autenticación reciente",
            Detail = "Esta operación requiere que te hayas autenticado en los últimos 10 minutos: vuelve a autenticarte y repítela.",
        };
        problem.Extensions[ProblemDetailsNormalizer.CodeKey] = ProblemCodes.ReauthenticationRequired;
        ProblemDetailsNormalizer.Normalize(context, problem);
        await TypedResults.Problem(problem).ExecuteAsync(context).ConfigureAwait(false);
    });

    /// <summary>
    /// Whether the person authenticated within the window at <paramref name="now"/>. Without <c>auth_time</c>, with one that is not a number of seconds,
    /// or with one too far ahead of the clock, the authentication is not recent: the check fails closed.
    /// </summary>
    public static bool IsRecent(ClaimsPrincipal user, Instant now)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Identity?.IsAuthenticated != true
            || !long.TryParse(user.FindFirst(Claims.AuthenticationTime)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds > Instant.MaxValue.ToUnixTimeSeconds())
        {
            return false;
        }

        var age = now - Instant.FromUnixTimeSeconds(seconds);
        return age <= SessionEndpoints.ReauthenticationWindow && age >= -ClockSkew;
    }
}
