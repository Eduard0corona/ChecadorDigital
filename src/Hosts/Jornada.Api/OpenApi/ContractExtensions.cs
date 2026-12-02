using System.Text.Json.Nodes;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Jornada.Api.OpenApi;

/// <summary>Writes the <see cref="ContractExtensions"/> of each endpoint into its operation.</summary>
internal sealed class ContractExtensionsOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<ContractExtensions>().LastOrDefault() is not { } extensions)
        {
            return Task.CompletedTask;
        }

        operation.Extensions ??= new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal);
        operation.Extensions["x-rf"] = Array(extensions.Rf);
        operation.Extensions["x-sec"] = Array(extensions.Sec);

        // An operation with a permission (07 §1: x-permission) publishes the roles the matrix gives it, in the columns of 07 §2.3; the others (anonymous,
        // any session) publish what they declare.
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<RequiredPermissionMetadata>().LastOrDefault() is { } required)
        {
            operation.Extensions["x-permission"] = new JsonNodeExtension(JsonValue.Create(required.Permission.Value));
            operation.Extensions["x-roles"] = Array([.. PermissionMatrix.RolesWith(required.Permission).Select(static role => role.Abbreviation).Distinct()]);
        }
        else
        {
            operation.Extensions["x-roles"] = Array(extensions.Roles);
        }

        return Task.CompletedTask;
    }

    private static JsonNodeExtension Array(string[] values) => new(new JsonArray([.. values.Select(static value => (JsonNode)JsonValue.Create(value))]));
}
