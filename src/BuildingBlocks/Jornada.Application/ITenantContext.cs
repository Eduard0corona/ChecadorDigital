using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// The tenant the current request, message or job runs for (05 §4.3). It comes ONLY from the validated token or BFF session (never from a header, the route
/// or the body), or, in the Worker, from the <c>TenantId</c> that a message or a job carries. Without one, the persistence fails closed: the database returns
/// no row of a business table and saving a tenant-owned entity throws.
/// </summary>
public interface ITenantContext
{
    /// <summary>The current tenant, or <c>null</c> outside a tenant scope.</summary>
    TenantId? TenantId { get; }
}
