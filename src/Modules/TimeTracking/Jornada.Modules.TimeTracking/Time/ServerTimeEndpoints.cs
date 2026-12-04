using System.Security.Claims;
using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.TimeTracking.Time;

/// <summary>
/// The time of the server of 07 API-System (BLK-F1-006 part 6g-1): <c>GET /api/v1/time</c>, for any person with a session. It declares no permission, only
/// a session (the policy by default), as the row API-System of 07 §2.3 gives it to every role.
/// </summary>
internal static class ServerTimeEndpoints
{
    // SUPUESTO: x-roles without KSK. 07 §2.3 also gives time to the kiosk, which has no credentials of its own until its block; then it joins.
    private static readonly ContractExtensions TimeContract = new([], ["SEC-002", "SEC-028"], ContractExtensions.SessionRoles);

    public static IEndpointRouteBuilder MapServerTimeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/v1").WithTags("API-System")
            .MapGet("/time", GetAsync).WithName("System_GetTime")
            .WithSummary("Hora del servidor (no responde 426 por versión de app)")
            .WithDescription(
                "El instante del servidor con milisegundos, para que el dispositivo calcule su hora confiable (RN-007): el cliente corrige con la mitad " +
                "del tiempo de ida y vuelta. Trae también el umbral de desfase del reloj y la ventana offline que aplican a la persona: los de su " +
                "trabajador si tiene relación laboral vigente, como los lee un marcaje suyo, y si no, los del tenant o los de la plataforma. Nunca se " +
                "guarda en caché (Cache-Control: no-store). timeToken es null para la web.")
            .RequireAuthorization()
            .WithMetadata(TimeContract)
            .Produces<ServerTime>();
        return endpoints;
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, HttpContext http, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        // 07 §3: "Cache-Control: no-store". A stored answer would give a client an instant of the past as the time of the server.
        http.Response.Headers.CacheControl = "no-store";
        UserId? person = UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var subject) ? subject : null;
        var result = await dispatcher.Query(new GetServerTimeQuery(person), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }
}
