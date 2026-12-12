using Jornada.Api.Auth;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The convention that turns the permission an endpoint declares into a requirement of its policy (05 §8.5), and the guard over the real host: every
/// endpoint that declares a permission requires it, and none is anonymous. No database.
/// </summary>
public sealed class PermissionConventionTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public void A_declared_permission_joins_the_policy_of_the_endpoint_even_next_to_another_policy()
    {
        var endpoints = Build(group =>
        {
            group.MapGet("/view", () => "ok").WithMetadata(new RequiredPermissionMetadata(Permissions.PunchView));
            group.MapGet("/admin", () => "ok").RequireAuthorization("some-policy").WithMetadata(new RequiredPermissionMetadata(Permissions.RoleManage));
            group.MapGet("/session", () => "ok").RequireAuthorization("some-policy");
        });

        endpoints["/view"].Metadata.GetOrderedMetadata<IAuthorizationRequirementData>().SelectMany(static data => data.GetRequirements())
            .ShouldBe([new PermissionRequirement(Permissions.PunchView)]);
        endpoints["/admin"].Metadata.GetOrderedMetadata<IAuthorizationRequirementData>().SelectMany(static data => data.GetRequirements())
            .ShouldBe([new PermissionRequirement(Permissions.RoleManage)], "the permission is required whatever other policy the endpoint has");
        endpoints["/session"].Metadata.GetOrderedMetadata<IAuthorizationRequirementData>().ShouldBeEmpty();
    }

    [Fact]
    public void A_permission_outside_the_matrix_or_next_to_an_anonymous_endpoint_fails_the_host()
    {
        Should.Throw<InvalidOperationException>(() => Build(group =>
            group.MapGet("/x", () => "ok").WithMetadata(new RequiredPermissionMetadata(new PermissionCode("Nowhere.ToBeFound")))))
            .Message.ShouldContain("not in PermissionMatrix");
        Should.Throw<InvalidOperationException>(() => Build(group =>
            group.MapGet("/x", () => "ok").AllowAnonymous().WithMetadata(new RequiredPermissionMetadata(Permissions.PunchView))))
            .Message.ShouldContain("allows anonymous callers");
    }

    [Fact]
    public void SEC_028_every_endpoint_of_the_host_that_declares_a_permission_requires_it_and_none_is_anonymous()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;

        foreach (var endpoint in endpoints.Where(static endpoint => endpoint.Metadata.GetMetadata<RequiredPermissionMetadata>() is not null))
        {
            var declared = endpoint.Metadata.GetOrderedMetadata<RequiredPermissionMetadata>().Select(static metadata => metadata.Permission);
            endpoint.Metadata.GetOrderedMetadata<PermissionRequirement>().Select(static requirement => requirement.Permission).ShouldBe(declared, endpoint.DisplayName);
            endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull(endpoint.DisplayName);
        }

        // Every endpoint declares how it is authorized: a permission, a policy, or that it is anonymous (the rest falls on the denial).
        endpoints.OfType<RouteEndpoint>()
            .Where(static endpoint => endpoint.Metadata.GetMetadata<IAuthorizeData>() is null && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
                && endpoint.Metadata.GetMetadata<RequiredPermissionMetadata>() is null)
            .Select(static endpoint => endpoint.RoutePattern.RawText)
            .ShouldBeEmpty("an endpoint without a declaration would be denied to everybody: declare it");
    }

    private static Dictionary<string, RouteEndpoint> Build(Action<RouteGroupBuilder> map)
    {
        var builder = WebApplication.CreateBuilder();
        var app = builder.Build();
        map(app.MapGroup(string.Empty).RequireDeclaredPermissions());
        return ((IEndpointRouteBuilder)app).DataSources.SelectMany(static source => source.Endpoints).OfType<RouteEndpoint>()
            .ToDictionary(static endpoint => endpoint.RoutePattern.RawText!, StringComparer.Ordinal);
    }
}

