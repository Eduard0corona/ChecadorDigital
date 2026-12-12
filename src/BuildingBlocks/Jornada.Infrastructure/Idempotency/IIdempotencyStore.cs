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

    /// <summary>Same key and same body, still running in another request: 409, retry in a few seconds.</summary>
    InProgress,

    /// <summary>
    /// Same key and same body, whose command committed but whose response was not stored (the process died before, or the request failed after the
    /// commit): the effect happened and the original response is gone. Never run again; the client reads the resource instead of retrying.
    /// </summary>
    AppliedWithoutResponse,
}

/// <summary>A stored response, for a replay.</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Headers">The headers to repeat (<c>Content-Type</c>, <c>Location</c>, <c>ETag</c>, <c>Last-Modified</c>, <c>Retry-After</c>).</param>
/// <param name="Body">The body.</param>
public sealed record StoredResponse(int Status, IReadOnlyDictionary<string, string> Headers, byte[] Body);

/// <summary>The result of <see cref="IIdempotencyStore.BeginAsync"/>.</summary>
/// <param name="Outcome">What was found.</param>
/// <param name="Response">The stored response, for <see cref="IdempotencyOutcome.Replay"/>.</param>
/// <param name="StartedAtUtc">
/// For <see cref="IdempotencyOutcome.Started"/>, the identity of the record this request owns: after its lease ends a retry may take the key over with a
/// record of its own, and <see cref="IIdempotencyStore.CompleteAsync"/> and <see cref="IIdempotencyStore.AbandonAsync"/> then touch nothing.
/// </param>
public sealed record IdempotencyBegin(IdempotencyOutcome Outcome, StoredResponse? Response = null, DateTime StartedAtUtc = default);

/// <summary>
/// The records of <c>Idempotency-Key</c> of the current tenant (07 §1.4, 06 §3.12): 24 h, keyed by tenant and key, compared by the hash of the canonical body.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>
    /// Looks the key up and, when it is new (or expired), records it as in progress for <paramref name="subject"/>. A key of another subject of the tenant is
    /// a <see cref="IdempotencyOutcome.Mismatch"/>: never a replay of a response generated for someone else, nor a takeover.
    /// </summary>
    /// <param name="key">The <c>Idempotency-Key</c>.</param>
    /// <param name="requestHash">The canonical hash of the request.</param>
    /// <param name="subject">The authenticated subject of the request (<c>UserId</c> of 06 §3.12), or <c>null</c> without one.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IdempotencyBegin> BeginAsync(Guid key, byte[] requestHash, Guid? subject, CancellationToken cancellationToken);

    /// <summary>
    /// Stores the response of a request that <see cref="BeginAsync"/> started, if the record is still its own. An error response (4xx) of a request whose
    /// commands never committed had no effect and is forgotten instead, as <see cref="AbandonAsync"/> does.
    /// </summary>
    Task CompleteAsync(Guid key, DateTime startedAtUtc, StoredResponse response, CancellationToken cancellationToken);

    /// <summary>Forgets a started key whose request failed (5xx or exception), so the client can retry it; only its own record, and only before a commit.</summary>
    Task AbandonAsync(Guid key, DateTime startedAtUtc, CancellationToken cancellationToken);
}
