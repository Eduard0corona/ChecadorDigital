namespace Jornada.Infrastructure.Jobs;

/// <summary>
/// Marks a job of the platform, the only kind that runs without a tenant (ADR-012 point 3): it reads only what has no row-level security (for example
/// <c>plat.Tenant</c>) and enqueues one job per tenant. Every other job takes its tenant as an argument, and <see cref="TenantJobFilter"/> refuses it without one.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class PlatformJobAttribute : Attribute;
