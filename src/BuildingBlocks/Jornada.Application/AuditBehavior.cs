using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// Second decorator, commands only: once the rest of the pipeline returns, tells <see cref="IAuditSink"/> which command type ran
/// and how it ended (success, or the stable error code). It never receives the command itself, so it cannot leak its content.
/// It sits outside validation, so rejected commands are audited too. An exception skips the entry: it is an infrastructure
/// fault, visible in the host's log and in the <c>error</c> metric, not a business outcome.
/// </summary>
/// <remarks>
/// The entry is written AFTER the transaction already committed, so the state has changed whether or not anyone is still waiting
/// for the answer. The sink therefore receives <see cref="CancellationToken.None"/> and not the token of the request: a client
/// that disconnects (or a timeout that fires) at that instant must not lose the audit entry of a change that was committed.
/// The cost is that a sink cannot be interrupted by the caller; it must bound its own work (SUPUESTO: sinks have their own
/// timeouts). Cancellation BEFORE the commit never reaches this point: the exception skips the entry, and nothing changed.
/// SUPUESTO (nested commands): all of the above holds for the outermost command only. With a unit of work that lets a nested
/// command JOIN the open transaction (point 3 of <see cref="IUnitOfWork"/>), its entry would be written BEFORE the outer commit: it
/// would say "succeeded" even if the outer transaction later rolled back. The unit of work of the hosts (SqlUnitOfWork, BLK-F0-004)
/// refuses nested commands, so this does not arise in the product; an implementation that joins must defer these entries to the
/// outer commit before a sink writes <c>compl.AuditEntry</c> (05 §13.3, SEC-045). A test of AuditTests fixes the behaviour with a
/// joining unit of work.
/// </remarks>
internal sealed class AuditBehavior<TCommand, TResult>(IAuditSink sink)
{
    public async Task<Result<TResult>> Handle(Func<Task<Result<TResult>>> next)
    {
        var result = await next().ConfigureAwait(false);
        var commandType = typeof(TCommand).FullName ?? typeof(TCommand).Name;
        await sink.RecordAsync(new AuditEntry(commandType, result.IsSuccess, result.Error?.Code), CancellationToken.None).ConfigureAwait(false);
        return result;
    }
}
