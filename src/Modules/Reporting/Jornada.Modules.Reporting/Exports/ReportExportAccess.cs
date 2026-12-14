using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// The scope of <c>Report.Export</c> of the session that asks for the file of an exported report (its code of 04, <c>REP-005</c>): null when no role of
/// the session holds the permission for that report (<c>ReportEndpoints.ExportScopeForAsync</c> over <see cref="IScopeResolver"/>).
/// </summary>
/// <param name="reportCode">The code of the report of the export.</param>
/// <param name="cancellationToken">Cancels the resolution.</param>
internal delegate ValueTask<EmployeeScope?> ReportExportScope(string reportCode, CancellationToken cancellationToken);

/// <summary>
/// Whether whoever asks for the file of an exported report may still have it (D54, D63; BLK-F1-032 part 32i-1): its link and its download check, beyond
/// who sees the export (<see cref="ExportJobs.CanSee"/>), that the scope of the session today reaches every worker whose data the file holds
/// (<c>rep.ExportEmployee</c>). A manager whose worker moved to another team after the file was written, or who lost <c>Report.Export</c>, no longer
/// downloads it; the <c>TenantAdmin</c> who reaches the whole tenant does.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (32i-1): the refusal is the 404 of an export the caller does not see (<see cref="ExportReads.NotFound"/>), the convention of the
/// exports: it says nothing of whose data the file holds (<c>PREGUNTA ABIERTA</c> 6 of the note of the block). The other kinds are not checked here
/// (the authority export asks for its own permission when it is requested, and only its requester and the administrator see it).
/// </remarks>
internal static class ReportExportAccess
{
    /// <summary>Whether the session may have the file of <paramref name="job"/>; true for an export that is not of a report.</summary>
    /// <param name="job">The export.</param>
    /// <param name="scopeOf">The scope of the session for a report.</param>
    /// <param name="context">The context of the module, to read the workers of the file.</param>
    /// <param name="scopeFilter">What a scope reaches today.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    public static async Task<bool> AllowsAsync(
        ExportJob job, ReportExportScope scopeOf, ReportingDbContext context, IEmployeeScopeFilter scopeFilter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(scopeOf);
        ArgumentNullException.ThrowIfNull(context);
        if (job.Kind != nameof(ExportKind.Report))
        {
            return true;
        }

        if (job.ReportCode is not { } reportCode || await scopeOf(reportCode, cancellationToken).ConfigureAwait(false) is not { } scope)
        {
            return false;
        }

        if (scope.IsWholeTenant)
        {
            return true;
        }

        var held = await context.ExportEmployees.AsNoTracking()
            .Where(employee => employee.ExportJobId == job.Id)
            .Select(static employee => employee.EmployeeId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (held.Count == 0)
        {
            return true;
        }

        var reached = await scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);
        if (reached is null)
        {
            return true;
        }

        var within = reached.Select(static employee => employee.Value).ToHashSet();
        return held.TrueForAll(within.Contains);
    }
}
