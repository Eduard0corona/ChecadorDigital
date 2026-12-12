using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using static Jornada.Modules.Organization.Structure.StructureEndpoints;

namespace Jornada.Modules.Organization.Employees;

/// <summary>
/// API-Admin-Organization, the workers of BLK-F1-002 part 2d (07): <c>/employees</c>, <c>/employees/{employeeId}</c> and
/// <c>/employees/{employeeId}/assignments</c> (RF-ADM-006, RF-ADM-005), the termination, rehire and transfer of a worker (RF-ADM-015), and the direct
/// manager of a worker, <c>/employees/{employeeId}/manager</c> (RF-ADM-009, D38). Reading and writing are <c>Organization.Manage</c> (07: "HR, ADM"), bounded by the
/// organizational scope of the caller (07 §2.3): a worker holds personal data, and an auditor reads them through the reports of their own blocks, never
/// through the record of human resources.
/// </summary>
internal static class EmployeeEndpoints
{
    private static readonly ContractExtensions EmployeeContract = new(["RF-ADM-006"], ["SEC-029", "SEC-034"], ["HR", "ADM"]);
    private static readonly ContractExtensions AssignmentContract = new(["RF-ADM-005", "RF-ADM-006"], ["SEC-029"], ["HR", "ADM"]);
    private static readonly ContractExtensions EmploymentContract = new(["RF-ADM-015"], ["SEC-029"], ["HR", "ADM"]);
    private static readonly ContractExtensions ManagerContract = new(["RF-ADM-009"], ["SEC-029"], ["HR", "ADM"]);

    public static IEndpointRouteBuilder MapEmployeeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Organization");