/// <summary>The contract of an operation with a permission: <c>x-permission</c> and the roles the matrix gives it in <c>x-roles</c> (07 §1, §2.3).</summary>
public sealed class PermissionContractTests
{
    [Fact]
    public async Task An_operation_with_a_permission_publishes_it_and_the_roles_that_the_matrix_gives_it()
    {
        var operation = await TransformAsync(
            new RequiredPermissionMetadata(Permissions.PunchView),
            new Jornada.Infrastructure.Http.ContractExtensions([], ["SEC-028"], Jornada.Infrastructure.Http.ContractExtensions.SessionRoles));

        Value(operation, "x-permission").ShouldBe("\"Punch.View\"");
        Value(operation, "x-roles").ShouldBe("[\"MGR\",\"HR\",\"ADM\",\"PAY\",\"AUD\",\"SUP\"]", "07 §2.3 (consultar de otros), not what the endpoint declared");
    }

    [Fact]
    public async Task An_operation_without_a_permission_publishes_the_roles_it_declares_and_no_permission()
    {
        var operation = await TransformAsync(new Jornada.Infrastructure.Http.ContractExtensions([], ["SEC-026"], Jornada.Infrastructure.Http.ContractExtensions.SessionRoles));

        operation.Extensions!.ContainsKey("x-permission").ShouldBeFalse();
        Value(operation, "x-roles").ShouldBe("[\"EMP\",\"MGR\",\"HR\",\"ADM\",\"PAY\",\"AUD\",\"DEV\",\"EXE\",\"PLA\",\"SUP\"]");
    }

    [Fact]
    public async Task An_operation_with_only_a_permission_requires_a_caller_and_answers_401_and_403()
    {
        // The way a module declares an endpoint: a permission and no policy of its own (05 §8.5). It is not anonymous: Bearer or the cookie, X-CSRF with
        // the cookie on an unsafe method, and the Problem Details of 401 and 403.
        var operation = new Microsoft.OpenApi.OpenApiOperation();
        var context = new Microsoft.AspNetCore.OpenApi.OpenApiOperationTransformerContext
        {
            DocumentName = "v1",
            Document = new Microsoft.OpenApi.OpenApiDocument(),
            Description = new Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription
            {
                HttpMethod = "POST",
                ActionDescriptor = new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor { EndpointMetadata = [new RequiredPermissionMetadata(Permissions.TimesheetManage)] },
            },
            ApplicationServices = new ServiceCollection().BuildServiceProvider(),
        };

        await new Jornada.Api.OpenApi.AuthenticationOperationTransformer().TransformAsync(operation, context, TestContext.Current.CancellationToken);

        operation.Security.ShouldNotBeNull().SelectMany(static requirement => requirement.Keys).Select(static scheme => scheme.Reference.Id)
            .ShouldBe(["bearerAuth", "bffCookie"]);
        operation.Responses.ShouldNotBeNull().Keys.ShouldBe(["401", "403"], ignoreOrder: true);
        operation.Parameters.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBeOfType<Microsoft.OpenApi.OpenApiParameterReference>().Reference.Id.ShouldBe("Csrf");
    }

    private static async Task<Microsoft.OpenApi.OpenApiOperation> TransformAsync(params object[] metadata)
    {
        var operation = new Microsoft.OpenApi.OpenApiOperation();
        var context = new Microsoft.AspNetCore.OpenApi.OpenApiOperationTransformerContext
        {
            DocumentName = "v1",
            Description = new Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription
            {
                ActionDescriptor = new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor { EndpointMetadata = [.. metadata] },
            },
            ApplicationServices = new ServiceCollection().BuildServiceProvider(),
        };
        await new Jornada.Api.OpenApi.ContractExtensionsOperationTransformer().TransformAsync(operation, context, TestContext.Current.CancellationToken);
        return operation;
    }

    private static string Value(Microsoft.OpenApi.OpenApiOperation operation, string name)
    {
        var extension = operation.Extensions![name].ShouldBeOfType<Microsoft.OpenApi.JsonNodeExtension>();
        return extension.Node.ToJsonString();
    }
}
