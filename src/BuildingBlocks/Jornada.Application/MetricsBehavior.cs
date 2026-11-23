using System.Diagnostics;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;

namespace Jornada.Application;

/// <summary>
/// Outermost decorator: counts and times every command or query, tagged only with the request type and the outcome
/// (<c>command.type</c>|<c>query.type</c> and <c>outcome</c>, from <see cref="JornadaTelemetry"/>). It sees the whole pipeline,
/// so validation failures and exceptions are measured too.
/// </summary>
internal sealed class MetricsBehavior<TRequest, TResult>(TimeProvider timeProvider)
{
    // SUPUESTO: the tag value is the FULL name of the type (namespace included), not the short one. Two modules may both define a
    // "CreateEmployeeCommand" and a short name would merge their series; the full name also matches AuditEntry.CommandType. The
    // set of values is closed (one per request type in the code base) and a type name is not data of a person, so the cardinality
    // is bounded and PRV-002 holds. Request types are not generic, so the name has no type arguments (and no assembly versions).
    private static readonly string TypeName = typeof(TRequest).FullName ?? typeof(TRequest).Name;

    public async Task<Result<TResult>> Handle(
        JornadaMetrics.RequestInstruments instruments,
        Func<Task<Result<TResult>>> next,
        CancellationToken cancellationToken)
    {
        var started = timeProvider.GetTimestamp();
        var outcome = JornadaTelemetry.Outcomes.Error;
        try
        {
            var result = await next().ConfigureAwait(false);
            outcome = result.IsSuccess ? JornadaTelemetry.Outcomes.Success : JornadaTelemetry.Outcomes.Failure;
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = JornadaTelemetry.Outcomes.Canceled;
            throw;
        }
        finally
        {
            var tags = new TagList { { instruments.TypeTag, TypeName }, { JornadaTelemetry.Tags.Outcome, outcome } };
            instruments.Handled.Add(1, tags);
            instruments.Duration.Record(timeProvider.GetElapsedTime(started).TotalMilliseconds, tags);
        }
    }
}
