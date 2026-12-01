using Jornada.Api.Problems;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Jornada.Api.OpenApi;

/// <summary>
/// The operations that require a caller declare it in the contract (07 §2, fragment of 07): the <c>bearerAuth</c> scheme (access token of Jornada.Identity)
/// and the <c>401</c> answer with the Problem Details of 07 §1.3 (<c>Unauthenticated</c>). The cookie of the BFF joins in part 3b of BLK-F0-006.
/// </summary>
internal sealed class AuthenticationOperationTransformer : IOpenApiOperationTransformer
{
    /// <summary>The name of the scheme in the contract.</summary>
    public const string BearerSchemeName = "bearerAuth";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (!metadata.OfType<IAuthorizeData>().Any() || metadata.OfType<IAllowAnonymous>().Any())
        {
            return Task.CompletedTask;
        }

        var document = context.Document ?? throw new InvalidOperationException("The operation is transformed without its document.");
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal);
        document.Components.SecuritySchemes[BearerSchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Access token de Jornada.Identity (15 min), con un solo tenant_id (05 §8.1).",
        };
        operation.Security ??= [];
        operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(BearerSchemeName, document)] = [] });
        operation.Responses ??= [];
        operation.Responses["401"] = new OpenApiResponse
        {
            Description = "Sin sesión o token inválido (code " + ProblemCodes.Unauthenticated + ").",
            Content = new Dictionary<string, OpenApiMediaType>(StringComparer.Ordinal)
            {
                ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference(JornadaOpenApiTransformer.ProblemDetailsSchemaName, document) },
            },
        };
        return Task.CompletedTask;
    }
}
