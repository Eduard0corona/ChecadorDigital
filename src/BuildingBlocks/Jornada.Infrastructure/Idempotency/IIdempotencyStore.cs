namespace Jornada.Infrastructure.Idempotency;

/// <summary>What the store found for an <c>Idempotency-Key</c> (07 §1.4).</summary>
public enum IdempotencyOutcome
{
    /// <summary>New key: the store recorded it as in progress and the request runs.</summary>
    Started,

    /// <summary>Same key and same body, already answered: the original response is repeated.</summary>
    Replay,

    /// <summary>Same key and another body: 422 <c>IdempotencyKeyReused</c>.</summary>
    Mismatch,

    /// <summary>Same key and same body, still running in another request: 409.</summary>
    InProgress,
}

/// <summary>A stored response, for a replay.</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Headers">The headers to repeat (<c>Content-Type</c>, <c>Location</c>).</param>
/// <param name="Body">The body.</param>
public sealed record StoredResponse(int Status, IReadOnlyDictionary<string, string> Headers, byte[] Body);

/// <summary>The result of <see cref="IIdempotencyStore.BeginAsync"/>.</summary>
/// <param name="Outcome">What was found.</param>
/// <param name="Response">The stored response, for <see cref="IdempotencyOutcome.Replay"/>.</param>
public sealed record IdempotencyBegin(IdempotencyOutcome Outcome, StoredResponse? Response = null);

/// <summary>
/// The records of <c>Idempotency-Key</c> of the current tenant (07 §1.4, 06 §3.12): 24 h, keyed by tenant and key, compared by the hash of the canonical body.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>Looks the key up and, when it is new (or expired), records it as in progress.</summary>
    Task<IdempotencyBegin> BeginAsync(Guid key, byte[] requestHash, CancellationToken cancellationToken);

    /// <summary>Stores the response of a request that <see cref="BeginAsync"/> started.</summary>
    Task CompleteAsync(Guid key, StoredResponse response, CancellationToken cancellationToken);

    /// <summary>Forgets a started key whose request failed (5xx or exception), so the client can retry it.</summary>
    Task AbandonAsync(Guid key, CancellationToken cancellationToken);
}
