using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The punch endpoints of 07 §4 (BLK-F1-006), under the group of the host that enforces the declared permissions: record an online web punch
/// (<c>POST /api/v1/punches</c>, <c>Punch.Record</c>) and read the own ones (<c>GET /api/v1/me/punches</c>, <c>Punch.ViewOwn</c>), each answered with the
/// <c>PunchSummary</c> of 07; the detail of one punch for whoever may consult the punches of others (<c>GET /api/v1/punches/{punchId}</c>,
/// <c>Punch.View</c>), the search of the punches in reach (<c>GET /api/v1/punches</c>, <c>Punch.View</c>) and the receipt for the worker (<c>GET /api/v1/punches/{punchId}/receipt</c>, <c>Punch.ViewReceipt</c>). A punch is never edited
/// nor deleted: <c>PUT</c>, <c>PATCH</c> and <c>DELETE</c> on it answer 405 and stay in the audit log (RF-MAR-017). Also the context of the
/// punch of the person (<c>GET /api/v1/me/punch-context</c>, <c>Punch.ViewOwn</c>, the permission of API-Me; BLK-F1-005), minimal: the work mode of the
/// day, its channels and the window of RN-023 in the client. The online punch counts against the quota <c>punch-online</c> of 07 §1.7: over it, a 429 <c>RateLimited</c> with
/// <c>Retry-After</c>, and nothing is recorded. And the notes of the worker about their punches (D30): add one
/// (<c>POST /api/v1/punches/{punchId}/annotations</c>, <c>Punch.Record</c>, only the own punches) and read them
/// (<c>GET /api/v1/punches/{punchId}/annotations</c>, <c>Punch.View</c>). And the decisions of whoever reviews (API-PunchReviews, RN-170, RN-180;
/// BLK-F1-018 part 18c-1): validate a punch "en revisión" (<c>POST /api/v1/punches/{punchId}/validate</c>, <c>PunchReview.Resolve</c>) and reopen the
/// review of a valid one (<c>POST /api/v1/punches/{punchId}/reopen-review</c>, <c>PunchReview.Reopen</c>); and their inbox, by severity and age
/// (<c>GET /api/v1/punch-reviews</c>, <c>PunchReview.View</c>; part 18c-2) and the validation of several at once
/// (<c>POST /api/v1/punch-reviews/validate-batch</c>, <c>PunchReview.Resolve</c>, RN-206; part 18c-3).
/// </summary>
internal static class PunchEndpoints
{
    // x-rf names the requirements each operation serves (07 §7); those whose every criterion has its test are in tools/gates/implemented-rf.txt (TST-090).
    private static readonly ContractExtensions RecordContract = new(["RF-MAR-001", "RF-MAR-005"], ["SEC-002", "SEC-003", "SEC-011", "SEC-028", "SEC-029"], []);

