namespace Jornada.Modules.Reporting.Contracts.IntegrationEvents;

/// <summary>What an export is (06 ENT-ExportJob <c>Kind</c>), as the events of Reporting carry it. The names are the wire format: none is renamed.</summary>
public enum ExportJobKind
{
    /// <summary>For the labour authority, with a template of the catalogue (RF-AUT-001, RN-242).</summary>
    Authority,

    /// <summary>For the payroll, with a layout (RF-INT-002).</summary>
    Payroll,

    /// <summary>A report <c>REP-###</c> of 04 (RF-REP-012).</summary>
    Report,

    /// <summary>The certificate of their record a worker asks for (RF-MAR-014).</summary>
    EmployeeCertificate,

    /// <summary>The data of a person who exercised their right of access.</summary>
    ArcoAccess,

    /// <summary>The full export a tenant takes with it when it cancels (RF-PLT-005).</summary>
    TenantOffboarding,
}

/// <summary>How the generation of an export ended (07 §5.2 <c>ExportCompletedV1.status</c>).</summary>
public enum ExportJobOutcome
{
    /// <summary>Its files are written and can be downloaded until they expire.</summary>
    Completed,

    /// <summary>It could not be generated; the export says why with a code.</summary>
    Failed,
}

/// <summary>
/// An export was requested and waits in the queue (BLK-F1-029 part 29g-3): the worker gives it to the queue <c>exports</c> of Hangfire (05 §9.2), where it
/// is generated. Only its id (05 §3.5, PRV-002): whoever consumes it reads the export.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 29g-3): 07 §5.2 has no event for it. The API has no client of Hangfire (only the worker has its storage and its server), and the
/// export must reach the queue if and only if its request commits, so the request writes this event in its transaction (the outbox, 05 §9.1) and the
/// worker enqueues the generation when it delivers it.
/// </remarks>
/// <param name="ExportId">The export (06 ENT-ExportJob).</param>
public sealed record ExportRequestedV1(Guid ExportId);

/// <summary>
/// The generation of an export ended (07 §5.2 <c>ExportCompletedV1</c>: <c>exportId</c>, <c>kind</c>, <c>status</c>): its files are written, or it failed.
/// Only ids and enumerations (05 §3.5, PRV-002); Notifications tells its requester.
/// </summary>
/// <param name="ExportId">The export (06 ENT-ExportJob).</param>
/// <param name="Kind">What it is.</param>
/// <param name="Status">How its generation ended.</param>
public sealed record ExportCompletedV1(Guid ExportId, ExportJobKind Kind, ExportJobOutcome Status);
