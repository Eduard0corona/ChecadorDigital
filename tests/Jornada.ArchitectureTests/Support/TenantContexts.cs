using System.Reflection;
using Jornada.Application;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.ArchitectureTests.Support;

/// <summary>
/// How rule 3 builds a module context that derives from <c>TenantDbContext</c> (BLK-F0-004): the options, a tenant context with no tenant for an
/// <see cref="ITenantContext"/> parameter (the model does not depend on the tenant: the filter reads it per query), and <c>null</c> for any other parameter
/// (the unit of work is optional). Passed to <c>SchemaOwnership</c> instead of weakening the rule.
/// </summary>
internal static class TenantContexts
{
    public static DbContext Create(Type contextType, DbContextOptions options)
    {
        var constructor = contextType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .OrderBy(c => c.GetParameters().Length)
            .FirstOrDefault(c => c.GetParameters().Any(p => p.ParameterType.IsAssignableFrom(options.GetType())))
            ?? throw new InvalidOperationException($"{contextType.FullName} has no constructor that takes DbContextOptions.");
        var arguments = constructor.GetParameters()
            .Select(object? (p) => p.ParameterType.IsAssignableFrom(options.GetType()) ? options : p.ParameterType == typeof(ITenantContext) ? NoTenant.Instance : null)
            .ToArray();
        return (DbContext)constructor.Invoke(arguments);
    }

    private sealed class NoTenant : ITenantContext
    {
        public static readonly NoTenant Instance = new();

        public TenantId? TenantId => null;
    }
}
