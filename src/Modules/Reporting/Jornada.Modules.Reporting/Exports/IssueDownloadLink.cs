using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// Issues (or issues again) the download link of a file of an export (07 <c>POST /exports/{exportId}/files/{fileId}/download-links</c>: "Solicitante,
/// ADM (reauth para autoridad)"; RF-AUT-005, D39, SEC-054).
/// </summary>
/// <param name="Viewer">Who asks.</param>
/// <param name="ExportId">The export.</param>
/// <param name="FileId">The file within the export: its name (<see cref="ExportFileView.FileId"/>).</param>
/// <param name="AuthenticatedAt">When the person last authenticated (<c>auth_time</c>); null when the session does not say.</param>
/// <param name="ReportScope">The scope of <c>Report.Export</c> of the session, for the file of a report (<see cref="ReportExportAccess"/>).</param>
internal sealed record IssueDownloadLinkCommand(UserId Viewer, Guid ExportId, string FileId, Instant? AuthenticatedAt, ReportExportScope ReportScope)
    : ICommand<ExportDownloadLink>;

/// <summary>A download link (07: <c>{downloadUrl, expiresAt}</c>).</summary>
/// <param name="DownloadUrl">
/// Where the file is downloaded, relative to the origin of the API (<c>/api/v1/exports/{exportId}/files/{fileId}/content?token=…</c>): it also needs the
/// session of the person it was issued to (part 29i-2).
/// </param>
/// <param name="ExpiresAt">When the link stops opening the file, in RFC 3339 (UTC): 24 hours at most, and never after the file expires (D39).</param>
internal sealed record ExportDownloadLink(string DownloadUrl, string ExpiresAt);

/// <summary>
/// Issues the link of a file of an export for whoever sees it (its requester or a <c>TenantAdmin</c> of the tenant, <see cref="ExportJobs.CanSee"/>), with
/// the audit entry <see cref="ExportDownloadLinkIssued"/> in the same transaction. The link is not stored: it is a token over the tenant, the person, the
/// export and the file (<see cref="DownloadLinkTokens"/>), so asking again while the file exists issues another one (RF-AUT-005).
/// </summary>
/// <remarks>
/// <para>
/// The order of the answers: an export the caller does not see is the 404 of one that does not exist, and so is the file of a report whose workers the
/// scope of the session no longer reaches all (<see cref="ReportExportAccess"/>, D54, D63; BLK-F1-032 part 32i-1); then its state (409 <c>ExportFileExpired</c> once
/// its files expired, 409 <c>InvalidStateTransition</c> while it has none); then the file (404); last, for an authority export, the recent authentication
/// (401 <see cref="ReauthenticationRequired"/>), so nobody authenticates again for a link that cannot be issued.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 29i-1): the recent authentication of 07 ("reauth para autoridad") is asked for the links of an authority export only, by the
/// handler, because the route does not say the kind of the export; the other kinds (29j onwards) issue their links with the session alone.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: each issue goes to the audit log as <see cref="ExportDownloadLinkIssued"/> with the file and when the link expires, never the token
/// (TST-086: "cada emisión y descarga quedan en bitácora"); the download itself is <c>ExportDownloaded</c> (part 29i-2).
/// </para>
/// </remarks>
internal sealed class IssueDownloadLinkHandler(
    ReportingDbContext context,
    IAssignedRoles roles,
    IEmployeeScopeFilter scopeFilter,
    ITenantContext tenantContext,
    IAuditTrail audit,
    IOptions<ExportDownloadOptions> options,
    IClock clock) : ICommandHandler<IssueDownloadLinkCommand, ExportDownloadLink>
{
    /// <summary>The audit action of an issue of a download link.</summary>
    public const string ExportDownloadLinkIssued = nameof(ExportDownloadLinkIssued);

    /// <summary>The code of 07 §1.3 for an authentication that is not recent (401 with <see cref="RecentAuthenticationWindow.Challenge"/>).</summary>
    public const string ReauthenticationRequired = nameof(ReauthenticationRequired);

    /// <summary>Where <paramref name="fileName"/> of <paramref name="exportId"/> is downloaded with <paramref name="token"/>, relative to the origin.</summary>
    public static string Url(Guid exportId, string fileName, string token) =>
        $"{ExportEndpoints.Prefix}/exports/{exportId:D}/files/{Uri.EscapeDataString(fileName)}/content?token={Uri.EscapeDataString(token)}";

    public async Task<Result<ExportDownloadLink>> Handle(IssueDownloadLinkCommand command, CancellationToken cancellationToken)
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
        var expiresAt = ExportReads.Moment(job.ExpiresAtUtc);
        switch (ExportJobs.LinkRefusal(Enum.Parse<ExportJobStatus>(job.Status), expiresAt, now))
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
            return Error.NotFound(ErrorCodes.NotFound, "No encontramos ese archivo en la exportación.");
        }

        if (job.Kind == nameof(ExportKind.Authority) && !RecentAuthenticationWindow.IsRecent(command.AuthenticatedAt, now))
        {
            return Error.Unauthorized(
                ReauthenticationRequired,
                "Descargar una exportación para la autoridad requiere que te hayas autenticado en los últimos 10 minutos: vuelve a autenticarte y repítelo.");
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A download link is of one tenant: a command runs with its tenant in scope.");
        var claims = new DownloadLinkClaims(tenant.Value, command.Viewer.Value, job.Id, file.FileName);
        var link = options.Value.WithKey(key => DownloadLinkTokens.Issue(key, claims, now, expiresAt));
        var linkExpiresAt = ExportReads.Instant(link.ExpiresAt.ToDateTimeUtc());

        // IAuditTrail: last. The token is a credential: it never goes to the log, only the file and until when its link opens it.
        await audit.RecordAsync(
            new AuditRecord(ExportDownloadLinkIssued, AuthorityExports.ExportJobEntity, job.Id.ToString("D"))
            {
                Scope = new JsonObject { ["fileId"] = file.FileName, ["expiresAt"] = linkExpiresAt },
            },
            cancellationToken).ConfigureAwait(false);
        return new ExportDownloadLink(Url(job.Id, file.FileName, link.Token), linkExpiresAt);
    }
}