        group.MapGet("/employees", ListEmployeesAsync).WithName("Employees_List")
            .WithSummary("Trabajadores de tu alcance, por apellido y nombre")
            .WithDescription(
                "search busca el inicio de un nombre o apellido, o un número de empleado completo; nunca una CURP, un RFC o un NSS, que no viajan en la URL. "
                + "status es Active (relación vigente hoy o que empieza después) o Terminated (la última terminó antes de hoy). "
                + "workSiteId deja a quienes están adscritos hoy a ese centro.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), EmployeeContract)
            .Produces<EmployeePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/employees", CreateEmployeeAsync).WithName("Employees_Create")
            .WithSummary("Registrar un trabajador con su relación laboral y su adscripción")
            .WithDescription(
                "Sin correo ni celular se registra solo para kiosco, y la solicitud lo confirma con usesKioskOnly (RF-ADM-006 CA1). El número de empleado no se "
                + "repite en la razón social (CA2). CURP, RFC y NSS son opcionales y se guardan cifrados. Mientras la organización no acepte el contrato de "
                + "encargo vigente (GET /dpa), 409 DpaNotAccepted (PRV-001).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), EmployeeContract)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<EmployeeView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/employees/{employeeId:guid}", GetEmployeeAsync).WithName("Employees_Get")
            .WithSummary("La ficha de un trabajador con sus datos personales")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), EmployeeContract)
            .ReturnsEntityTag()
            .Produces<EmployeeView>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/employees/{employeeId:guid}", UpdateEmployeeAsync).WithName("Employees_Update")
            .WithSummary("Reemplazar los datos personales de un trabajador")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), EmployeeContract)
            .RequireIfMatch()
            .Produces<EmployeeView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/employees/{employeeId:guid}/assignments", ListAssignmentsAsync).WithName("EmployeeAssignments_List")
            .WithSummary("Historial de adscripciones de un trabajador: centro, área y puesto con su vigencia")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), AssignmentContract)
            .Produces<AssignmentHistory>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/employees/{employeeId:guid}/assignments", ChangeAssignmentAsync).WithName("EmployeeAssignments_Create")
            .WithSummary("Cambiar el centro, el área o el puesto de un trabajador desde una fecha")
            .WithDescription("Cierra la adscripción vigente el día anterior a validFrom y abre otra; la fecha va después del inicio de la vigente (el historial no se reescribe).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), AssignmentContract)
            .RequireIdempotencyKey()
            .Produces<AssignmentView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/employees/{employeeId:guid}/manager", ListManagersAsync).WithName("EmployeeManager_List")
            .WithSummary("Historial de jefes directos de un trabajador con su vigencia")
            .WithDescription("Un solo jefe directo vigente a la vez (D38); el nombre de un jefe fuera de tu alcance no se muestra.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), ManagerContract)
            .Produces<ManagerHistory>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/employees/{employeeId:guid}/manager", AssignManagerAsync).WithName("EmployeeManager_Assign")
            .WithSummary("Asignar el jefe directo de un trabajador desde una fecha")
            .WithDescription(
                "Cierra la asignación vigente el día anterior a validFrom y abre otra; la fecha es hoy o antes y va después del inicio de la vigente (el "
                + "historial no se reescribe). Un jefe que depende del trabajador en la cadena se rechaza con 422 ManagerCycleDetected (RF-ADM-009 CA1).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), ManagerContract)
            .RequireIdempotencyKey()
            .Produces<ManagerAssignmentView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        group.MapPost("/employees/{employeeId:guid}/terminate", TerminateAsync).WithName("Employees_Terminate")
            .WithSummary("Dar de baja a un trabajador: último día laborado y motivo")
            .WithDescription(
                "Cierra la relación laboral ese día y la adscripción al día siguiente: desde entonces el trabajador ya no marca (RF-ADM-015 CA1). Los datos "
                + "se conservan según la retención.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), EmploymentContract)
            .RequireIdempotencyKey()
            .Produces<EmploymentChangeView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/employees/{employeeId:guid}/rehire", RehireAsync).WithName("Employees_Rehire")
            .WithSummary("Reingresar a un trabajador dado de baja con una relación laboral nueva")
            .WithDescription(
                "La antigüedad la decide RH (RN-100): la nueva fecha de ingreso, o un día anterior que reconozca en seniorityDate. Mientras la "
                + "organización no acepte el contrato de encargo vigente (GET /dpa), 409 DpaNotAccepted (PRV-001).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), EmploymentContract)
            .RequireIdempotencyKey()
            .Produces<EmploymentChangeView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/employees/{employeeId:guid}/transfer", TransferAsync).WithName("Employees_Transfer")
            .WithSummary("Trasladar a un trabajador a otra razón social o a otro centro desde una fecha")
            .WithDescription(
                "Con otra razón social, la relación vigente termina el día anterior y empieza otra (O-1): las jornadas previas quedan bajo la razón social "
                + "anterior y las siguientes bajo la nueva (RF-ADM-015 CA2); keepSeniority dice si conserva la antigüedad. Con la misma, solo cambia la "
                + "adscripción.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), EmploymentContract)
            .RequireIdempotencyKey()
            .Produces<EmploymentChangeView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> ListEmployeesAsync(
        string? search,
        string? status,
        Guid? workSiteId,
        int? limit,
        string? cursor,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new ListEmployeesQuery(scope, search, status, workSiteId, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> CreateEmployeeAsync(
        NewEmployeeDraft draft, ClaimsPrincipal user, IScopeResolver scopes, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateEmployeeCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/employees/{view.Id}", view)));
    }

    private static async Task<IResult> GetEmployeeAsync(
        Guid employeeId, ClaimsPrincipal user, IScopeResolver scopes, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new GetEmployeeQuery(scope, employeeId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> UpdateEmployeeAsync(
        Guid employeeId,
        PersonDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new UpdateEmployeeCommand(Person(user), scope, employeeId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> ListAssignmentsAsync(
        Guid employeeId, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new ListAssignmentsQuery(scope, employeeId), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ChangeAssignmentAsync(
        Guid employeeId, AssignmentChangeDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new ChangeAssignmentCommand(Person(user), scope, employeeId, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => TypedResults.Created($"{Prefix}/employees/{employeeId}/assignments", view));
    }

    private static async Task<IResult> ListManagersAsync(
        Guid employeeId, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new ListManagersQuery(scope, employeeId), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> AssignManagerAsync(
        Guid employeeId, ManagerDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new AssignManagerCommand(Person(user), scope, employeeId, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => TypedResults.Created($"{Prefix}/employees/{employeeId}/manager", view));
    }

    private static async Task<IResult> TerminateAsync(
        Guid employeeId, TerminationDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Send(new TerminateEmployeeCommand(Person(user), scope, employeeId, draft), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> RehireAsync(
        Guid employeeId, RehireDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Send(new RehireEmployeeCommand(Person(user), scope, employeeId, draft), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> TransferAsync(
        Guid employeeId, TransferDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Send(new TransferEmployeeCommand(Person(user), scope, employeeId, draft), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }
}
