using Jornada.Api.Problems;
using Jornada.Api.Session;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Jornada.Api.OpenApi;

/// <summary>
/// The operations that require a caller declare how in the contract (fragment of 07): <c>bearerAuth</c> (access token of Jornada.Identity, mobile app)
/// and/or <c>bffCookie</c> (session of the BFF, web), the header <c>X-CSRF</c> on the methods that change something with the cookie, and the <c>401</c>
/// with the Problem Details of 07 §1.3 (<c>Unauthenticated</c>); with a permission (<c>x-permission</c>), also the <c>403</c> (<c>Forbidden</c>).
/// </summary>
internal sealed class AuthenticationOperationTransformer : IOpenApiOperationTransformer
{
    /// <summary>The name of the Bearer scheme in the contract.</summary>
    public const string BearerSchemeName = "bearerAuth";

    /// <summary>The name of the cookie scheme in the contract.</summary>
    public const string CookieSchemeName = "bffCookie";

    /// <summary>The name of the X-CSRF parameter in the contract.</summary>
    public const string CsrfParameterName = "Csrf";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var authorize = metadata.OfType<IAuthorizeData>().ToList();

        // A permission (05 §8.5) also requires a caller: an endpoint of a module declares only RequiredPermissionMetadata, with no policy of its own.
        var permission = metadata.OfType<RequiredPermissionMetadata>().Any();
        if ((authorize.Count == 0 && !permission) || metadata.OfType<IAllowAnonymous>().Any())
        {
            return Task.CompletedTask;
        }

        var document = context.Document ?? throw new InvalidOperationException("The operation is transformed without its document.");
        var webOnly = authorize.Exists(static data => data.Policy == BffEndpoints.WebSessionPolicy);
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal);
        document.Components.SecuritySchemes[BearerSchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Access token de Jornada.Identity (15 min), con un solo tenant_id (05 §8.1).",
        };
        document.Components.SecuritySchemes[CookieSchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Cookie,
            Name = "__Host-jornada",
            Description = "Web por BFF; los métodos no seguros exigen además la cabecera X-CSRF.",
        };
        document.Components.Parameters ??= new Dictionary<string, IOpenApiParameter>(StringComparer.Ordinal);
        document.Components.Parameters[CsrfParameterName] = new OpenApiParameter
        {
            Name = "X-CSRF",
            In = ParameterLocation.Header,
            Required = false,
            Description = "Obligatoria con la cookie BFF en métodos no seguros.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, Const = "1" },
        };

        // Alternatives (OR): Bearer or the cookie for the endpoints of the person; the cookie only for those of the web session.
        operation.Security ??= [];
        if (!webOnly)
        {
            operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(BearerSchemeName, document)] = [] });
        }

        operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(CookieSchemeName, document)] = [] });
        if (context.Description.HttpMethod is { } method && !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameterReference(CsrfParameterName, document));
        }

        operation.Responses ??= [];
        operation.Responses["401"] = Problem(document, "Sin sesión o token inválido (code " + ProblemCodes.Unauthenticated + ").");
        if (permission)
        {
            operation.Responses["403"] = Problem(document, "Sin el permiso que exige la operación (code " + ProblemCodes.Forbidden + ").");
        }

        return Task.CompletedTask;
    }

    private static OpenApiResponse Problem(OpenApiDocument document, string description) => new()
    {
        Description = description,
        Content = new Dictionary<string, OpenApiMediaType>(StringComparer.Ordinal)
        {
            ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference(JornadaOpenApiTransformer.ProblemDetailsSchemaName, document) },
        },
    };
}
