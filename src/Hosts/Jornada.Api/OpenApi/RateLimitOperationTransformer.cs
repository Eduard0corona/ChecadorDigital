using System.Text.Json.Nodes;
using Jornada.Api.Problems;
using Jornada.Api.RateLimiting;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi;

namespace Jornada.Api.OpenApi;

/// <summary>
/// The operations that name a rate limiting policy (<c>RequireRateLimiting</c>) declare it in the contract, as the fragment of 07 does: the extension
/// <c>x-rate-limit-policy</c> (07 §1) and the <c>429</c> <c>RateLimited</c> with <c>Retry-After</c> (an integer of at least 1) and the Problem Details of
/// 07 §1.3. The response also declares <c>RateLimit-Policy</c> and <c>RateLimit</c>, which 07 §1.7 sends with it.
/// </summary>
internal sealed class RateLimitOperationTransformer : IOpenApiOperationTransformer
{
    /// <summary>The extension of the policy in the contract (07 §1).</summary>
    public const string PolicyExtension = "x-rate-limit-policy";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<DisableRateLimitingAttribute>().Any() || metadata.OfType<EnableRateLimitingAttribute>().LastOrDefault() is not { PolicyName: { } policy })
        {
            return Task.CompletedTask;
        }

        var document = context.Document ?? throw new InvalidOperationException("The operation is transformed without its document.");
        operation.Extensions ??= new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal);
        operation.Extensions[PolicyExtension] = new JsonNodeExtension(JsonValue.Create(policy));
        operation.Responses ??= [];
        operation.Responses["429"] = new OpenApiResponse
        {
            Description = "Cuota agotada (code " + ProblemCodes.RateLimited + ").",
            Headers = new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal)
            {
                ["Retry-After"] = new OpenApiHeader
                {
                    Description = "Segundos que hay que esperar antes de reintentar.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.Integer, Minimum = "1" },
                },
                [RateLimitResponse.PolicyHeader] = new OpenApiHeader
                {
                    Description = "La cuota de la política y su ventana en segundos (borrador IETF), por ejemplo \"punch-online\";q=12;w=60.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                },
                [RateLimitResponse.LimitHeader] = new OpenApiHeader
                {
                    Description = "Lo que queda de la cuota y los segundos para que haya más (borrador IETF), por ejemplo \"punch-online\";r=0;t=5.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                },
            },
            Content = new Dictionary<string, OpenApiMediaType>(StringComparer.Ordinal)
            {
                ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference(JornadaOpenApiTransformer.ProblemDetailsSchemaName, document) },
            },
        };
        return Task.CompletedTask;
    }
}
