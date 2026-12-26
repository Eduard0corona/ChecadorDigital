namespace Jornada.Modules.Organization.Contracts.IntegrationEvents;

/// <summary>
/// An import waits for its validation (06 ENT-ImportJob, Turno por tenant; 07 §1.11 step 4: "encola la validación (Outbox + Hangfire)"; BLK-F1-009 part
/// 9f-2b): published in the transaction that creates the job in <c>Uploaded</c>, and in the one that releases the turn of the tenant to the next import
/// that waits. Organization consumes it in the worker, which gives <c>ImportValidationJob</c> to the queue <c>imports</c>; the job takes the turn in SQL
/// or ends without effects, so a delivery repeated (the outbox is at least once) never runs two validations. Only the id of the job (05 §3.5).
/// </summary>
/// <remarks>SUPUESTO: not in the catalog of 07 §5.2, which lists the events between modules; this one stays inside Organization (proposed in the note).</remarks>
/// <param name="ImportJobId">The import.</param>
public sealed record ImportValidationRequestedV1(Guid ImportJobId);