    private static readonly ContractExtensions ListMineContract = new(["RF-MAR-013"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    private static readonly ContractExtensions DetailContract = new(["RF-MAR-012"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    private static readonly ContractExtensions ReceiptContract = new(["RF-MAR-012"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    private static readonly ContractExtensions SearchContract = new(["RF-MAR-012"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    private static readonly ContractExtensions ContextContract = new(["RF-VER-010", "RF-MAR-005"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    private static readonly ContractExtensions AnnotateContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    private static readonly ContractExtensions AnnotationsContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-VER-014 is only partly built here (CA1 without its notification; CA2 is a correction): no x-rf until its criteria have tests (TST-090).
    private static readonly ContractExtensions ReviewContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // The review inbox (part 18c-2): RF-VER-014 again without x-rf, and UX-071 is a screen of its block.
    private static readonly ContractExtensions ReviewInboxContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // The validation in batch (part 18c-3, RN-206): RF-VER-014 ("Validación masiva") without x-rf, as the other operations of its group.
    private static readonly ContractExtensions ReviewBatchContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // The shortcut of the inbox (BLK-F1-019 part 19f-2, RN-170): a proposal of the employer, so no x-rf until RF-COR-002 and RF-VER-014 have their tests.
    private static readonly ContractExtensions RequestInvalidationContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    public static IEndpointRouteBuilder MapPunchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/v1").WithTags("API-Punches");
        api.MapPost("/punches", RecordAsync).WithName("Punches_Create")
            .WithSummary("Registrar un marcaje en línea desde la web")
            .WithDescription(
                "Idempotente por envelope.clientPunchId, único por tenant (RN-023): el mismo trabajador y el mismo sobre (el SHA-256 de su JSON canónico) " +
                "devuelven el original, sea marcaje (200) o intento (409 PunchNotRecorded con el mismo attemptId); cualquier diferencia responde 409 " +
                "ClientPunchIdConflict sin datos del original y guarda el envío en la bitácora de rechazos. La hora oficial es la recepción en el servidor " +
                "(RN-007). Un marcaje nuevo queda bajo la razón social y el centro vigentes a esa hora, se encadena en el ledger del trabajador y guarda su " +
                "folio, el resultado de su regla de verificación, sus señales y su estado inicial: Valid o UnderReview, nunca se descarta (RN-144, D18). La " +
                "respuesta lleva el folio, el estado con la categoría de su motivo si está en revisión (RN-143), la verificación, el centro y la huella de su " +
                "entrada en la cadena (RF-MAR-012). Sin " +
                "relación laboral vigente en esa fecha (después de su baja, RF-ADM-015 CA1) o si la regla de verificación del trabajador en la modalidad de " +
                "ese día no permite la web (RN-141, RF-VER-010), el envío se guarda como intento encadenado, no como marcaje, y responde 409 " +
                "PunchNotRecorded con las extensiones attemptId y reason (InactiveEmployment o ChannelNotAllowed). Sin expediente vinculado no hay cadena " +
                "donde guardarlo: responde 409 PunchNotRecorded con reason InactiveEmployment, sin attemptId. Si otro marcaje del mismo trabajador o con la " +
                "misma llave tarda demasiado en registrarse, responde 409 PunchBusy sin registrar nada, y el cliente reenvía el mismo sobre.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchRecord), RecordContract)
            .RequireRateLimiting(RateLimitPolicies.PunchOnline)
            .Produces<PunchSubmissionResult>(StatusCodes.Status201Created)
            .Produces<PunchSubmissionResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        api.MapGet("/me/punches", ListMineAsync).WithName("Punches_ListMine")
            .WithSummary("Historial propio de marcajes, del más reciente al más antiguo")
            .WithDescription(
                "Los marcajes del trabajador de la persona, por la hora oficial con la que se registraron (fromInstant incluido, toInstant excluido), en " +
                "páginas con cursor. Cada uno con su folio, su estado vigente con la categoría de su motivo si está en revisión (RN-143), su verificación, " +
                "su centro y la huella de su entrada en la cadena (RF-MAR-012). Sin expediente vinculado, la lista está vacía.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchViewOwn), ListMineContract)
            .Produces<PunchPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        api.MapGet("/punches", SearchAsync).WithName("Punches_List")
            .WithSummary("Buscar marcajes de los trabajadores a tu alcance, también por folio")
            .WithDescription(
                "Los marcajes de los trabajadores que alcanzas, del más reciente al más antiguo, en páginas con cursor: de un trabajador, de un centro, " +
                "entre dos fechas de negocio (from y to incluidas, en la zona de referencia de cada marcaje), con uno o varios estados vigentes " +
                "(status=Valid&status=UnderReview) o con un folio, escrito con o sin guiones y en mayúsculas o minúsculas (RF-MAR-012). Cada uno con " +
                "el mismo resumen que el historial del trabajador. Un trabajador fuera de tu alcance o un centro que no existe da 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchView), SearchContract)
            .Produces<PunchPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet("/punches/{punchId:guid}", GetAsync).WithName("Punches_Get")
            .WithSummary("Detalle de un marcaje (valor original y vigente, estado, verificación y señales)")
            .WithDescription(
                "El resumen del marcaje con lo que revisa quien consulta marcajes de otros: el canal, la recepción, el reloj del cliente, el valor vigente " +
                "junto al original, si está corregido o en disputa y sus señales, cada una con su categoría y su severidad. El código de la señal solo lo ve " +
                "quien puede revisar los marcajes de ese trabajador; los demás ven la categoría (RN-143). Un marcaje fuera de tu alcance, o que no existe, " +
                "da 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchView), DetailContract)
            .Produces<PunchDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet("/punches/{punchId:guid}/receipt", GetReceiptAsync).WithName("Punches_GetReceipt")
            .WithSummary("Comprobante de un marcaje propio (RF-MAR-012)")
            .WithDescription(
                "Lo que el trabajador conserva de su marcaje: el folio, la hora oficial en la zona de referencia y en la de captura, el centro, los métodos " +
                "con los que se verificó, el estado vigente y la huella de su entrada en la cadena. Solo de tus marcajes: el de otra persona, o uno que no " +
                "existe, da 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchViewReceipt), ReceiptContract)
            .Produces<PunchReceipt>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // D30 (07 §3): the note of the worker about a punch, a new fact beside it. 07 gives it to EMP and the matrix has no permission of its own: the
        // permission to record punches (S for every person), and only for a punch of the own worker.
        api.MapPost("/punches/{punchId:guid}/annotations", AnnotateAsync).WithName("PunchAnnotations_Create")
            .WithSummary("Agregar una nota a un marcaje propio, sin modificarlo (D30)")
            .WithDescription(
                "La nota del trabajador sobre uno de sus marcajes, de hasta 1,000 caracteres. El marcaje no cambia: la nota queda junto a él, con su " +
                "compromiso en la cadena del trabajador (PunchAnnotationAdded). Solo de tus marcajes: el de otra persona, o uno que no existe, da 404. " +
                "Pide Idempotency-Key: reenviar la misma llave devuelve la misma nota.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchRecord), AnnotateContract)
            .RequireIdempotencyKey()
            .Produces<PunchAnnotationView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet("/punches/{punchId:guid}/annotations", ListAnnotationsAsync).WithName("PunchAnnotations_List")
            .WithSummary("Notas del trabajador sobre un marcaje (D30)")
            .WithDescription(
                "Las notas del marcaje, de la más antigua a la más reciente. Una nota cuyo texto ya suprimió la retención trae text en null; su " +
                "compromiso sigue en la cadena. Un marcaje fuera de tu alcance, o que no existe, da 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchView), AnnotationsContract)
            .Produces<PunchAnnotationList>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // API-PunchReviews (BLK-F1-018 part 18c-1): a person who reviews changes the status of a punch (RN-170, RN-180). Never a correction: the punch
        // stays as it was (D18). Its shortcut request-invalidation (BLK-F1-019 part 19f-2) is the one that is: it proposes a correction to the worker.
        var reviews = endpoints.MapGroup("/api/v1").WithTags("API-PunchReviews");
        reviews.MapGet("/punch-reviews", ListReviewsAsync).WithName("PunchReviews_List")
            .WithSummary("Bandeja de revisión de marcajes, por severidad y antigüedad")
            .WithDescription(
                "Los marcajes de los trabajadores que revisas, de la severidad más alta a la más baja (High, Medium, Low, Info y al final los que no " +
                "tienen señales) y, dentro de cada una, del más antiguo al más reciente, en páginas con cursor. Por omisión, los que están en revisión " +
                "(status=UnderReview); también con otros estados vigentes, con una o varias severidades (severity=High&severity=Medium), con al menos " +
                "una de las señales pedidas (signal=PunchDuringAbsence), de un centro o entre dos fechas de negocio (from y to incluidas, en la zona de " +
                "referencia de cada marcaje). Cada uno con su resumen, su trabajador, su puntaje, sus señales con su código y desde cuándo tiene su " +
                "estado; sin coordenadas ni fotos (RF-VER-014). Un centro que no existe da 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchReviewView), ReviewInboxContract)
            .Produces<PunchReviewPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        reviews.MapPost("/punches/{punchId:guid}/validate", ValidateAsync).WithName("PunchReviews_Validate")
            .WithSummary("Validar un marcaje en revisión (UnderReview → Valid)")
            .WithDescription(
                "Quien revisa da por buena la evidencia de un marcaje en revisión y lo pasa a Valid, con un comentario opcional de hasta 1,000 " +
                "caracteres. No es una corrección: el marcaje no cambia y el trabajador no acepta nada (RN-170). El cambio queda con quién y cuándo, " +
                "encadenado en el ledger del trabajador (PunchStatusChanged, con el compromiso del comentario y nunca su texto). Nadie revisa sus propios " +
                "marcajes: 403 ConflictOfInterest. Un marcaje que no está en revisión da 409 InvalidStateTransition. Un marcaje fuera de tu alcance, o " +
                "que no existe, da 404. Pide Idempotency-Key: reenviar la misma llave devuelve la misma decisión.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchReviewResolve), ReviewContract)
            .RequireIdempotencyKey()
            .Produces<PunchReviewDecision>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        reviews.MapPost("/punches/{punchId:guid}/reopen-review", ReopenAsync).WithName("PunchReviews_Reopen")
            .WithSummary("Reabrir la revisión de un marcaje válido (Valid → UnderReview)")
            .WithDescription(
                "RH o la administración regresa un marcaje válido a revisión con un motivo obligatorio de hasta 1,000 caracteres (RN-180). El marcaje " +
                "no cambia y vuelve a contar como pendiente de validar; el trabajador ve la categoría ManualReview (RN-143). El cambio queda con quién y " +
                "cuándo, encadenado en el ledger del trabajador con el compromiso del motivo. Nadie reabre sus propios marcajes: 403 ConflictOfInterest. " +
                "Un marcaje que no está Valid da 409 InvalidStateTransition. Un marcaje fuera de tu alcance, o que no existe, da 404. Pide " +
                "Idempotency-Key.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchReviewReopen), ReviewContract)
            .RequireIdempotencyKey()
            .Produces<PunchReviewDecision>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        reviews.MapPost("/punches/{punchId:guid}/request-invalidation", RequestInvalidationAsync).WithName("PunchReviews_RequestInvalidation")
            .WithSummary("Proponer al trabajador la invalidación de un marcaje en revisión (RN-170)")
            .WithDescription(
                "El atajo de la bandeja: quien revisa propone al trabajador la corrección InvalidatePunch de un marcaje en revisión, con el motivo " +
                "del catálogo (ForgotToPunch, NoSignal, AppFailure, KioskFailure u Other) y su texto obligatorio de hasta 1,000 caracteres, como en " +
                "POST /corrections. Invalidar sí es corrección (RN-170): la propuesta queda PendingEmployee, el marcaje sigue UnderReview y en el " +
                "cómputo hasta que el trabajador la acepte, y nada cambia si la rechaza o no responde (D14). La jornada de la corrección es la que " +
                "ya le dio una corrección al marcaje o, si no, la fecha de su hora vigente en su zona de referencia. Responde 201 como POST " +
                "/corrections. Proponen RH en su alcance y la administración, y el jefe sobre su equipo si la política Correction.manager_can_propose " +
                "del trabajador lo permite. Nadie propone sobre su propio marcaje: 403 ConflictOfInterest. Un marcaje que ya no está en revisión da " +
                "409 InvalidStateTransition; su corrección abierta que no puedes reemplazar, 409 CorrectionAlreadyOpen. Un marcaje fuera de tu " +
                "alcance, o que no existe, da 404. Pide Idempotency-Key: reenviar la misma llave devuelve la misma corrección.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionPropose), RequestInvalidationContract)
            .RequireIdempotencyKey()
            .Produces<CorrectionProposalResult>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        reviews.MapPost("/punch-reviews/validate-batch", ValidateBatchAsync).WithName("PunchReviews_ValidateBatch")
            .WithSummary("Validar varios marcajes en revisión a la vez (RN-206)")
            .WithDescription(
                "Valida de 1 a 50 marcajes en revisión, cada uno como en la validación individual, con un comentario opcional de hasta 1,000 " +
                "caracteres que cada marcaje guarda en su propia nota. Responde 200 con un resultado por marcaje, en el orden de la petición: " +
                "Validated con su decisión, o el motivo por el que no se validó (ConflictOfInterest si es tuyo, InvalidStateTransition si no " +
                "está en revisión, PunchBusy si otro cambio de su trabajador se estaba registrando). Uno que no se valida no detiene a los demás. " +
                "Si algún marcaje no existe o está fuera de tu alcance, el lote da 404 y no se valida ninguno. Pide Idempotency-Key: reenviar la " +
                "misma llave devuelve los mismos resultados.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchReviewResolve), ReviewBatchContract)
            .RequireIdempotencyKey()
            .Produces<PunchValidationBatchResult>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // RF-MAR-017 CA1 (07 §1.3 and §3): "No existen PUT/PATCH/DELETE sobre /punches/{id}". They are out of the contract, answer 405 to anyone with a
        // session (any role, also an administrator), and the attempt goes to the audit log. No permission: it only needs a person (the policy by default).
        api.MapMethods("/punches/{punchId:guid}", RecordPunchEditAttemptHandler.EditMethods, RefuseEditAsync)
            .RequireAuthorization()
            .ExcludeFromDescription();

        // 07 puts it in API-Me; BLK-F1-012 completes it for the app.
        var me = endpoints.MapGroup("/api/v1").WithTags("API-Me");
        me.MapGet("/me/punch-context", GetMyContextAsync).WithName("Me_GetPunchContext")
            .WithSummary("Dónde y cómo marca hoy el trabajador: la modalidad del día y los canales que permite su regla de verificación")
            .WithDescription(
                "Se lee igual que al registrar un marcaje (RN-141, RF-VER-010): la fecha en la zona del centro, la modalidad efectiva de ese día y los " +
                "canales de la regla de verificación del trabajador en esa modalidad. La web solo ofrece su botón si Web es uno de ellos (09 F-02). Lleva " +
                "también duplicateWindowSeconds, la ventana de su política en la que el cliente no crea otro marcaje del mismo tipo después de uno " +
                "aceptado (RN-023, RF-MAR-005), los métodos de la regla por tipo de marcaje y, cuando algún tipo del día lee la ubicación, location: " +
                "los umbrales de RN-142 y, si alguno pide Geofence, las geocercas del centro vigentes ahora en GeoJSON con su versión (05 §6.3, " +
                "RF-VER-002 CA3); location es null cuando ningún tipo la lee (PRV-016). Sin " +
                "expediente vinculado o sin relación laboral vigente responde status InactiveEmployment sin día. No incluye todavía el horario, la " +
                "ventana offline ni el umbral de reloj de 07, que llegan con la app.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchViewOwn), ContextContract)
            .Produces<MyPunchContext>();
        return endpoints;
    }

    private static async Task<IResult> GetAsync(Guid punchId, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PunchView, cancellationToken).ConfigureAwait(false);
        var review = await scopes.ResolveAsync(user, Permissions.PunchReviewView, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new GetPunchQuery(scope, review, punchId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> SearchAsync(
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        Guid? employeeId,
        Guid? workSiteId,
        string? from,
        string? to,
        string[]? status,
        string? folio,
        int? limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PunchView, cancellationToken).ConfigureAwait(false);
        var query = new SearchPunchesQuery(scope, employeeId, workSiteId, from, to, status ?? [], folio, limit, cursor);
        var result = await dispatcher.Query(query, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> GetReceiptAsync(
        Guid punchId, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PunchViewReceipt, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new GetPunchReceiptQuery(scope, punchId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> AnnotateAsync(
        Guid punchId, PunchAnnotationRequest request, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new AnnotatePunchCommand(Person(user), punchId, request.Text), cancellationToken).ConfigureAwait(false);
        return result.IsFailure
            ? result.Error!.ToProblem()
            : TypedResults.Created($"/api/v1/punches/{punchId}/annotations", result.Value);
    }

    private static async Task<IResult> ListAnnotationsAsync(
        Guid punchId, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PunchView, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new ListPunchAnnotationsQuery(scope, punchId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> ListReviewsAsync(
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        string[]? status,
        string[]? severity,
        string[]? signal,
        Guid? workSiteId,
        string? from,
        string? to,
        int? limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PunchReviewView, cancellationToken).ConfigureAwait(false);
        var query = new ListPunchReviewsQuery(scope, status ?? [], severity ?? [], signal ?? [], workSiteId, from, to, limit, cursor);
        var result = await dispatcher.Query(query, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> ValidateAsync(
        Guid punchId, PunchValidationRequest request, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PunchReviewResolve, cancellationToken).ConfigureAwait(false);
        var command = new ReviewPunchCommand(Person(user), scope, punchId, PunchStatusChangeReason.ReviewValidated, request.Comment);
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> ValidateBatchAsync(
        PunchValidationBatchRequest request, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PunchReviewResolve, cancellationToken).ConfigureAwait(false);
        var command = new ValidatePunchBatchCommand(Person(user), scope, request.PunchIds ?? [], request.Comment);
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> ReopenAsync(
        Guid punchId, PunchReopenRequest request, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PunchReviewReopen, cancellationToken).ConfigureAwait(false);
        var command = new ReviewPunchCommand(Person(user), scope, punchId, PunchStatusChangeReason.ReviewReopened, request.Reason);
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> RequestInvalidationAsync(
        Guid punchId, PunchInvalidationRequest request, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await CorrectionEndpoints.ProposerScopeAsync(user, scopes, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new RequestPunchInvalidationCommand(Person(user), scope, punchId, request), cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            return result.Error!.ToProblem();
        }

        // 07 §1: the new correction points to its detail (GET /corrections/{correctionId}, part 19i).
        return TypedResults.Created($"/api/v1/corrections/{result.Value.CorrectionId}", result.Value);
    }

    private static async Task<IResult> RefuseEditAsync(Guid punchId, HttpContext http, ITenantContext tenants, IDispatcher dispatcher)
    {
        // The audit log is of a tenant (06 ENT-AuditEntry): a session without one (the platform) has no log to keep it in, and gets the same 405.
        if (tenants.TenantId is not null)
        {
            // Not the token of the request: a client that hangs up after sending the attempt does not erase it. The work is one row. Routing matches a
            // method in any case ("put"); the entry keeps its canonical name.
            var method = http.Request.Method.ToUpperInvariant();
            var recorded = await dispatcher.Send(new RecordPunchEditAttemptCommand(punchId, method), CancellationToken.None).ConfigureAwait(false);
            if (recorded.IsFailure)
            {
                return recorded.Error!.ToProblem();
            }
        }

        // RFC 9110 §15.5.6: a 405 names the methods the resource accepts.
        http.Response.Headers.Allow = HttpMethods.Get;
        return Error.MethodNotAllowed(RecordPunchEditAttemptHandler.PunchEditNotAllowed, RecordPunchEditAttemptHandler.Message).ToProblem();
    }

    private static async Task<IResult> RecordAsync(
        PunchSubmission submission, ClaimsPrincipal user, HttpContext http, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        // SEC-020, ADR-IMP-001: the connection already carries the client the trusted proxies gave (ForwardedRequestMiddleware), or none.
        var network = new ClientNetwork(http.Connection.RemoteIpAddress, http.Request.Headers.UserAgent.ToString());
        var result = await dispatcher.Send(new RecordPunchCommand(Person(user), submission, network), cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            return result.Error!.ToProblem();
        }

        switch (result.Value)
        {
            case PunchOutcome.Recorded recorded:
                var body = new PunchSubmissionResult(
                    recorded.Duplicate ? "Duplicate" : "Accepted", PunchViews.InstantText.Format(recorded.ServerInstant), recorded.Punch);

                // 07 §4: the new punch points to its detail (GET /punches/{punchId}, part 6f-2).
                return recorded.Duplicate ? TypedResults.Ok(body) : TypedResults.Created($"/api/v1/punches/{recorded.Punch.PunchId}", body);
            case PunchOutcome.Attempted attempted:
                return Error.Conflict(RecordPunchHandler.PunchNotRecorded, attempted.Message)
                    .WithReason(attempted.Attempt.Reason)
                    .WithReference(RecordPunchHandler.AttemptIdExtension, attempted.Attempt.Id)
                    .ToProblem();
            case PunchOutcome.Conflicted:
                return Error.Conflict(RecordPunchHandler.ClientPunchIdConflict, "El identificador del marcaje ya se usó con otro contenido; no se registró ningún marcaje.")
                    .ToProblem();
            default:
                throw new InvalidOperationException("A punch is recorded, attempted or rejected.");
        }
    }

    private static async Task<IResult> ListMineAsync(
        ClaimsPrincipal user, IDispatcher dispatcher, string? fromInstant, string? toInstant, int? limit, string? cursor, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new ListMyPunchesQuery(Person(user), fromInstant, toInstant, limit, cursor), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> GetMyContextAsync(ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetMyPunchContextQuery(Person(user)), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    /// <summary>
    /// The authenticated person. The permission of the endpoint already required one, with a <c>sub</c> that names a user of the tenant: a request without
    /// it never gets here.
    /// </summary>
    internal static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
