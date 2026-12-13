using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Notifications.Center;

/// <summary>
/// API-Notifications, the in-app center of the person (07: <c>GET /me/notifications?unread=&amp;cursor=</c>, <c>GET /me/notifications/{id}</c>,
/// <c>POST /me/notifications/{id}/read</c> and <c>POST /me/notifications/read-all</c>, "Todos"; RF-NOT-002, UX-040; BLK-F1-021 part 21c). All take
/// <c>Notification.ManageOwn</c>, the row of 07 §2.3 for API-Notifications, which every role of a tenant has over themselves (S); each reaches only the
/// notifications whose recipient is the caller (<see cref="MyNotifications.VisibleTo"/>).
/// </summary>
/// <remarks>
/// <para>
/// The answers carry the full text of the notifications, with details of the record of the person (06 <b>DP</b>), so none may be kept by a cache
/// (<c>Cache-Control: no-store</c>, 07 §1.10). The reads take the quota <c>read</c> of the person (07 §1.7: 600 a minute).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-021 part 21c): the two writes take no quota of the host. The quota of the writes in 07 §1.7 is <c>tenant-write</c>, which the host
/// does not have yet (the WAF of SEC-055 bounds them meanwhile, as the other writes of tenants outside punch-online and exports); they join it when it is
/// built, with its test of the 429, as the reads of 07 join <c>read</c>.
/// </para>
/// </remarks>
internal static class MyNotificationEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions Contract = new(["RF-NOT-002"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    public static IEndpointRouteBuilder MapMyNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Notifications");

        group.MapGet("/me/notifications", ListAsync).WithName("MyNotifications_List")
            .WithSummary("Tus notificaciones in-app, de la más reciente a la más antigua")
            .WithDescription(
                "Las notificaciones de las que eres destinatario, ya entregadas y de los últimos 90 días, en páginas con cursor (limit de 1 a 200, 50 sin "
                + "él; nextCursor da la siguiente). Cada una con su texto completo, el evento (eventCode), la pantalla que abre (deepLink), cuándo se creó y "
                + "cuándo la leíste (null si no). unread=true lista las no leídas, unread=false las leídas y sin él todas; un cursor de otro filtro da 400. "
                + "includeTotal=true agrega total, cuántas dan los filtros en todas las páginas: con unread=true es el contador de no leídas. "
                + "Cache-Control: no-store. Cuota read de la persona: 600 lecturas por minuto; más allá, 429 RateLimited con Retry-After.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.NotificationManageOwn), Contract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<MyNotificationPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/me/notifications/read-all", MarkAllReadAsync).WithName("MyNotifications_MarkAllRead")
            .WithSummary("Marcar todas tus notificaciones como leídas")
            .WithDescription(
                "Marca leídas, con la hora del servidor, todas tus notificaciones entregadas que no habías leído; las que ya leíste conservan su hora. "
                + "Repetirla no cambia nada. Sin cuerpo; responde 204.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.NotificationManageOwn), Contract)
            .Produces(StatusCodes.Status204NoContent);
        group.MapGet("/me/notifications/{notificationId:guid}", GetAsync).WithName("MyNotifications_Get")
            .WithSummary("Una notificación tuya, con su texto completo")
            .WithDescription(
                "La notificación que abre una push o un correo (su id es el nid opaco), con su texto completo, la pantalla que abre y si la leíste. "
                + "Leerla no la marca leída: para eso, POST /me/notifications/{notificationId}/read. Una notificación de otra persona, de otra empresa, "
                + "aún no entregada, vencida o que no existe da 404. Cache-Control: no-store. Cuota read de la persona: 600 lecturas por minuto; más allá, "
                + "429 RateLimited con Retry-After.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.NotificationManageOwn), Contract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<MyNotificationView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/me/notifications/{notificationId:guid}/read", MarkReadAsync).WithName("MyNotifications_MarkRead")
            .WithSummary("Marcar una notificación como leída")
            .WithDescription(
                "Marca leída la notificación con la hora del servidor y responde la notificación. Si ya estaba leída, conserva la hora en que la leíste "
                + "primero: repetirla no cambia nada. Una notificación de otra persona, de otra empresa, aún no entregada, vencida o que no existe da 404. "
                + "Sin cuerpo. Cache-Control: no-store.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.NotificationManageOwn), Contract)
            .NoStore()
            .Produces<MyNotificationView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        ClaimsPrincipal user, IDispatcher dispatcher, bool? unread, bool? includeTotal, int? limit, string? cursor, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListMyNotificationsQuery(Person(user), unread, includeTotal ?? false, limit, cursor), cancellationToken).ConfigureAwait(false))
        .ToHttpResult();

    private static async Task<IResult> GetAsync(Guid notificationId, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetMyNotificationQuery(Person(user), notificationId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> MarkReadAsync(Guid notificationId, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new MarkMyNotificationReadCommand(Person(user), notificationId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> MarkAllReadAsync(ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new MarkAllMyNotificationsReadCommand(Person(user)), cancellationToken).ConfigureAwait(false))
        .ToHttpResult(static _ => TypedResults.NoContent());

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
