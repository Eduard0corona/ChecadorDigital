using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// The endpoints of API-Corrections (07; BLK-F1-019), under the group of the host that enforces the declared permissions: simulate a correction of the
/// employer without saving it (<c>POST /api/v1/corrections/simulate</c>, <c>Correction.Propose</c>; part 19c-1).
/// </summary>
internal static class CorrectionEndpoints
{
    // RN-160 is a rule, not a requirement: no x-rf until RF-COR-002 has its endpoint and its tests (TST-090).
    private static readonly ContractExtensions SimulateContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    public static IEndpointRouteBuilder MapCorrectionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var corrections = endpoints.MapGroup("/api/v1").WithTags("API-Corrections");
        corrections.MapPost("/corrections/simulate", SimulateAsync).WithName("Corrections_Simulate")
            .WithSummary("Simular una corrección sin guardarla (RN-160)")
            .WithDescription(
                "Repite la secuencia de RN-022 con el valor propuesto y responde si la corrección la deja válida, con los marcajes vigentes del " +
                "trabajador alrededor de la jornada: cada uno con su veredicto (InSequence, MissingClockIn u OutOfSequence), si es el que la corrección " +
                "agrega o cambia y si es uno que deja fuera de secuencia (offending), por el que POST /corrections respondería " +
                "CorrectionInvalidSequence. Una invalidación o una reasignación de fecha no proponen un valor: siempre son válidas y muestran la " +
                "secuencia que dejan. No guarda nada ni cambia los marcajes. La forma de cada tipo es la de RN-160 (400 ValidationFailed por campo), la " +
                "hora propuesta no puede ser posterior a la actual y el marcaje y la hora deben caer en el día de la jornada, el anterior o el siguiente. " +
                "Proponen RH en su alcance y la administración, y el jefe sobre su equipo si la política Correction.manager_can_propose del trabajador " +
                "lo permite: un trabajador o un marcaje fuera de ese alcance, o que no existe, da 404. Un marcaje invalidado da 409 " +
                "InvalidStateTransition: en su lugar se propone un marcaje nuevo.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.CorrectionPropose), SimulateContract)
            .Produces<CorrectionSimulation>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    /// <summary>Whom the person proposes corrections to: the grants without a condition, and the team of a manager before the policy of each worker.</summary>
    internal static async Task<ProposerScope> ProposerScopeAsync(ClaimsPrincipal user, IScopeResolver scopes, CancellationToken cancellationToken) =>
        new(
            await scopes.ResolveAsync(user, Permissions.CorrectionPropose, cancellationToken).ConfigureAwait(false),
            await scopes.ResolveConditionalAsync(user, Permissions.CorrectionPropose, PermissionCondition.CompanyPolicy, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> SimulateAsync(
        CorrectionSimulationRequest request, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await ProposerScopeAsync(user, scopes, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new SimulateCorrectionQuery(scope, request), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }
}
