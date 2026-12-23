using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// The filter of legal holds the pipeline gives one handler for one store (BLK-F1-033 §2 item 3; 06 ENT-LegalHold: every handler asks
/// <c>IsHeld()</c> and skips): <see cref="ILegalHoldQueries.IsHeldAsync"/> bound to the tenant and the category of the operation, counting what it was asked
/// and how many times it said "held", so the pipeline can tell a handler that erased without asking, or that ignored the answer.
/// </summary>
/// <remarks>
/// It fails closed (D28): a query that throws (the database, a timeout) holds the datum (<see cref="LegalHoldVerdict.Unevaluated"/>) instead of letting
/// the handler decide; it is counted (<c>legal_hold.failed_closed</c>, <c>evaluation_failed</c>) and logged without ids. A cancellation is not a failure to
/// evaluate: it propagates, and the operation ends without committing anything.
/// </remarks>
internal sealed partial class LegalHoldFilter(ILegalHoldQueries queries, TenantId tenant, DataCategory category, ILogger logger) : ILegalHoldFilter
{
    private int _asked;
    private int _held;

    /// <summary>How many times the handler asked.</summary>
    public int Asked => Volatile.Read(ref _asked);

    /// <summary>How many of those answers were "held".</summary>
    public int Held => Volatile.Read(ref _held);

    /// <inheritdoc />
    public async ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);
        Interlocked.Increment(ref _asked);
        LegalHoldVerdict? verdict;
        try
        {
            verdict = await queries.IsHeldAsync(tenant, subject, category, dataDays, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LegalHoldQueries.FailedClosed.Add(1, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, "evaluation_failed"));
            LogEvaluationFailed(logger, category, exception);
            verdict = LegalHoldVerdict.Unevaluated;
        }

        verdict ??= LegalHoldVerdict.Unevaluated;
        if (verdict.IsHeld)
        {
            Interlocked.Increment(ref _held);
        }

        return verdict;
    }

    [LoggerMessage(EventId = 3302, Level = LogLevel.Warning, Message = "IsHeld() could not be evaluated for a datum of {Category} and held it (it fails closed, D28).")]
    private static partial void LogEvaluationFailed(ILogger logger, DataCategory category, Exception exception);
}
