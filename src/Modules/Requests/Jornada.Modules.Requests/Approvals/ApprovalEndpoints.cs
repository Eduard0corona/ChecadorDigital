using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// API-Approvals (07; BLK-F1-019 part 19h-1): the unified inbox of the pending steps the person decides. The decisions arrive with part 19h-3.
/// </summary>
internal static class ApprovalEndpoints
{
    /// <summary>The request header of a conditional read (07 API-Approvals: "soporta <c>If-None-Match</c>").</summary>
    internal const string IfNoneMatchHeader = "If-None-Match";

    // RF-INC-012 and UX-051 without x-rf until their tests (TST-026, TST-027) cover the decision of part 19h-3.
    private static readonly ContractExtensions InboxContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    public static IEndpointRouteBuilder MapApprovalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var api = endpoints.MapGroup("/api/v1").WithTags("API-Approvals");
        api.MapGet("/approvals/inbox", InboxAsync).WithName("Approvals_Inbox")
            .WithSummary("Bandeja de aprobaciones: lo que te toca decidir")
            .WithDescription(
                "Los pasos pendientes que decides, del que escala primero al último, en páginas con cursor: los de jefe directo de los trabajadores " +
                "que tienes a cargo y, como RH, los de los trabajadores de tu alcance. Nunca los tuyos: nadie aprueba lo suyo (RN-201). Cada uno con " +
                "su trabajador (nombre e iniciales), la tarjeta de lo que se pide (sin texto libre), cuándo escala, qué puedes hacer con él y su " +
                "etag para decidir. Se puede filtrar por tipo (subjectType=PunchCorrection), por los que escalan en las próximas 24 horas " +
                "(dueToday=true) y por escalados (escalated). Con If-None-Match y el ETag de la respuesta anterior, 304 si la página no cambió.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ApprovalDecide), InboxContract)
            .Produces<ApprovalInboxPage>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status400BadRequest);
        return endpoints;
    }

    private static async Task<IResult> InboxAsync(
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        string? subjectType,
        bool? dueToday,
        bool? escalated,
        int? limit,
        string? cursor,
        [FromHeader(Name = IfNoneMatchHeader)] string? ifNoneMatch,
        CancellationToken cancellationToken)
    {
        var user = http.User;
        var scope = await scopes.ResolveAsync(user, Permissions.ApprovalDecide, cancellationToken).ConfigureAwait(false);
        var query = new ApprovalInboxQuery(Person(user), scope, subjectType, dueToday, escalated, limit, cursor);
        var result = await dispatcher.Query(query, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(page =>
        {
            var tag = PageTag(page);
            http.Response.Headers.ETag = tag;
            return Matches(ifNoneMatch, tag) ? Results.StatusCode(StatusCodes.Status304NotModified) : TypedResults.Ok(page);
        });
    }

    /// <summary>
    /// The weak <c>ETag</c> of a page: the first 12 bytes of the SHA-256 of its steps, their versions and its cursor, in base64url. A step that is decided,
    /// opened or changed changes it; the names of the workers do not (they are not in the tag).
    /// </summary>
    internal static string PageTag(ApprovalInboxPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var content = string.Join('\n', page.Items.Select(static item => item.StepId.ToString("N") + item.ETag)) + "\n" + page.NextCursor;
        return "W/\"" + Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(content)).AsSpan(0, 12)) + "\"";
    }

    // RFC 9110 §13.1.2: If-None-Match uses the weak comparison, over a list of tags or *.
    private static bool Matches(string? ifNoneMatch, string tag)
    {
        if (string.IsNullOrWhiteSpace(ifNoneMatch))
        {
            return false;
        }

        var opaque = tag[2..];
        return ifNoneMatch.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(candidate => candidate == "*" || string.Equals(candidate.StartsWith("W/", StringComparison.Ordinal) ? candidate[2..] : candidate, opaque, StringComparison.Ordinal));
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
