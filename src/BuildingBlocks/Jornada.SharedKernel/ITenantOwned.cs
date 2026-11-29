namespace Jornada.SharedKernel;

/// <summary>
/// An entity that belongs to one tenant (ADR-002, 05 §4.1). Its table carries the <c>TenantId</c> column, the row-level security policy of the database filters
/// and blocks it by the tenant of the session, the persistence adds the query filter named <c>"Tenant"</c> to it, and saving stamps the tenant of the context
/// on a new entity and refuses one of another tenant. Every business entity implements it; only the infrastructure schemas (<c>plat</c>, <c>identity</c>,
/// <c>outbox</c>, <c>hangfire</c>) have tables without it.
/// </summary>
public interface ITenantOwned
{
    /// <summary>The tenant the entity belongs to. A new entity may leave it unset (<c>default</c>): saving stamps the tenant of the context.</summary>
    TenantId TenantId { get; }
}
