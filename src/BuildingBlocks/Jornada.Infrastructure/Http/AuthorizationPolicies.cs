namespace Jornada.Infrastructure.Http;

/// <summary>
/// The authorization policies the host registers by name, for an operation whose rule is not a permission of the matrix (05 §8.5). An operation with a
/// permission declares it (<c>RequiredPermissionMetadata</c>) and needs no policy.
/// </summary>
public static class AuthorizationPolicies
{
    /// <summary>
    /// A person of a tenant: a session with a tenant and a subject (07 API-Session). The operations of the person on what is theirs, whose rule the handler
    /// applies, require it: the session of the platform, without a tenant, gets a 403 before the handler. 07 API-Exports gives the reads of an export to
    /// "Solicitante, ADM" (BLK-F1-029 part 29e-2).
    /// </summary>
    public const string TenantMember = "member";
}
