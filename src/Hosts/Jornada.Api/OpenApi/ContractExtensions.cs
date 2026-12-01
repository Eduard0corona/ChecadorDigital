using System.Text.Json.Nodes;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Jornada.Api.OpenApi;

/// <summary>
/// The extensions every operation of the contract declares (07 §7, note A-10; AI-01 §4.11): <c>x-rf</c> (the functional requirements it implements),
/// <c>x-sec</c> (the security requirements it applies) and <c>x-roles</c> (the roles of 07 §2.3 that may call it, by their abbreviations). The Spectral
/// ruleset requires them and the authorization suite of TST-050 is generated from <c>x-roles</c> (ADR-017).
/// </summary>
/// <param name="Rf">The RF ids (empty when the operation implements none).</param>
/// <param name="Sec">The SEC ids.</param>
/// <param name="Roles">The abbreviations of 07 §2.3 (EMP, MGR, HR, ADM, PAY, AUD, DEV, EXE, KSK, PLA, SUP).</param>
internal sealed record ContractExtensions(string[] Rf, string[] Sec, string[] Roles)
{
    /// <summary>07 §2.3, row API-System, API-Session: every role but the kiosk (which only has <c>time</c>).</summary>
    public static readonly string[] SessionRoles = ["EMP", "MGR", "HR", "ADM", "PAY", "AUD", "DEV", "EXE", "PLA", "SUP"];

    /// <summary>
    /// An anonymous operation (07 §3, "Anónimo"): no role, and no <c>security</c> in the contract. An empty <c>x-roles</c> says that anybody may call it,
    /// so the suite of TST-050 expects no <c>401</c> nor <c>403</c> from it, instead of a role list that the endpoint never checks.
    /// </summary>
    public static readonly string[] Anonymous = [];
}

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
