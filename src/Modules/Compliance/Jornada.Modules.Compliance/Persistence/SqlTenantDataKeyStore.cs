using Jornada.Application;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// <see cref="ITenantDataKeyStore"/> over <c>compl.TenantDataKey</c>. Every call opens a context of its own (<see cref="StandaloneTenantDbContextOptions{TContext}"/>),
/// outside the unit of work of the scope: an insert is committed at once, so a key that a value of the command in progress uses survives the rollback of that
/// command, and a read never waits on the transaction of the command. Row-level security still applies: the connection carries the tenant of the scope.
/// </summary>
internal sealed class SqlTenantDataKeyStore(StandaloneTenantDbContextOptions<ComplianceDbContext> options, ITenantContext tenantContext, IClock clock)
    : ITenantDataKeyStore
{
    /// <inheritdoc />
    public async Task<TenantDataKeyRecord?> FindCurrentAsync(TenantId tenant, short keyYear, CancellationToken cancellationToken)
    {
        await using var context = Create(tenant);
        var key = await context.TenantDataKeys.AsNoTracking()
            .Where(key => key.KeyYear == keyYear && key.RetiredAtUtc == null)
            .OrderByDescending(static key => key.KeyVersion)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return key is null ? null : Record(key);
    }

    /// <inheritdoc />
    public async Task<TenantDataKeyRecord?> FindAsync(TenantId tenant, short keyYear, short keyVersion, CancellationToken cancellationToken)
    {
        await using var context = Create(tenant);
        var key = await context.TenantDataKeys.AsNoTracking()
            .SingleOrDefaultAsync(key => key.KeyYear == keyYear && key.KeyVersion == keyVersion, cancellationToken)
            .ConfigureAwait(false);
        return key is null ? null : Record(key);
    }

    /// <inheritdoc />
    public async Task<bool> TryAddAsync(TenantId tenant, TenantDataKeyRecord key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        await using var context = Create(tenant);
        context.TenantDataKeys.Add(new TenantDataKey
        {
            KeyYear = key.KeyYear,
            KeyVersion = key.KeyVersion,
            WrappedDek = key.WrappedDek,
            KekKeyVersion = key.KekKeyVersion,
            Algorithm = key.Algorithm,
            CreatedAtUtc = clock.GetCurrentInstant().ToDateTimeUtc(),
        });
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2627 or 2601 })
        {
            return false;
        }
    }

    private static TenantDataKeyRecord Record(TenantDataKey key) => new(key.KeyYear, key.KeyVersion, key.WrappedDek, key.KekKeyVersion, key.Algorithm);

    // The tenant of the call must be the one of the scope: that is the one the session of the connection carries and the stamping writes.
    private ComplianceDbContext Create(TenantId tenant) =>
        tenantContext.TenantId == tenant
            ? new ComplianceDbContext(options.Options, tenantContext, unitOfWork: null)
            : throw new InvalidOperationException("The data keys are read and written in the tenant scope of their own tenant.");
}
