namespace Jornada.Modules.Organization.Contracts.IntegrationEvents;

/// <summary>
/// A confirmation of an import waits for its turn (06 ENT-ImportJob, Concurrencia, Turno por tenant and Concurrencia de la reanudación: the admission and the
/// resumption "encolan <c>ImportCommitJob</c>" in their own transaction; BLK-F1-009 part 9g-3a): published in the transaction of
/// <c>POST /imports/{id}/commit</c> that admits or resumes it, and in the one that releases the turn of the tenant when the next import that waits is a
/// confirmation. Organization consumes it in the worker, which gives <c>ImportCommitJob</c> to the queue <c>imports</c>; the job takes the turn in SQL or
/// ends without effects, so a delivery repeated (the outbox is at least once) never runs two confirmations of one job. Only the id of the job (05 §3.5).
/// </summary>
/// <remarks>SUPUESTO: not in the catalog of 07 §5.2, like <see cref="ImportValidationRequestedV1"/>; it stays inside Organization (proposed in the note).</remarks>
/// <param name="ImportJobId">The import.</param>
public sealed record ImportCommitRequestedV1(Guid ImportJobId);
