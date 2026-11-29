using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Infrastructure.Idempotency;

/// <summary>The <c>Idempotency-Key</c> the current request started (one per DI scope), until its response is stored or it is abandoned.</summary>
internal sealed class IdempotencyClaim
{
    /// <summary>The key, or <c>null</c> when the request runs without one.</summary>
    public Guid? Key { get; set; }

    /// <summary>The identity of the record of this request (its <c>CreatedAtUtc</c>): after its lease, a retry may own the key with another record.</summary>
    public DateTime StartedAtUtc { get; set; }
}

/// <summary>
/// Marks the record of the started key <see cref="IdempotencyRecord.Committed"/> in the transaction of each command of the request, right before its commit:
/// the effect of the command and that mark commit together, so a key whose effect happened is never forgotten (07 §1.4: no second effect). When the
/// record is no longer the one of this request (it outlived its lease and a retry took the key over), the mark throws
/// <see cref="IdempotencyKeyLostException"/> and the command rolls back: the retry owns the effect.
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
        var startedAtUtc = claim.StartedAtUtc;

        // In progress for the first command of the request, already committed for a later one; any other status, or another record, is not ours.
        var marked = await context.IdempotencyRecords
            .Where(record => record.IdempotencyKey == key
                && record.CreatedAtUtc == startedAtUtc
                && (record.Status == IdempotencyRecord.InProgress || record.Status == IdempotencyRecord.Committed))
            .ExecuteUpdateAsync(setters => setters.SetProperty(record => record.Status, IdempotencyRecord.Committed), cancellationToken)
            .ConfigureAwait(false);
        if (marked != 1)
        {
            throw new IdempotencyKeyLostException();
        }
    }
}

/// <summary>
/// The request outlived the lease of its <c>Idempotency-Key</c> and a retry took it over: its command must not commit, or the key would have two effects
/// (07 §1.4). The command rolls back; the client gets the outcome of the retry when it repeats the request.
/// </summary>
public sealed class IdempotencyKeyLostException : Exception
{
    /// <summary>Creates the exception (the message carries no data of the request).</summary>
    public IdempotencyKeyLostException()
        : base("The Idempotency-Key of the request was taken over by a retry after its lease ended; the command rolls back.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public IdempotencyKeyLostException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    public IdempotencyKeyLostException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
