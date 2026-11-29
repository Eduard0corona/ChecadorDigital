using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Infrastructure.Idempotency;

/// <summary>The <c>Idempotency-Key</c> the current request started (one per DI scope), until its response is stored or it is abandoned.</summary>
internal sealed class IdempotencyClaim
{
    /// <summary>The key, or <c>null</c> when the request runs without one.</summary>
    public Guid? Key { get; set; }
}

/// <summary>
/// Marks the record of the started key <see cref="IdempotencyRecord.Committed"/> in the transaction of each command of the request, right before its commit:
/// the effect of the command and that mark commit together, so a key whose effect happened is never forgotten (07 §1.4: no second effect).
/// </summary>
internal sealed class IdempotencyCommitParticipant(IdempotencyClaim claim, IServiceProvider services) : ICommitParticipant
{
    public async Task BeforeCommitAsync(CancellationToken cancellationToken)
    {
        if (claim.Key is not { } key)
        {
            return;
        }

        // Resolved only here, so the commands of a request without a key never build the context of the api schema.
        var context = services.GetRequiredService<ApiDbContext>();
        await context.IdempotencyRecords
            .Where(record => record.IdempotencyKey == key && record.Status == IdempotencyRecord.InProgress)
            .ExecuteUpdateAsync(setters => setters.SetProperty(record => record.Status, IdempotencyRecord.Committed), cancellationToken)
            .ConfigureAwait(false);
    }
}
