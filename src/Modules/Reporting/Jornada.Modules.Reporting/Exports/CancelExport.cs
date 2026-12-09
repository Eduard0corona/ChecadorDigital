using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>Cancels an export that waits in the queue (07 <c>POST /exports/{exportId}/cancel</c>: "Cancela si está en cola", Solicitante, K).</summary>
/// <param name="Viewer">Who cancels.</param>
/// <param name="ExportId">The export.</param>
internal sealed record CancelExportCommand(UserId Viewer, Guid ExportId) : ICommand<ExportView>;

/// <summary>
/// Cancels an export: only its requester, only while it waits in the queue (<see cref="ExportJobs"/>), and the audit entry
/// <see cref="ExportReads.ExportCancelled"/> with the change of status, in one transaction.
/// </summary>
/// <remarks>
/// <para>
/// Only its requester finds it to cancel it (07: only "Solicitante"): a <c>TenantAdmin</c> who did not request it sees it, but gets a 404 that says
/// so, and anybody else gets the 404 of an export that does not exist (SEC-029 keeps the 403 for the roles outside the contract). One that is no longer
/// in the queue (a worker took it, or it was cancelled already) is a 409 <c>InvalidStateTransition</c>, also when the worker takes it between the read
/// and the save: the row version of the export decides which of the two changes wins.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 29e-2): whoever did not request the export does not find it to cancel it (404), even the <c>TenantAdmin</c> who reads it.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: a cancellation goes to the audit log as <see cref="ExportReads.ExportCancelled"/> (06 lists the actions of
/// <c>AuditEntry</c> with "…"): the log of exports (UX-076) shows what was requested and what became of it.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: the entry names who cancelled but no role. The role of the audit log is the one the permission of the endpoint was granted with,
/// and no permission of the matrix grants cancelling: being the requester does (07: "Solicitante").
/// </para>
/// </remarks>
internal sealed class CancelExportHandler(
    ReportingDbContext context,
    IAssignedRoles roles,
    ITenantMembers members,
    IAuditTrail audit,
    TimeProvider clock) : ICommandHandler<CancelExportCommand, ExportView>
{
    private const string NotQueued = "La exportación ya no está en cola: solo se cancela mientras espera.";

    public async Task<Result<ExportView>> Handle(CancelExportCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var job = await context.ExportJobs.SingleOrDefaultAsync(job => job.Id == command.ExportId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return ExportReads.NotFound();
        }

        var viewer = await ExportReads.ViewerAsync(job, command.Viewer, roles, cancellationToken).ConfigureAwait(false);
        if (!ExportJobs.CanSee(viewer))
        {
            return ExportReads.NotFound();
        }

        if (!ExportJobs.CanCancel(viewer))
        {
            return Error.NotFound(ErrorCodes.NotFound, "Solo quien pidió la exportación puede cancelarla.");
        }

        var from = job.Status;
        if (ExportJobs.Next(Enum.Parse<ExportJobStatus>(from), ExportJobAction.Cancel) is not { } to)
        {
            return Error.Conflict(ExportErrors.InvalidStateTransition, NotQueued);
        }

        var now = clock.GetUtcNow();
        job.Status = to.ToString();
        job.UpdatedAtUtc = now.UtcDateTime;
        job.UpdatedByUserId = command.Viewer;
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A worker took it (or someone cancelled it) after the read: whatever it is now, it is no longer in the queue.
            return Error.Conflict(ExportErrors.InvalidStateTransition, NotQueued);
        }

        // IAuditTrail: last.
        await audit.RecordAsync(
            new AuditRecord(ExportReads.ExportCancelled, AuthorityExports.ExportJobEntity, job.Id.ToString("D"))
            {
                Changes = [AuditChange.Plain("status", JsonValue.Create(from), JsonValue.Create(job.Status))],
            },
            cancellationToken).ConfigureAwait(false);

        // A cancelled export never wrote a file.
        var requesters = await ExportReads.RequestersAsync(members, [job], cancellationToken).ConfigureAwait(false);
        return ExportReads.View(job, requesters, [], NodaTime.Instant.FromDateTimeOffset(now));
    }
}
