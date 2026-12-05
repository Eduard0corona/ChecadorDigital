using Jornada.Infrastructure.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Jornada.Api.OpenApi;

/// <summary>
/// Declares <c>Cache-Control: no-store</c> on the 2xx of the operations whose answers no cache may keep (<see cref="NoStoreMetadata"/>), as the fragment of
/// 07 declares it for <c>GET /time</c> (<c>schema: { type: string, const: no-store }</c>).
/// </summary>
internal sealed class NoStoreOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Description.ActionDescriptor.EndpointMetadata.OfType<NoStoreMetadata>().Any())
        {
            return Task.CompletedTask;
        }

        operation.Responses ??= [];
        foreach (var (status, response) in operation.Responses.Where(static r => r.Key.StartsWith('2')).ToList())
        {
            if (response is OpenApiResponse concrete)
            {
                concrete.Headers ??= new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal);
                concrete.Headers["Cache-Control"] = new OpenApiHeader
                {
                    Description = "La respuesta no se guarda en ninguna caché.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String, Const = NoStoreMetadata.CacheControl },
                };
                operation.Responses[status] = concrete;
            }
        }

        return Task.CompletedTask;
    }
}
