using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance;

/// <summary>
/// The queries of Compliance for other modules (<see cref="IComplianceQueries"/>, BLK-F1-020 part 20h), over the tables of the module in the tenant of the
/// request or the job (row-level security and the tenant filter of EF).
/// </summary>
internal sealed class ComplianceQueries(ComplianceDbContext context) : IComplianceQueries
{
    /// <summary>
    /// The acceptances of the worker of the versions of the agreement of the employer, from <c>compl.AgreementAcceptance</c> (its index
    /// <c>(TenantId, EmployeeId, RecordedAtUtc)</c>) and the versions and agreement they belong to: only the columns the rule reads, never the text.
    /// </summary>
    public async ValueTask<AgreementAcceptanceHistory> GetAgreementAcceptancesAsync(EmployeeId employee, Guid employerId, CancellationToken cancellationToken)
    {
        var accepted = nameof(AgreementAction.Accepted);
        var rows = await (
                from act in context.AgreementAcceptances.AsNoTracking()
                join version in context.AgreementVersions on act.AgreementVersionId equals version.Id
                join agreement in context.Agreements on version.AgreementId equals agreement.Id
                where act.EmployeeId == employee && act.Action == accepted && agreement.EmployerId == employerId
                select new { act.AgreementVersionId, version.VersionNumber, act.RecordedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.Count == 0
            ? AgreementAcceptanceHistory.None
            : new AgreementAcceptanceHistory(rows.Select(static row => new AcceptedAgreementVersion(
                row.AgreementVersionId, row.VersionNumber, AgreementStandingRows.Instant(row.RecordedAtUtc))));
    }
}
