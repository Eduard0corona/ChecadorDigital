using Microsoft.OpenApi;

namespace Jornada.Api.OpenApi;

/// <summary>Registration of the OpenAPI 3.1 document of the public API (05 §14.1, ADR-017).</summary>
public static class OpenApiSetup
{
    /// <summary>Name of the document, also the name of the generated file (<c>openapi/v1.json</c>).</summary>
    public const string DocumentName = "v1";

    /// <summary>Registers the <c>v1</c> document, written to <c>openapi/v1.json</c> at build time and served live in Development.</summary>
    public static IServiceCollection AddJornadaOpenApi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOpenApi(DocumentName, options =>
        {
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddDocumentTransformer<JornadaOpenApiTransformer>();
            options.AddOperationTransformer<IdempotencyKeyOperationTransformer>();
            options.AddOperationTransformer<EntityTagOperationTransformer>();
            options.AddOperationTransformer<NoStoreOperationTransformer>();
            options.AddOperationTransformer<HtmlPageOperationTransformer>();
            options.AddOperationTransformer<AuthenticationOperationTransformer>();
            options.AddOperationTransformer<ContractExtensionsOperationTransformer>();
            options.AddOperationTransformer<RateLimitOperationTransformer>();
        });
        return services;
    }
}
