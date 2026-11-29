using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Tenancy;

/// <summary>
/// The tenant of the current asynchronous flow (05 §4.3). The request pipeline opens it from the validated token or BFF session (BLK-F0-006), and the Worker
/// from the <c>TenantId</c> of each message or job (BLK-F0-005), always before any data is touched; it flows into the awaited calls and ends when the returned
/// handle is disposed. Processes that work on several tenants iterate them and open one scope per tenant: there is no "all tenants" scope.
/// </summary>
public static class TenantScope
{
    private static readonly AsyncLocal<TenantId?> Ambient = new();

    /// <summary>The tenant of the current flow, or <c>null</c> outside a scope.</summary>
    public static TenantId? Current => Ambient.Value;

    /// <summary>
    /// Opens a scope for <paramref name="tenantId"/> until the returned handle is disposed. A scope for the same tenant may be opened inside another (it is
    /// the same tenant); one for ANOTHER tenant may not: a connection opened in the outer scope already carries its tenant in a read-only session context,
    /// so switching inside would mix two tenants in one flow.
    /// </summary>
    /// <param name="tenantId">The tenant. The empty id is refused.</param>
    /// <returns>The handle that restores the previous state when disposed.</returns>
    /// <exception cref="InvalidOperationException">A scope for another tenant is already open in this flow.</exception>
    public static IDisposable Begin(TenantId tenantId)
    {
        if (tenantId == default)
        {
            throw new ArgumentException("The empty tenant id is not a tenant.", nameof(tenantId));
        }

        var previous = Ambient.Value;
        if (previous is { } open && open != tenantId)
        {
            throw new InvalidOperationException(
                "A tenant scope for another tenant is already open in this flow; end it before opening a scope for another tenant (05 §4.3: one tenant per flow).");
        }

        Ambient.Value = tenantId;
        return new Scope(previous);
    }

    private sealed class Scope(TenantId? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Ambient.Value = previous;
        }
    }
}
