using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// The endpoints of API-Corrections (07; BLK-F1-019), under the group of the host that enforces the declared permissions: simulate a correction of the
/// employer or of the worker without saving it (<c>POST /api/v1/corrections/simulate</c>, <c>Correction.Create</c>; parts 19c-1 and 19h-2) and propose it
/// to the worker or request it to its approver (<c>POST /api/v1/corrections</c>, <c>Correction.Create</c>; parts 19c-2 and 19h-2); the worker rejects a proposal
/// (<c>POST /api/v1/corrections/{correctionId}/reject</c>, <c>Correction.RespondOwn</c>; part 19d) and its proposer or HR withdraws a correction
/// (<c>POST /api/v1/corrections/{correctionId}/withdraw</c>, <c>Correction.Propose</c>; part 19d); the worker accepts a proposal
/// (<c>POST /api/v1/corrections/{correctionId}/accept</c>, <c>Correction.RespondOwn</c>; part 19e); HR resolves one the worker rejected or did not answer
/// (<c>POST /api/v1/corrections/{correctionId}/resolve</c>, <c>Correction.Resolve</c>; part 19g); whoever reaches the worker reads its detail
/// (<c>GET /api/v1/corrections/{correctionId}</c>, <c>Correction.View</c>; part 19i-1) and lists them (<c>GET /api/v1/corrections</c>), and the worker lists
/// their own (<c>GET /api/v1/me/corrections</c>), both with <c>Correction.View</c> (part 19i-2).
/// </summary>
internal static class CorrectionEndpoints
{
    // RN-160 is a rule, not a requirement: no x-rf until RF-COR-002 has its endpoint and its tests (TST-090).
    private static readonly ContractExtensions SimulateContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-COR-002 needs the notification of the worker (CA1, BLK-F1-021) and the screen of the employer (CA2): no x-rf until both exist.
    private static readonly ContractExtensions ProposeContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RN-187 is a machine, not a requirement: no x-rf until RF-COR-003 (the answer of the worker, with its notification and screen) has its tests.
    private static readonly ContractExtensions AnswerContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-COR-005 needs the notification of the worker with the justification (BLK-F1-021) and the indicator of the dashboard: no x-rf until both exist.
    private static readonly ContractExtensions ResolveContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-COR-007 is the timeline of the workday (UX-021), of which the detail is the part of the corrections: no x-rf until the history of the workday exists.
    private static readonly ContractExtensions DetailContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // UX-072 and UX-023 are screens: no x-rf until RF-COR-002 CA2 and RF-COR-003 have them.
    private static readonly ContractExtensions ListContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    public static IEndpointRouteBuilder MapCorrectionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var corrections = endpoints.MapGroup("/api/v1").WithTags("API-Corrections");
        corrections.MapGet("/corrections", ListAsync).WithName("Corrections_List")
            .WithSummary("Correcciones de los trabajadores a tu alcance, de la más reciente a la más antigua")
            .WithDescription(
                "Las correcciones que alcanzas con Correction.View, de la propuesta más reciente a la más antigua, en páginas con cursor: de un " +
                "trabajador (employeeId), en uno o varios estados (status=Rejected&status=NoResponse; las pestañas de UX-072, y EmployerResolved " +
                "son las disputas), de uno o varios orígenes (origin) y entre dos jornadas (from y to incluidas). Cada una con su trabajador, su " +
                "jornada, su tipo, su origen, su estado, el marcaje que corrige como se registró contra lo propuesto (con la hora en la zona de la " +
                "jornada), quién la propuso y sus fechas; el motivo, el valor vigente y la línea de tiempo vienen en el detalle. Un trabajador fuera " +
                "de tu alcance, o que no existe, da 404; un cursor de otra lista o con otros filtros, 400.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionView), ListContract)
            .Produces<CorrectionPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        corrections.MapGet("/me/corrections", ListMineAsync).WithName("Corrections_ListMine")
            .WithSummary("Correcciones de tu registro, de la más reciente a la más antigua")
            .WithDescription(
                "Las correcciones del expediente de la persona, de la propuesta más reciente a la más antigua, en páginas con cursor, en uno o varios " +
                "estados (status=PendingEmployee son las que esperan tu respuesta, UX-023). Cada una con el mismo resumen que la lista de RH; el " +
                "detalle trae el motivo, el plazo y la línea de tiempo. Sin expediente vinculado, la lista está vacía.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionView), ListContract)
            .Produces<CorrectionPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        corrections.MapGet("/corrections/{correctionId:guid}", GetAsync).WithName("Corrections_Get")
            .WithSummary("Detalle de una corrección: registrado contra propuesto, plazo y línea de tiempo")
            .WithDescription(
                "La corrección con lo que el trabajador ve antes de responder (UX-023) y lo que RH sigue en UX-072: el marcaje que corrige, con su " +
                "valor registrado, que nunca cambia, y su valor vigente, en UTC y en su zona de referencia; los valores propuestos, con la hora " +
                "propuesta en la zona de la jornada; el motivo del catálogo con su texto (null si la retención ya lo suprimió); quién la propuso, por " +
                "el nombre que muestra el tenant; el contentSha256 que el trabajador acepta (RN-161); el plazo de respuesta (RN-163) y, si ya se " +
                "aplicó, cuándo y el marcaje que creó. La línea de tiempo trae cada paso, del más antiguo al más reciente, con su actor, su hora " +
                "confiable, el hash del contenido que vio, la reautenticación si la política la pidió, el comentario del rechazo y el seq de su " +
                "entrada en la cadena del trabajador. Sin el dispositivo ni el compromiso de la IP, que quedan en la cadena. La ve quien alcanza al " +
                "trabajador con Correction.View: el trabajador las suyas, el jefe su equipo, RH, nómina y auditoría su alcance. Fuera de ese alcance, " +
                "o si no existe, 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionView), DetailContract)
            .Produces<CorrectionDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        corrections.MapPost("/corrections/simulate", SimulateAsync).WithName("Corrections_Simulate")
            .WithSummary("Simular una corrección sin guardarla (RN-160)")
            .WithDescription(
                "Repite la secuencia de RN-022 con el valor propuesto y responde si la corrección la deja válida, con los marcajes vigentes del " +
                "trabajador alrededor de la jornada: cada uno con su veredicto (InSequence, MissingClockIn u OutOfSequence), si es el que la corrección " +
                "agrega o cambia y si es uno que deja fuera de secuencia (offending), por el que POST /corrections respondería " +
                "CorrectionInvalidSequence. Una invalidación o una reasignación de fecha no proponen un valor: siempre son válidas y muestran la " +
                "secuencia que dejan. No guarda nada ni cambia los marcajes. La forma de cada tipo es la de RN-160 (400 ValidationFailed por campo), la " +
                "hora propuesta no puede ser posterior a la actual y el marcaje y la hora deben caer en el día de la jornada, el anterior o el siguiente. " +
                "Simulan el trabajador sobre su propio registro, RH en su alcance y la administración, y el jefe sobre su equipo si la política " +
                "Correction.manager_can_propose del trabajador lo permite: un trabajador o un marcaje fuera de ese alcance, o que no existe, da 404. Un " +
                "marcaje invalidado da 409 InvalidStateTransition: en su lugar se propone un marcaje nuevo.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionCreate), SimulateContract)
            .Produces<CorrectionSimulation>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        corrections.MapPost("/corrections", ProposeAsync).WithName("Corrections_Create")
            .WithSummary("Proponer (PendingEmployee) o solicitar (PendingApproval) una corrección")
            .WithDescription(
                "RH en su alcance, la administración y el jefe sobre su equipo (si la política Correction.manager_can_propose del trabajador lo " +
                "permite en la fecha de la jornada) proponen un cambio al registro de un trabajador, que queda PendingEmployee hasta que el " +
                "trabajador lo acepte o lo rechace (RN-161). El trabajador solicita un cambio a su propio registro, que queda PendingApproval y " +
                "abre su paso en la bandeja de aprobaciones de quien lo aprueba (RN-161: su jefe directo o RH según " +
                "Correction.employee_request_approver), solo para jornadas dentro de Correction.employee_request_window_days (RN-166; fuera, 422 " +
                "CorrectionWindowExpired). El marcaje nunca cambia y el valor vigente tampoco hasta que se aplique (RN-165). El cuerpo es el de la " +
                "simulación más el motivo del catálogo (ForgotToPunch, NoSignal, AppFailure, KioskFailure u Other) y su texto obligatorio de hasta " +
                "1,000 caracteres, que queda aparte del registro y entra al ledger del trabajador solo como compromiso (CorrectionProposed). Responde " +
                "201 con el id, el estado, el plazo de respuesta del trabajador (RN-163, al final del último día natural en la zona de la jornada; " +
                "null en una solicitud, que no espera al trabajador), el contentSha256 del contenido (RN-161) y la hora propuesta en esa zona. Si la " +
                "secuencia de la jornada queda fuera de orden, 422 CorrectionInvalidSequence. La corrección toma el lugar de la que el marcaje tenga " +
                "abierta, rechazada o sin respuesta cuando quien la crea podría retirarla (quien la propuso o la solicitó, o RH); si no, 409 " +
                "CorrectionAlreadyOpen: el trabajador responde la propuesta que tiene en lugar de solicitar otra. Nadie propone sobre su propio " +
                "registro: quien no puede solicitar como trabajador recibe 403 ConflictOfInterest. Un trabajador o marcaje fuera de tu alcance, o " +
                "que no existe, da 404; un marcaje invalidado, 409 InvalidStateTransition. El cuerpo todavía no acepta objectionCaseId (400, hasta " +
                "los casos de objeción de BLK-F2-005). Pide Idempotency-Key: reenviar la misma llave devuelve la misma corrección.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionCreate), ProposeContract)
            .RequireIdempotencyKey()
            .Produces<CorrectionProposalResult>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        corrections.MapPost("/corrections/{correctionId:guid}/reject", RejectAsync).WithName("Corrections_Reject")
            .WithSummary("Rechazar una corrección propuesta (PendingEmployee → Rejected)")
            .WithDescription(
                "El trabajador rechaza una corrección que el empleador propuso a su registro, con un comentario obligatorio de hasta 1,000 " +
                "caracteres (RN-187). El marcaje y su valor vigente no cambian (RN-165) y la corrección queda Rejected, en espera de RH, que puede " +
                "retirarla, proponer otra o resolverla (RN-164). El comentario queda aparte del registro y entra al ledger del trabajador solo como " +
                "compromiso (CorrectionResponded). Con counterProposal (los valores de proposed para el mismo tipo, marcaje y jornada) el rechazo " +
                "abre además una solicitud del trabajador ligada a la corrección, PendingApproval, que su aprobador recibe en la bandeja " +
                "(counterProposalId); se valida como POST /corrections antes de escribir nada: 400 con los campos bajo counterProposal, 422 " +
                "CorrectionInvalidSequence si deja la jornada fuera de secuencia. Una corrección que no es tuya, o que no existe, da 404; una que " +
                "ya no espera tu respuesta, o cuyo plazo venció (RN-163), da 409 InvalidStateTransition. Pide Idempotency-Key: reenviar la misma " +
                "llave devuelve el mismo rechazo.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionRespondOwn), AnswerContract)
            .RequireIdempotencyKey()
            .Produces<CorrectionRejection>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        corrections.MapPost("/corrections/{correctionId:guid}/accept", AcceptAsync).WithName("Corrections_Accept")
            .WithSummary("Aceptar una corrección propuesta (PendingEmployee → Accepted)")
            .WithDescription(
                "El trabajador acepta la corrección que el empleador propuso a su registro, con el contentSha256 de la versión que vio (RN-161): " +
                "si la corrección cambió desde entonces, 409 CorrectionContentMismatch. Aceptar la aplica (RN-162): el marcaje original nunca " +
                "cambia, pero su valor vigente toma la hora o el tipo propuestos, y una invalidación lo deja Invalidated; agregar un marcaje crea " +
                "uno nuevo de canal Correction, con la hora acordada como estimada (createdPunchId), y reasignar la fecha de jornada pone la " +
                "jornada del marcaje en el día anterior o el siguiente; la jornada se recalcula. " +
                "La aceptación queda con su evidencia: quién, cuándo por el reloj del servidor, el contenido aceptado y el compromiso de la IP, " +
                "encadenados en el ledger del trabajador (CorrectionResponded). Si la política Correction.reauth_on_accept del trabajador lo pide, " +
                "exige una autenticación de los últimos 10 minutos: si no, 401 ReauthenticationRequired con WWW-Authenticate. Un marcaje agregado " +
                "en una hora en que ya no tenías relación laboral con ese empleador da 409 CorrectionNotApplicable. Una corrección que no es tuya, o que " +
                "no existe, da 404; una que tú propusiste, 403 ConflictOfInterest; una que ya no espera tu respuesta, o cuyo plazo venció (RN-163), " +
                "409 InvalidStateTransition. Pide Idempotency-Key: reenviar la misma llave devuelve la misma aceptación.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionRespondOwn), AnswerContract)
            .RequireIdempotencyKey()
            .Produces<CorrectionAcceptance>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        corrections.MapPost("/corrections/{correctionId:guid}/withdraw", WithdrawAsync).WithName("Corrections_Withdraw")
            .WithSummary("Retirar una corrección (→ Withdrawn)")
            .WithDescription(
                "Quien propuso la corrección la retira mientras espera al trabajador (PendingEmployee), y RH en su alcance o la administración " +
                "la retiran cuando el trabajador la rechazó o no respondió (Rejected, NoResponse), como dice RN-187. El marcaje y su valor vigente " +
                "no cambian y el marcaje queda libre para otra corrección. El retiro queda con quién y cuándo, encadenado en el ledger del trabajador " +
                "(CorrectionResponded). Una corrección que no propusiste ni está en tu alcance de RH, o que no existe, da 404; un retiro que no te " +
                "corresponde desde su estado da 403; una corrección que ya no se puede retirar da 409 InvalidStateTransition. Pide Idempotency-Key.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionPropose), AnswerContract)
            .RequireIdempotencyKey()
            .Produces<CorrectionAnswer>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        corrections.MapPost("/corrections/{correctionId:guid}/resolve", ResolveAsync).WithName("Corrections_Resolve")
            .WithSummary("Resolver una corrección sin la aceptación del trabajador (Rejected/NoResponse → EmployerResolved)")
            .WithDescription(
                "RH en su alcance o la administración aplican una corrección propuesta por el empleador que el trabajador rechazó o no respondió " +
                "(RN-164, D14), con una justificación obligatoria y la evidencia que la respalda, cada una de hasta 1,000 caracteres. Por ahora la " +
                "evidencia se describe en evidenceText: el cuerpo no tiene evidenceAttachmentId hasta que existan los adjuntos, y lo rechaza (400) como cualquier miembro que no conoce. Resolver la aplica como " +
                "una aceptación (RN-162), pero en disputa: el valor vigente del marcaje, o el marcaje nuevo de un AddPunch (createdPunchId), queda " +
                "con la bandera Disputed, y la jornada se recalcula con ella. La justificación y la evidencia quedan aparte del registro y entran al " +
                "ledger del trabajador solo como compromisos (CorrectionResolved), con quién y cuándo por el reloj del servidor; el detalle las " +
                "muestra en su paso. Siempre exige una autenticación de los últimos 10 minutos: si no, 401 ReauthenticationRequired con " +
                "WWW-Authenticate. Nadie resuelve una corrección de su propio registro: 403 ConflictOfInterest. Un marcaje agregado en una hora en " +
                "que el trabajador ya no tenía relación laboral con ese empleador da 409 CorrectionNotApplicable. Una corrección fuera de tu alcance, " +
                "o que no existe, da 404; una que no está Rejected ni NoResponse, que pidió el trabajador o cuya contrapropuesta sigue en espera, " +
                "409 InvalidStateTransition. Pide Idempotency-Key: reenviar la misma llave devuelve la misma resolución.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionResolve), ResolveContract)
            .RequireIdempotencyKey()
            .Produces<CorrectionResolution>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    /// <summary>Whom the person proposes corrections to: the grants without a condition, and the team of a manager before the policy of each worker.</summary>
    internal static async Task<ProposerScope> ProposerScopeAsync(ClaimsPrincipal user, IScopeResolver scopes, CancellationToken cancellationToken) =>
        new(
            await scopes.ResolveAsync(user, Permissions.CorrectionPropose, cancellationToken).ConfigureAwait(false),
            await scopes.ResolveConditionalAsync(user, Permissions.CorrectionPropose, PermissionCondition.CompanyPolicy, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// The reach of <c>POST /corrections</c> and its simulation (<c>Correction.Create</c>): the one of <see cref="ProposerScopeAsync"/>, and the own record of
    /// the person when <c>Correction.RespondOwn</c> reaches it (<see cref="ProposerScope.Self"/>, RN-187 "Solicitar").
    /// </summary>
    /// <remarks>
    /// The own record is read from <c>Correction.RespondOwn</c>, which only the column S of the worker grants: the reach of <c>Correction.Create</c> is the
    /// union of its grants, and the whole tenant of an administrator would hide that they are also a worker.
    /// </remarks>
    internal static async Task<ProposerScope> CreatorScopeAsync(ClaimsPrincipal user, IScopeResolver scopes, CancellationToken cancellationToken)
    {
        var own = await scopes.ResolveAsync(user, Permissions.CorrectionRespondOwn, cancellationToken).ConfigureAwait(false);
        var scope = await ProposerScopeAsync(user, scopes, cancellationToken).ConfigureAwait(false);
        return scope with { Self = own.IncludesOwnRecords ? own.Employee : null };
    }

    private static async Task<IResult> ProposeAsync(
        CorrectionProposalRequest request, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await CreatorScopeAsync(user, scopes, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new ProposeCorrectionCommand(PunchEndpoints.Person(user), scope, request), cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            return result.Error!.ToProblem();
        }

        // 07 §1: the new correction points to its detail (GET /corrections/{correctionId}).
        return TypedResults.Created($"/api/v1/corrections/{result.Value.CorrectionId}", result.Value);
    }

    private static async Task<IResult> RejectAsync(
        Guid correctionId, CorrectionRejectionRequest request, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var command = new RejectCorrectionCommand(PunchEndpoints.Person(user), correctionId, request.Comment, request.CounterProposal);
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> AcceptAsync(
        Guid correctionId, CorrectionAcceptanceRequest request, HttpContext http, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var user = http.User;
        var command = new AcceptCorrectionCommand(PunchEndpoints.Person(user), correctionId, request.ContentSha256, RecentAuthenticationWindow.AuthenticatedAt(user));
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        if (result.Error?.Code == AcceptCorrectionHandler.ReauthenticationRequired)
        {
            // 07 §1.3 (RFC 9470): the client learns how recent the authentication must be, and the web asks for it again.
            http.Response.Headers.WWWAuthenticate = RecentAuthenticationWindow.Challenge;
        }

        return result.ToHttpResult();
    }

    private static async Task<IResult> ResolveAsync(
        Guid correctionId, CorrectionResolutionRequest request, HttpContext http, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var user = http.User;
        var granted = await scopes.ResolveAsync(user, Permissions.CorrectionResolve, cancellationToken).ConfigureAwait(false);
        var command = new ResolveCorrectionCommand(
            PunchEndpoints.Person(user),
            granted,
            correctionId,
            request.Justification,
            request.EvidenceText,
            RecentAuthenticationWindow.AuthenticatedAt(user));
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        if (result.Error?.Code == AcceptCorrectionHandler.ReauthenticationRequired)
        {
            // 07 §1.3 (RFC 9470): the client learns how recent the authentication must be, and the web asks for it again.
            http.Response.Headers.WWWAuthenticate = RecentAuthenticationWindow.Challenge;
        }

        return result.ToHttpResult();
    }

    private static async Task<IResult> WithdrawAsync(
        Guid correctionId, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var granted = await scopes.ResolveAsync(user, Permissions.CorrectionPropose, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new WithdrawCorrectionCommand(PunchEndpoints.Person(user), granted, correctionId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> ListAsync(
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        Guid? employeeId,
        string[]? status,
        string? from,
        string? to,
        string[]? origin,
        int? limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.CorrectionView, cancellationToken).ConfigureAwait(false);
        var query = new ListCorrectionsQuery(scope, employeeId, status ?? [], from, to, origin ?? [], limit, cursor);
        var result = await dispatcher.Query(query, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> ListMineAsync(
        ClaimsPrincipal user, IDispatcher dispatcher, string[]? status, int? limit, string? cursor, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new ListMyCorrectionsQuery(PunchEndpoints.Person(user), status ?? [], limit, cursor), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> GetAsync(Guid correctionId, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.CorrectionView, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new GetCorrectionQuery(scope, correctionId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> SimulateAsync(
        CorrectionSimulationRequest request, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await CreatorScopeAsync(user, scopes, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new SimulateCorrectionQuery(scope, request), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }
}
