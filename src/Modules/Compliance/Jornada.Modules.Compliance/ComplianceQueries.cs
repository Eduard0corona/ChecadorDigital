using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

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

    /// <summary>
    /// The versions of the agreement of the employer (only the columns the rule reads, never the text), then the acts of the worker on them from
    /// <c>compl.AgreementAcceptance</c>, both read once; then <see cref="AgreementStandings.Before"/> for each moment.
    /// </summary>
    public async ValueTask<IReadOnlyDictionary<Instant, AgreementStandingAt>> GetAgreementStandingsAsync(
        EmployeeId employee, Guid employerId, IReadOnlyCollection<Instant> moments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moments);
        var distinct = moments.Distinct().ToList();
        if (distinct.Count == 0)
        {
            return new Dictionary<Instant, AgreementStandingAt>();
        }

        var rows = await (
                from version in context.AgreementVersions.AsNoTracking()
                join agreement in context.Agreements on version.AgreementId equals agreement.Id
                where agreement.EmployerId == employerId
                select new { version.Id, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return distinct.ToDictionary(static moment => moment, static _ => AgreementStandingAt.Without);
        }

        var numbers = rows.ToDictionary(static row => row.Id, static row => row.VersionNumber);
        List<PublishedVersion> versions =
            [.. rows.Select(static row => AgreementStandingRows.Published(row.Id, row.VersionNumber, row.Status, row.IsSubstantial, row.PublishedAtUtc))];
        var ids = numbers.Keys.ToList();
        var acts = (await context.AgreementAcceptances.AsNoTracking()
                .Where(act => act.EmployeeId == employee && ids.Contains(act.AgreementVersionId))
                .Select(static act => new { act.AgreementVersionId, act.Action, act.RecordedAtUtc })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Select(row => new AgreementAct(
                row.AgreementVersionId, numbers[row.AgreementVersionId], Enum.Parse<AgreementAction>(row.Action), AgreementStandingRows.Instant(row.RecordedAtUtc)))
            .ToList();
        return distinct.ToDictionary(static moment => moment, moment =>
        {
            var standing = AgreementStandings.Before(acts, versions, moment);
            return new AgreementStandingAt(
                AgreementStandings.Contract(standing.Status),
                standing.AcceptedVersion,
                standing.AcceptedVersion is { } accepted ? numbers[accepted] : null);
        });
    }
}
