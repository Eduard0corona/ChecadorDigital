using Jornada.Api.Problems;
using Jornada.Infrastructure.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Jornada.Api.OpenApi;

/// <summary>
/// Declares the optimistic concurrency of 07 §1.6 on the operations that take part in it (<see cref="EntityTagMetadata"/>): the <c>ETag</c> header of
/// their 2xx responses and, when they require it, the header <c>If-Match</c> (required) with the 412 <c>ConcurrencyConflict</c> and 428
/// <c>PreconditionRequired</c> it adds.
/// </summary>
internal sealed class EntityTagOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        var metadata = context.Description.ActionDescriptor.EndpointMetadata.OfType<EntityTagMetadata>().LastOrDefault();
        if (metadata is null)
        {
            return Task.CompletedTask;
        }

        operation.Responses ??= [];
        foreach (var (status, response) in operation.Responses.Where(static r => r.Key.StartsWith('2')).ToList())
        {
            if (response is OpenApiResponse concrete)
            {
                concrete.Headers ??= new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal);
                concrete.Headers["ETag"] = new OpenApiHeader
                {
                    Description = "Versión del recurso (\"<RowVersion en base64url>\"); se envía de vuelta en If-Match para cambiarlo.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                };
                operation.Responses[status] = concrete;
            }
        }

        if (!metadata.RequiresIfMatch)
        {
            return Task.CompletedTask;
        }

        // The handler binds If-Match from the header, so ApiExplorer may have declared it already: one parameter, required and described here.
        operation.Parameters ??= [];
        var existing = operation.Parameters.FirstOrDefault(static parameter =>
            parameter.In == ParameterLocation.Header && string.Equals(parameter.Name, EntityTags.IfMatchHeader, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            operation.Parameters.Remove(existing);
        }

        operation.Parameters.Add(new OpenApiParameter
        {
            Name = EntityTags.IfMatchHeader,
            In = ParameterLocation.Header,
            Required = true,
            Description = "La ETag de la última lectura del recurso. Si cambió desde entonces, 412 ConcurrencyConflict: vuelve a leerlo y aplica el cambio sobre la versión nueva.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        });
        operation.Responses.TryAdd("412", Problem($"{ProblemCodes.ConcurrencyConflict}: el recurso cambió desde la lectura cuya ETag se envió en If-Match.", context));
        operation.Responses.TryAdd("428", Problem($"{ProblemCodes.PreconditionRequired}: falta la cabecera If-Match.", context));
        return Task.CompletedTask;
    }

    private static OpenApiResponse Problem(string description, OpenApiOperationTransformerContext context) => new()
    {
        Description = description,
        Content = new Dictionary<string, OpenApiMediaType>(StringComparer.Ordinal)
        {
            ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference(JornadaOpenApiTransformer.ProblemDetailsSchemaName, context.Document) },
        },
    };
}
