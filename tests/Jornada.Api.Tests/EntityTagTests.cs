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
/// The optimistic concurrency of 07 §1.6: the <c>ETag</c> of a version (<c>"&lt;RowVersion in base64url&gt;"</c>), the <c>If-Match</c> that names one, and
/// their declaration in the OpenAPI document. The middleware (428 without the header) and the handlers (412) are tested end to end in the integration
/// tests of the structure (StructureEndpointsTests).
/// </summary>
public sealed class EntityTagTests
{
    private static readonly byte[] Version = [0, 0, 0, 0, 0, 0, 0x07, 0xD1];

    [Fact]
    public void A_version_is_a_strong_tag_of_its_rowversion_in_base64url_and_reads_back()
    {
        var etag = EntityTags.Format(Version);
        etag.ShouldBe("\"AAAAAAAAB9E\"");
        EntityTags.Parse(etag).ShouldBe(Version);
        EntityTags.Parse("  " + etag + " ").ShouldBe(Version, "the spaces around a header value are not part of it");
        EntityTags.Format([0xFF, 0xEF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFE]).ShouldBe("\"_-________4\"", "base64url, never + or /");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("*")] // any version would defeat the check
    [InlineData("W/\"AAAAAAAAB9E\"")] // a weak tag never matches under the strong comparison of If-Match
    [InlineData("AAAAAAAAB9E")] // not quoted
    [InlineData("\"AAAAAAAAB9E\", \"AAAAAAAAB9F\"")] // a list: this API hands out one version per resource
    [InlineData("\"AAAAAAAAB9\"")] // 7 bytes and a half
    [InlineData("\"AAAAAAAAAAAAAAA\"")] // more than 8 bytes
    [InlineData("\"AAAAAAAAB+E\"")] // base64, not base64url
    [InlineData("\"\"")]
    public void An_if_match_that_does_not_name_one_of_our_versions_names_none(string? ifMatch) => EntityTags.Parse(ifMatch).ShouldBeNull();

    [Fact]
    public async Task An_operation_that_returns_a_version_declares_its_etag_and_one_that_changes_it_requires_if_match_with_its_412_and_428()
    {
        var read = await TransformAsync("GET", new EntityTagMetadata(RequiresIfMatch: false));
        read.Responses!["200"].Headers!.ContainsKey("ETag").ShouldBeTrue();
        (read.Parameters ?? []).ShouldBeEmpty();
        read.Responses.Keys.ShouldBe(["200"]);

        // ApiExplorer already declared the header the handler binds: one parameter remains, required.
        var change = await TransformAsync("PUT", new EntityTagMetadata(RequiresIfMatch: true), new OpenApiParameter { Name = "if-match", In = ParameterLocation.Header });
        change.Responses!["200"].Headers!.ContainsKey("ETag").ShouldBeTrue();
        var header = change.Parameters!.ShouldHaveSingleItem();
        header.Name.ShouldBe(EntityTags.IfMatchHeader);
        header.In.ShouldBe(ParameterLocation.Header);
        header.Required.ShouldBeTrue();
        foreach (var status in new[] { "412", "428" })
        {
            change.Responses[status].Content!["application/problem+json"].Schema.ShouldBeOfType<OpenApiSchemaReference>().Reference.Id.ShouldBe("ProblemDetails");
        }

        var plain = await TransformAsync("GET", metadata: null);
        (plain.Responses!["200"].Headers ?? new Dictionary<string, IOpenApiHeader>()).ShouldBeEmpty();
    }

    private static async Task<OpenApiOperation> TransformAsync(string method, EntityTagMetadata? metadata, OpenApiParameter? declared = null)
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var context = new OpenApiOperationTransformerContext
        {
            DocumentName = OpenApiSetup.DocumentName,
            Description = new ApiDescription
            {
                HttpMethod = method,
                ActionDescriptor = new ActionDescriptor { EndpointMetadata = metadata is null ? [] : [metadata] },
            },
            ApplicationServices = services,
            Document = new OpenApiDocument(),
        };
        var operation = new OpenApiOperation
        {
            Parameters = declared is null ? null : [declared],
            Responses = new OpenApiResponses { ["200"] = new OpenApiResponse { Description = "OK." } },
        };
        await new EntityTagOperationTransformer().TransformAsync(operation, context, TestContext.Current.CancellationToken);
        return operation;
    }
}
