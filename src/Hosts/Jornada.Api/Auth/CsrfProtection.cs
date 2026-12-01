using Jornada.Api.Problems;
using Jornada.SharedKernel;

namespace Jornada.Api.Auth;

/// <summary>
/// 07 §2 and SEC-044: a request that carries the cookie of the BFF and changes something (any method but GET, HEAD, OPTIONS and TRACE) must carry the header
/// <c>X-CSRF: 1</c>, which a page of another site cannot set without CORS permission; without it, <c>400</c>. Bearer requests need none (no cookie travels).
/// </summary>
internal static class CsrfProtection
{
    /// <summary>The header of 07 §2.</summary>
    public const string HeaderName = "X-CSRF";

    /// <summary>The detail of the 400.</summary>
    public const string MissingMessage = "Falta la cabecera X-CSRF: 1 que exige una solicitud con la cookie de la sesión web.";

    public static IApplicationBuilder UseJornadaCsrfProtection(this IApplicationBuilder app) => app.Use(static async (context, next) =>
    {
        var request = context.Request;
        if (!HttpMethods.IsGet(request.Method)
            && !HttpMethods.IsHead(request.Method)
            && !HttpMethods.IsOptions(request.Method)
            && !HttpMethods.IsTrace(request.Method)
            && !request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            && request.Cookies.Keys.Any(static name => name.StartsWith(BffAuthentication.CookieName, StringComparison.Ordinal))
            && request.Headers[HeaderName].ToString() != "1")
        {
            await new ProblemResult(Error.Validation(ProblemCodes.ValidationFailed, MissingMessage)).ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        await next(context).ConfigureAwait(false);
    });
}
