using System.Diagnostics.Metrics;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// <see cref="ILegalHoldQueries"/> over <c>compl.LegalHold</c> and <c>compl.LegalHoldCategory</c> (BLK-F1-033 part 33c-1): in the scope of the tenant of
/// the datum (its row-level security and the filter of EF), the person resolved to their worker and placed by Organization, the holds that are not
/// released read in one statement with their categories, and <see cref="LegalHoldVerdicts"/> decides. It fails closed, and reports what it resolved by
/// holding without ids or personal data: a counter by kind and, for a hold read with something wrong, a warning.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> a subject with a worker is evaluated on that worker, even when it also names a user; one with only a user is resolved by the members
/// of the tenant (<see cref="ITenantMembers.FindAsync"/>, whatever the state of the membership: an ex-worker is still the same person). Where the host has no
/// members to resolve (the Worker), no user is resolved and their data is held.
/// </remarks>
internal sealed partial class LegalHoldQueries(
    ComplianceDbContext context,
    IOrganizationQueries organization,
    ITenantMembers members,
    TimeProvider timeProvider,
    ILogger<LegalHoldQueries> logger) : ILegalHoldQueries
{
    /// <summary>The counter of what was held because it could not be read as it should; the filter of the pipeline adds <c>evaluation_failed</c>.</summary>
    internal static readonly Counter<long> FailedClosed = JornadaTelemetry.Meter.CreateCounter<long>(
        "legal_hold.failed_closed",
        description: "Answers of IsHeld() that held a datum because something could not be read as it should, by status (subject_unresolved, "
            + "hold_without_categories, category_unknown, scope_type_unknown, status_unknown, evaluation_failed); 0 expected but for people who are not "
            + "workers (D28).");

    /// <inheritdoc />
    public async ValueTask<LegalHoldVerdict> IsHeldAsync(
        TenantId tenant, PersonalDataSubject subject, DataCategory category, DateInterval? dataDays, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);
        using var tenantScope = TenantScope.Begin(tenant);
        var placements = await PlacementsAsync(subject, cancellationToken).ConfigureAwait(false);
        var holds = placements is null ? [] : await ActiveHoldsAsync(cancellationToken).ConfigureAwait(false);
        var evaluation = LegalHoldVerdicts.Evaluate(holds, placements, category, dataDays, Instant.FromDateTimeOffset(timeProvider.GetUtcNow()));
        foreach (var group in evaluation.Anomalies.GroupBy(static anomaly => anomaly))
        {
            FailedClosed.Add(group.Count(), new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, Status(group.Key)));
            if (group.Key != LegalHoldAnomaly.SubjectUnresolved)
            {
                LogInconsistentHolds(logger, group.Key, group.Count());
            }
        }

        return evaluation.Verdict;
    }

    private async ValueTask<EmployeePlacements?> PlacementsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        var employee = subject.Employee;
        if (employee is null && subject.User is { } user)
        {
            employee = (await members.FindAsync(user, cancellationToken).ConfigureAwait(false))?.Employee;
        }

        return employee is { } worker ? await organization.GetEmployeePlacementsAsync(worker, cancellationToken).ConfigureAwait(false) : null;
    }

    /// <summary>
    /// The holds of the tenant that are not released, each with all its categories, in the order they were placed: one statement, so that a hold placed
    /// or released meanwhile is read whole or not at all (a hold left without its categories would be held anyway, and reported for nothing).
    /// </summary>
    private async Task<IReadOnlyList<LegalHoldRow>> ActiveHoldsAsync(CancellationToken cancellationToken)
    {
        const string released = nameof(LegalHoldStatus.Released);
        var rows = await (
                from hold in context.LegalHolds.AsNoTracking()
                where hold.Status != released
                join category in context.LegalHoldCategories.AsNoTracking() on hold.Id equals category.LegalHoldId into categories
                from category in categories.DefaultIfEmpty()
                orderby hold.PlacedAtUtc, hold.Id
                select new
                {
                    hold.Id,
                    hold.ScopeType,
                    hold.ScopeId,
                    hold.PeriodFrom,
                    hold.PeriodTo,
                    hold.Status,
                    hold.PlacedByUserId,
                    hold.PlacedAtUtc,
                    DataCategory = category == null ? null : category.DataCategory,
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return
        [
            .. rows.GroupBy(static row => row.Id).Select(static hold =>
            {
                var first = hold.First();
                return new LegalHoldRow(
                    first.Id,
                    first.ScopeType,
                    first.ScopeId,
                    first.PeriodFrom,
                    first.PeriodTo,
                    first.Status,
                    first.PlacedByUserId,
                    first.PlacedAtUtc,
                    [.. hold.Select(static row => row.DataCategory).OfType<string>()]);
            }),
        ];
    }

    private static string Status(LegalHoldAnomaly anomaly) => anomaly switch
    {
        LegalHoldAnomaly.SubjectUnresolved => "subject_unresolved",
        LegalHoldAnomaly.HoldWithoutCategories => "hold_without_categories",
        LegalHoldAnomaly.CategoryUnknown => "category_unknown",
        LegalHoldAnomaly.ScopeTypeUnknown => "scope_type_unknown",
        _ => "status_unknown",
    };

    [LoggerMessage(EventId = 3301, Level = LogLevel.Warning, Message = "IsHeld() read {Count} legal hold(s) in force with {Anomaly} and held the datum (it fails closed, D28); the hold must be reviewed.")]
    private static partial void LogInconsistentHolds(ILogger logger, LegalHoldAnomaly anomaly, int count);
}
