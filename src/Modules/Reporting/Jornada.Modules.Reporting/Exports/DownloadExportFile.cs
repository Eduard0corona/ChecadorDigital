using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// Downloads a file of an export (07 <c>GET /exports/{exportId}/files/{fileId}/content?token=</c>: "Descarga (<i>stream</i>; exige sesión <b>y</b> token
/// vigente; bitácora <c>ExportDownloaded</c>)", "Solicitante, ADM"; RF-AUT-005, PRV-035, D39).
/// </summary>
/// <param name="Viewer">Who asks: the person of the session.</param>
/// <param name="ExportId">The export.</param>
/// <param name="FileId">The file within the export: its name (<see cref="ExportFileView.FileId"/>).</param>
/// <param name="Token">The token of the link (<c>?token=</c>); null when the query string has none.</param>
/// <param name="ReportScope">The scope of <c>Report.Export</c> of the session, for the file of a report (<see cref="ReportExportAccess"/>).</param>
internal sealed record DownloadExportFileCommand(UserId Viewer, Guid ExportId, string FileId, string? Token, ReportExportScope ReportScope)
    : ICommand<ExportFileDownload>
{
    // The token is a credential: printing the command (a log, an exception) never shows it.
    public override string ToString() => nameof(DownloadExportFileCommand);
}

/// <summary>A file opened for its download.</summary>
/// <param name="Content">Its bytes, from the first one, forward only; whoever receives it disposes it.</param>
/// <param name="FileName">Its name, the one of the download.</param>
/// <param name="ContentType">Its media type.</param>
/// <param name="SizeBytes">Its size, the <c>Content-Length</c> of the answer.</param>
/// <param name="Sha256">Its SHA-256 (32 bytes), the <c>Repr-Digest</c> of the answer.</param>
internal sealed record ExportFileDownload(Stream Content, string FileName, string ContentType, long SizeBytes, byte[] Sha256);

/// <summary>
/// Opens a file of an export for the person its link was issued to, with the audit entry <see cref="ExportDownloaded"/> in the same transaction (TST-086:
/// "cada emisión y descarga quedan en bitácora"). The link is a token over the tenant, the person, the export and the file (<see cref="DownloadLinkTokens"/>):
/// it opens the file only together with the session of that person, never alone and never for somebody else (07 §1.11: "el token se suma a la sesión, no
/// la reemplaza").
/// </summary>
/// <remarks>
/// <para>
/// The order of the answers, that of the issue of the link (<see cref="IssueDownloadLinkHandler"/>): an export the caller does not see is the 404 of one
/// that does not exist, and so is the file of a report whose workers the scope of the session no longer reaches all (<see cref="ReportExportAccess"/>,
/// D54, D63: checked on every download, not only when its link was issued); then its state (409 <c>ExportFileExpired</c> once its files expired,
/// since a new link would not help either, and 409 <c>InvalidStateTransition</c> while it has none); then the file (404); then the token (404 if it
/// was not issued for this person and this file, 410 <see cref="DownloadLinkExpired"/> if it expired: another link opens the file); last, the blob,
/// opened after the entry of the log is written, so a blob that is missing (404) rolls the entry back: only a download that starts is in the log.
/// Whoever reaches the state or the file sees the export, and <c>GET /exports/{exportId}</c> tells them both.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 29i-2): a token that was not issued for this person and this file (forged, garbled, of another file or of another person) is the
/// 404 of a file that does not exist, like an export the caller does not see: it says nothing of the file to whoever holds a link that is not theirs. Only
/// a token issued for them that expired is the 410 of 07, which tells them to ask for another one.
/// </para>
/// <para>
/// The stream opened here is disposed with the scope of the request as well: the answer disposes it once written, and a commit that fails after the blob was
/// opened does not leave its download open.
/// </para>
/// </remarks>
internal sealed class DownloadExportFileHandler(
    ReportingDbContext context,
    IAssignedRoles roles,
    IEmployeeScopeFilter scopeFilter,
    ITenantContext tenantContext,
    IAuditTrail audit,
    IExportBlobStore store,
    IOptions<ExportDownloadOptions> options,
    IClock clock) : ICommandHandler<DownloadExportFileCommand, ExportFileDownload>, IAsyncDisposable
{
    /// <summary>The audit action of a download of a file of an export (07 §1.11: <c>ExportDownloaded</c>).</summary>
    public const string ExportDownloaded = nameof(ExportDownloaded);

    /// <summary>The code of 07 §1.3 for a link that expired (410): a new one is asked for with <c>/download-links</c>.</summary>
    public const string DownloadLinkExpired = nameof(DownloadLinkExpired);

    private Stream? _opened;

    public async Task<Result<ExportFileDownload>> Handle(DownloadExportFileCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var job = await context.ExportJobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == command.ExportId, cancellationToken).ConfigureAwait(false);
        if (job is null
            || !ExportJobs.CanSee(await ExportReads.ViewerAsync(job, command.Viewer, roles, cancellationToken).ConfigureAwait(false))
            || !await ReportExportAccess.AllowsAsync(job, command.ReportScope, context, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return ExportReads.NotFound();
        }

        var now = clock.GetCurrentInstant();
        switch (ExportJobs.LinkRefusal(Enum.Parse<ExportJobStatus>(job.Status), ExportReads.Moment(job.ExpiresAtUtc), now))
        {
            case ExportErrors.ExportFileExpired:
                return Error.Conflict(
                    ExportErrors.ExportFileExpired, "Los archivos de esta exportación ya vencieron (duran 7 días): pide la exportación otra vez para descargarla.");
            case { } refusal:
                return Error.Conflict(refusal, "La exportación aún no tiene archivos que descargar: espera a que se complete.");
        }

        var file = await context.ExportFiles.AsNoTracking()
            .SingleOrDefaultAsync(file => file.ExportJobId == job.Id && file.FileName == command.FileId, cancellationToken).ConfigureAwait(false);
        if (file is null)
        {
            return FileNotFound();
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A download is of one tenant: a command runs with its tenant in scope.");
        var claims = new DownloadLinkClaims(tenant.Value, command.Viewer.Value, job.Id, file.FileName);
        switch (options.Value.WithKey(key => DownloadLinkTokens.Verify(key, command.Token, claims, now)))
        {
            case DownloadLinkVerdict.Invalid:
                return FileNotFound();
            case DownloadLinkVerdict.Expired:
                return Error.Gone(
                    DownloadLinkExpired, "El enlace de descarga ya venció (dura 24 horas a lo más): pide otro enlace para descargar el archivo.");
        }

        // The token is a credential: it never goes to the log, only the file.
        await audit.RecordAsync(
            new AuditRecord(ExportDownloaded, AuthorityExports.ExportJobEntity, job.Id.ToString("D")) { Scope = new JsonObject { ["fileId"] = file.FileName } },
            cancellationToken).ConfigureAwait(false);

        // Last: a failure after this point would leave the stream open until the scope ends (DisposeAsync).
        _opened = await store.OpenReadAsync(file.BlobPath, cancellationToken).ConfigureAwait(false);
        if (_opened is null)
        {
            return FileNotFound();
        }

        return new ExportFileDownload(_opened, file.FileName, file.ContentType, file.SizeBytes, file.Sha256);
    }

    public async ValueTask DisposeAsync()
    {
        if (_opened is { } opened)
        {
            _opened = null;
            await opened.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static Error FileNotFound() => Error.NotFound(ErrorCodes.NotFound, "No encontramos ese archivo en la exportación.");
}
