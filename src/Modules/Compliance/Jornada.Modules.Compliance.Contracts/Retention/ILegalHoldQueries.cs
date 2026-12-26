using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// <c>IsHeld()</c> of D28 for other modules (05 §3.4: <c>ILegalHoldQueries</c> in the retention part of <c>Compliance.Contracts</c>; 06 ENT-LegalHold:
/// every <c>IRetentionHandler</c> asks and skips with <c>HeldSkipped</c>): whether a legal hold in force covers a datum of a person, so that it must not
/// be suppressed, dissociated or archived. Read only; it never changes a hold.
/// </summary>
public interface ILegalHoldQueries
{
    /// <summary>
    /// Whether a legal hold of <paramref name="tenant"/> in force now covers the datum of <paramref name="category"/> of <paramref name="subject"/> about
    /// <paramref name="dataDays"/>. It fails closed: a person who cannot be resolved to a worker of the tenant, or a hold it cannot read whole, holds the
    /// datum (<see cref="LegalHoldVerdict.IsHeld"/>) instead of letting the suppression run.
    /// </summary>
    /// <param name="tenant">The tenant of the datum: the query runs under its row-level security, and an ambient tenant that is another one is refused.</param>
    /// <param name="subject">The person the datum is about.</param>
    /// <param name="category">The category of the datum.</param>
    /// <param name="dataDays">
    /// The days the datum is about, in the zone of its record (the day of a punch, the days of a request), both ends included; null when it has none of
    /// its own (an account), which any period covers.
    /// </param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="InvalidOperationException">The caller runs in the scope of another tenant.</exception>
    ValueTask<LegalHoldVerdict> IsHeldAsync(
        TenantId tenant, PersonalDataSubject subject, DataCategory category, DateInterval? dataDays, CancellationToken cancellationToken);

    /// <summary>
    /// Whether <paramref name="tenant"/> has any legal hold that is not released, whatever it covers: the rule of tenant level of 06 ENT-ImportJob for a
    /// datum whose scope cannot be determined (the CSV of an import that was never validated): with none it may be deleted; with any, it is put off and
    /// operations is alerted (D28). A hold placed for a later instant counts too: it fails closed.
    /// </summary>
    /// <param name="tenant">The tenant: the query runs under its row-level security, and an ambient tenant that is another one is refused.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="InvalidOperationException">The caller runs in the scope of another tenant.</exception>
    ValueTask<bool> HasAnyHoldAsync(TenantId tenant, CancellationToken cancellationToken);
}

/// <summary>
/// The filter of legal holds that the pipeline gives a handler (BLK-F1-033 §2, item 3), bound to the tenant and the category of the operation: the handler
/// asks it for each candidate before touching it and reports what it skips as <see cref="PersonalDataAction.HeldSkipped"/>. It never throws for a datum it
/// cannot evaluate: it holds it (<see cref="LegalHoldReason.EvaluationFailed"/>). The pipeline refuses the result of a handler that erased something
/// without asking it, or that was told "held" and skipped nothing (part 33c-2).
/// </summary>
public interface ILegalHoldFilter
{
    /// <summary>Whether a legal hold in force covers the datum of <paramref name="subject"/> about <paramref name="dataDays"/> (fails closed).</summary>
    /// <param name="subject">The person the datum is about.</param>
    /// <param name="dataDays">The days the datum is about, both ends included; null when it has none of its own.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken);
}

/// <summary>Why a datum is held, or that it is not (<see cref="LegalHoldVerdict"/>).</summary>
public enum LegalHoldReason
{
    /// <summary>No legal hold in force covers it: it may be suppressed, dissociated or archived as its policy or resolution says.</summary>
    NotHeld,

    /// <summary>One or more legal holds in force cover it (<see cref="LegalHoldVerdict.Holds"/>).</summary>
    CoveredByHold,

    /// <summary>
    /// The person cannot be resolved to a worker of the tenant (an unknown worker, a user who is not one): where they were placed cannot be told, so the
    /// datum is held (it fails closed, D28).
    /// </summary>
    SubjectUnresolved,

    /// <summary>
    /// The query failed (the database, a timeout): whether a hold covers the datum cannot be told, so it is held (it fails closed, D28). Only the filter of
    /// the pipeline answers it (part 33c-2); <see cref="ILegalHoldQueries"/> throws instead.
    /// </summary>
    EvaluationFailed,
}

/// <summary>The answer of <c>IsHeld()</c>: whether the datum is held, why, and the holds that cover it (what a <c>HeldSkipped</c> reports).</summary>
public sealed record LegalHoldVerdict
{
    private LegalHoldVerdict(LegalHoldReason reason, IReadOnlyList<Guid> holds)
    {
        Reason = reason;
        Holds = holds;
    }

    /// <summary>No legal hold in force covers the datum.</summary>
    public static LegalHoldVerdict NotHeld { get; } = new(LegalHoldReason.NotHeld, []);

    /// <summary>The person cannot be resolved: held.</summary>
    public static LegalHoldVerdict Unresolved { get; } = new(LegalHoldReason.SubjectUnresolved, []);

    /// <summary>Whether a hold covers the datum could not be evaluated: held.</summary>
    public static LegalHoldVerdict Unevaluated { get; } = new(LegalHoldReason.EvaluationFailed, []);

    /// <summary>Why it is held, or <see cref="LegalHoldReason.NotHeld"/>.</summary>
    public LegalHoldReason Reason { get; }

    /// <summary>The ids of the holds that cover the datum, in the order they were placed; empty when none does.</summary>
    public IReadOnlyList<Guid> Holds { get; }

    /// <summary>Whether the datum must be left untouched: anything but <see cref="LegalHoldReason.NotHeld"/>.</summary>
    public bool IsHeld => Reason != LegalHoldReason.NotHeld;

    /// <summary>Equal when the reason and the holds, in their order, are.</summary>
    /// <param name="other">The other verdict.</param>
    public bool Equals(LegalHoldVerdict? other) => other is not null && Reason == other.Reason && Holds.SequenceEqual(other.Holds);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Reason, Holds.Count);

    /// <summary>Held by <paramref name="holds"/>, at least one.</summary>
    /// <param name="holds">The holds that cover the datum.</param>
    /// <exception cref="ArgumentException">No hold, or an empty id.</exception>
    public static LegalHoldVerdict CoveredBy(params IEnumerable<Guid> holds)
    {
        ArgumentNullException.ThrowIfNull(holds);
        Guid[] copy = [.. holds];
        if (copy.Length == 0 || copy.Contains(Guid.Empty))
        {
            throw new ArgumentException("A datum covered by a hold names at least one hold, by its id.", nameof(holds));
        }

        return new LegalHoldVerdict(LegalHoldReason.CoveredByHold, copy);
    }
}
