namespace Jornada.Modules.Reporting.Contracts.Exports;

/// <summary>
/// What another module asks the export engine to generate (05 §3.4: "<c>Reporting.Contracts.Exports</c> (<c>RequestExportV1</c>) lo usan
/// <c>Compliance</c> (acceso ARCO) y <c>TimeTracking</c> (constancia del trabajador)"). The names are the wire format: none is renamed.
/// </summary>
public enum RequestedExportKind
{
    /// <summary>The data of a person who exercised their right of access (06 ENT-ExportJob <c>ArcoAccess</c>; BLK-F1-033 part 33i-1a).</summary>
    ArcoAccess,
}

/// <summary>
/// The command of the exports port (05 §3.4; 07 <c>/arco-requests/{id}/respond</c>: "acceso genera <c>ExportJob</c> <c>ArcoAccess</c>"): the module that
/// owns the subject writes it in the transaction that decides the export, with the id the export will have, and Reporting queues it once however many
/// times it arrives (<c>rep.ExportJob</c> by that id). It travels through the outbox, at least once. Only ids and enumerations (05 §3.5, PRV-002).
/// </summary>
/// <param name="ExportId">The id of the export to create (06 ENT-ExportJob), a UUIDv7 of the sender.</param>
/// <param name="Kind">What it is.</param>
/// <param name="SubjectId">What it is about, in the module that asks: for <see cref="RequestedExportKind.ArcoAccess"/>, the ARCO request.</param>
/// <param name="RequestedByUserId">Who asked for it (06 <c>RequestedByUserId</c>): the one who may see it and issue its links, with the administrators.</param>
public sealed record RequestExportV1(Guid ExportId, RequestedExportKind Kind, Guid SubjectId, Guid RequestedByUserId);
