namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// Work that <see cref="SqlUnitOfWork"/> runs inside the transaction of every command, right before its commit and after the outbox, so it commits with the
/// effect of the command or not at all. Scoped, like the unit of work.
/// </summary>
internal interface ICommitParticipant
{
    /// <summary>Writes, in the transaction in progress, what must commit with the command.</summary>
    Task BeforeCommitAsync(CancellationToken cancellationToken);
}
