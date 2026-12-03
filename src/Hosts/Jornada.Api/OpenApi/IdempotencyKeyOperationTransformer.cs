using Jornada.Api.Idempotency;
using Jornada.Api.Problems;
using Jornada.Infrastructure.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Jornada.Api.OpenApi;

/// <summary>
/// Declares <c>Idempotency-Key</c> on the POSTs that take it (<see cref="IdempotencyKeyMetadata"/>, 07 §1.4): the header (a UUID, required or optional) and
/// the responses it adds, 409 while the same key runs, 422 <c>IdempotencyKeyReused</c> and, when required, 428 <c>IdempotencyKeyRequired</c>. The Spectral
/// ruleset of 07 §5 will check the header on every POST that is not idempotent by itself once it runs (with the first endpoint).
/// </summary>
internal sealed class IdempotencyKeyOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        var metadata = context.Description.ActionDescriptor.EndpointMetadata.OfType<IdempotencyKeyMetadata>().LastOrDefault();
        if (metadata is null || !HttpMethods.IsPost(context.Description.HttpMethod ?? string.Empty))
        {
            return Task.CompletedTask;
        }

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = IdempotencyKeyMiddleware.HeaderName,
            In = ParameterLocation.Header,
            Required = metadata.Required,
            Description = metadata.Required
                ? "UUID nuevo por operación. La misma clave con el mismo cuerpo repite la respuesta original (Idempotent-Replayed: true) durante 24 h."
                : "Recomendada: UUID nuevo por operación. La misma clave con el mismo cuerpo repite la respuesta original (Idempotent-Replayed: true) durante 24 h.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
        });

        operation.Responses ??= [];

        // A replay is the original 2xx response plus this header (07 §1.4).
        foreach (var (status, response) in operation.Responses.Where(static r => r.Key.StartsWith('2')).ToList())
        {
            if (response is OpenApiResponse concrete)
            {
                concrete.Headers ??= new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal);
                concrete.Headers[IdempotencyKeyMiddleware.ReplayedHeaderName] = new OpenApiHeader
                {
                    Description = "true cuando la respuesta es la repetición de la original, por la misma Idempotency-Key y el mismo cuerpo.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String, Enum = [System.Text.Json.Nodes.JsonValue.Create("true")] },
                };
                operation.Responses[status] = concrete;
            }
        }

        operation.Responses.TryAdd("400", Problem($"{ProblemCodes.ValidationFailed}: la cabecera Idempotency-Key no es un UUID.", context));
        operation.Responses.TryAdd("409", Problem(
            $"{ProblemCodes.Conflict}: otra solicitud con la misma Idempotency-Key sigue en curso (con Retry-After), o ya se aplicó y su respuesta no se conservó (sin Retry-After: consulta el recurso).",
            context));
        operation.Responses.TryAdd("422", Problem($"{ProblemCodes.IdempotencyKeyReused}: la misma Idempotency-Key con otro cuerpo.", context));
        if (metadata.Required)
        {
            operation.Responses.TryAdd("428", Problem($"{ProblemCodes.IdempotencyKeyRequired}: falta la cabecera Idempotency-Key.", context));
        }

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
