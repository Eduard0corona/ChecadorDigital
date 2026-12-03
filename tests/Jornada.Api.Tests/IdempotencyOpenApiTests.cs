using Jornada.Api.Idempotency;
using Jornada.Api.OpenApi;
using Jornada.Infrastructure.Http;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The OpenAPI declaration of <c>Idempotency-Key</c> (07 §1.4, §5): the header and its 422 and 428 on the POSTs that take it. No endpoint of the real host
/// takes it yet and the test endpoints are mapped after the API explorer reads the routes, so the transformer runs here on hand-made descriptions.
/// </summary>
public sealed class IdempotencyOpenApiTests
{
    [Fact]
    public async Task A_post_that_requires_the_key_declares_a_required_uuid_header_and_its_422_and_428()
    {
        var operation = await TransformAsync("POST", new IdempotencyKeyMetadata(Required: true));

        var header = operation.Parameters!.Single(parameter => parameter.Name == IdempotencyKeyMiddleware.HeaderName);
        header.In.ShouldBe(ParameterLocation.Header);
        header.Required.ShouldBeTrue();
        header.Schema!.Format.ShouldBe("uuid");
        operation.Responses!["201"].Headers!.ContainsKey(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeTrue("a replay is the 2xx plus this header (07 §1.4)");
        foreach (var status in new[] { "400", "409", "422", "428" })
        {
            var schema = operation.Responses![status].Content!["application/problem+json"].Schema.ShouldBeOfType<OpenApiSchemaReference>();
            schema.Reference.Id.ShouldBe("ProblemDetails");
        }
    }

    [Fact]
    public async Task A_transition_action_declares_an_optional_header_and_no_428()
    {
        var operation = await TransformAsync("POST", new IdempotencyKeyMetadata(Required: false));

        operation.Parameters!.Single(parameter => parameter.Name == IdempotencyKeyMiddleware.HeaderName).Required.ShouldBeFalse();
        operation.Responses!.ContainsKey("422").ShouldBeTrue();
        operation.Responses.ContainsKey("428").ShouldBeFalse();
    }

    [Fact]
    public async Task An_operation_without_the_metadata_or_that_is_not_a_post_declares_nothing()
    {
        var withoutMetadata = await TransformAsync("POST", metadata: null);
        var put = await TransformAsync("PUT", new IdempotencyKeyMetadata(Required: true));

        foreach (var operation in new[] { withoutMetadata, put })
        {
            (operation.Parameters ?? []).ShouldBeEmpty();
            operation.Responses!.Keys.ShouldBe(["201"]);
            (operation.Responses["201"].Headers ?? new Dictionary<string, IOpenApiHeader>()).ShouldBeEmpty();
        }
    }

    private static async Task<OpenApiOperation> TransformAsync(string method, IdempotencyKeyMetadata? metadata)
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var description = new ApiDescription
        {
            HttpMethod = method,
            ActionDescriptor = new ActionDescriptor { EndpointMetadata = metadata is null ? [] : [metadata] },
        };
        var context = new OpenApiOperationTransformerContext
        {
            DocumentName = OpenApiSetup.DocumentName,
            Description = description,
            ApplicationServices = services,
            Document = new OpenApiDocument(),
        };
        var operation = new OpenApiOperation { Responses = new OpenApiResponses { ["201"] = new OpenApiResponse { Description = "Creado." } } };
        await new IdempotencyKeyOperationTransformer().TransformAsync(operation, context, TestContext.Current.CancellationToken);
        return operation;
    }
}
