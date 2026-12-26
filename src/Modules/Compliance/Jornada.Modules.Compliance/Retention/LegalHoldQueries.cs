using System.Diagnostics.Metrics;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// <see cref="ILegalHoldQueries"/> over <c>compl.LegalHold</c> and <c>compl.LegalHoldCategory</c> (BLK-F1-033 part 33c-1): in the scope of the tenant of
/// the datum, the person resolved to their worker and placed, the holds that are not released read in one statement with their categories
/// (<see cref="IRetentionReads"/>: through the context and Organization in every host, through the signed procedures in the retention host, part 33g-1b),
/// and <see cref="LegalHoldVerdicts"/> decides. It fails closed, and reports what it resolved by
/// holding without ids or personal data: a counter by kind and, for a hold read with something wrong, a warning.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> a subject with a worker is evaluated on that worker, even when it also names a user; one with only a user is resolved by the members
/// of the tenant (<see cref="ITenantMembers.FindAsync"/>, whatever the state of the membership: an ex-worker is still the same person). Where the host has no
/// members to resolve (the Worker), no user is resolved and their data is held.
/// </remarks>
internal sealed partial class LegalHoldQueries(
    IRetentionReads reads,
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
        var placements = await PlacementsAsync(tenant, subject, cancellationToken).ConfigureAwait(false);
        var holds = placements is null ? [] : await reads.ActiveHoldsAsync(tenant, cancellationToken).ConfigureAwait(false);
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

    /// <inheritdoc />
    public async ValueTask<bool> HasAnyHoldAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        return (await reads.ActiveHoldsAsync(tenant, cancellationToken).ConfigureAwait(false)).Count > 0;
    }

    private async ValueTask<EmployeePlacements?> PlacementsAsync(TenantId tenant, PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        var employee = subject.Employee;
        if (employee is null && subject.User is { } user)
        {
            employee = (await members.FindAsync(user, cancellationToken).ConfigureAwait(false))?.Employee;
        }

        return employee is { } worker ? await reads.FindPlacementsAsync(tenant, worker, cancellationToken).ConfigureAwait(false) : null;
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
