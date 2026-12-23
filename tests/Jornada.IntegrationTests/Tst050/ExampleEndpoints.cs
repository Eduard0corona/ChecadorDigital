extern alias Api;
using System.Security.Claims;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Jornada.IntegrationTests.Tst050;

/// <summary>
/// The endpoints of example of TST-050 (10 BLK-F0-007: "TST-050 corre sobre endpoints de ejemplo"), declared the way a module declares its own: under
/// <c>/api/v1</c>, with <c>RequireDeclaredPermissions</c>, each with its permission, its <c>operationId</c> and the extensions of the contract, so they
/// are in the document the suites read. They read the sample table of the tests (<c>sample.SampleRecord</c>, under RLS) through EF Core in the
/// tenant of the token: a record of another tenant does not exist for them.
/// </summary>
internal sealed class ExampleEndpoints : IStartupFilter
{
    /// <summary>The prefix of their paths.</summary>
    public const string Prefix = "/api/v1/examples";

    /// <summary>The prefix of their operation ids, which tells them apart from the operations of the real document.</summary>
    public const string OperationPrefix = "Examples_";

    private const string EndpointRouteBuilderKey = "__EndpointRouteBuilder";

    private static readonly object Contract = new Jornada.Infrastructure.Http.ContractExtensions([], ["SEC-003", "SEC-028", "SEC-029"], []);

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        next(app);
        var routes = app.Properties[EndpointRouteBuilderKey] as IEndpointRouteBuilder ?? throw new InvalidOperationException("No route builder.");

        // Each one straight on the route builder, not in a group: a group mapped this late gets a data source of its own, which routing serves but the
        // document (ApiExplorer) never sees. The convention of the permissions is the same that the host applies to its group.

        // A record by its id, with a permission of O and A (07 §2.3, API-Punches: consultar de otros).
        Declare(routes.MapGet(Prefix + "/records/{recordId:guid}", GetRecordAsync), "GetRecord", Permissions.PunchView);

        // Two records at once, one in the path and one in the query: the mixed ids of the isolation suite (one of this tenant, one of another).
        Declare(routes.MapGet(Prefix + "/records/{recordId:guid}/compare", CompareRecordsAsync), "CompareRecords", Permissions.PunchView);

        // The records of one employee (the id of a record stands for the employee): the permission, then the employee in its scope (05 §4.6).
        Declare(routes.MapGet(Prefix + "/employees/{employeeId:guid}/records", GetEmployeeRecordsAsync), "GetEmployeeRecords", Permissions.TimesheetView);

        // No id in the path, a permission of the administrator only (07 §2.3, API-Roles).
        Declare(routes.MapGet(Prefix + "/roles", static () => TypedResults.Ok(Roles.All.Select(static role => role.Code).ToArray())), "ListRoles", Permissions.RoleManage);
    };

    private static void Declare(RouteHandlerBuilder endpoint, string name, PermissionCode permission) =>
        Api::Jornada.Api.Auth.PermissionAuthorization.RequireDeclaredPermissions(
            endpoint.WithName(OperationPrefix + name).WithTags("Examples").WithMetadata(new RequiredPermissionMetadata(permission), Contract));

    private static async Task<Results<Ok<ExampleRecord>, NotFound>> GetRecordAsync(Guid recordId, SampleDbContext context, CancellationToken cancellationToken)
    {
        var record = await context.Records.AsNoTracking().FirstOrDefaultAsync(record => record.Id == recordId, cancellationToken);
        return record is null ? TypedResults.NotFound() : TypedResults.Ok(new ExampleRecord(record.Id, record.Note));
    }

    private static async Task<Results<Ok<ExampleRecord[]>, NotFound>> CompareRecordsAsync(
        Guid recordId, Guid otherRecordId, SampleDbContext context, CancellationToken cancellationToken)
    {
        // Both through RLS: a record of another tenant does not exist here, whichever of the two it is.
        var records = await context.Records.AsNoTracking().Where(record => record.Id == recordId || record.Id == otherRecordId)
            .Select(static record => new ExampleRecord(record.Id, record.Note)).ToArrayAsync(cancellationToken);
        return records.Length == (recordId == otherRecordId ? 1 : 2) ? TypedResults.Ok(records) : TypedResults.NotFound();
    }

    private static async Task<Results<Ok<ExampleRecord[]>, NotFound>> GetEmployeeRecordsAsync(
        Guid employeeId, ClaimsPrincipal user, IAuthorizationService authorization, SampleDbContext context, CancellationToken cancellationToken)
    {
        // Outside the scope, or of another tenant (RLS keeps it out of the query): either way it does not exist for the caller (07 §2.3); the empty UUID
        // names no one, and EmployeeId.From refuses it, so it is the same 404.
        if (employeeId == Guid.Empty)
        {
            return TypedResults.NotFound();
        }

        var inScope = await authorization.AuthorizeAsync(user, EmployeeId.From(employeeId), Permissions.TimesheetView.Value);
        if (!inScope.Succeeded)
        {
            return TypedResults.NotFound();
        }

        var records = await context.Records.AsNoTracking().Where(record => record.Id == employeeId)
            .Select(static record => new ExampleRecord(record.Id, record.Note)).ToArrayAsync(cancellationToken);
        return records.Length == 0 ? TypedResults.NotFound() : TypedResults.Ok(records);
    }
}

/// <summary>A record of the sample table, as the endpoints of example answer it.</summary>
internal sealed record ExampleRecord(Guid Id, string Note);
