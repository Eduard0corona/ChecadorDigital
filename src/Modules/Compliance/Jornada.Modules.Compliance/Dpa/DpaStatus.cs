using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Organization.Contracts.Dpa;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.Dpa;

/// <summary>
/// <see cref="IDpaStatus"/> over <c>compl.DpaAcceptance</c>: an acceptance of <see cref="DpaDocument.Version"/> by the tenant in scope. It reads on the
/// shared connection of the command that asks, so it sees the tenant of its session (RLS) and never another; without a tenant it sees no rows and answers
/// no (it fails closed).
/// </summary>
internal sealed class DpaStatus(ComplianceDbContext context) : IDpaStatus
{
    public async ValueTask<bool> IsAcceptedAsync(CancellationToken cancellationToken) =>
        await context.DpaAcceptances.AsNoTracking().AnyAsync(row => row.DpaVersion == DpaDocument.Version, cancellationToken).ConfigureAwait(false);
}
