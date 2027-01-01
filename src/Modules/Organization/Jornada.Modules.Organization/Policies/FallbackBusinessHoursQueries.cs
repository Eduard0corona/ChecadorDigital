using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// <see cref="IFallbackBusinessHours"/> over the values of the tenant of the request (BLK-F2-004 part 4j-2): the placement of the approver on the date, as
/// <c>IOrganizationQueries.GetApprovalPoliciesAsync</c> reads it, or nobody in particular for the level <c>Tenant</c> alone, as
/// <c>GetTenantPunchPoliciesAsync</c> does; then one read of the values of the key.
/// </summary>
internal sealed class FallbackBusinessHoursQueries(OrganizationDbContext context) : IFallbackBusinessHours
{
    public async ValueTask<FallbackBusinessHours?> GetForApproverAsync(EmployeeId approver, LocalDate day, CancellationToken cancellationToken)
    {
        var id = approver.Value;
        var placements = await PolicyPlacements.LoadAsync(context, context.Employees.Where(row => row.Id == id).Select(static row => row.Id), day, cancellationToken)
            .ConfigureAwait(false);
        return placements is [var placement] ? await ResolveAsync(placement, day, cancellationToken).ConfigureAwait(false) : null;
    }

    public ValueTask<FallbackBusinessHours> GetOfTenantAsync(LocalDate day, CancellationToken cancellationToken) =>
        ResolveAsync(PolicyPlacement.Nobody, day, cancellationToken);

    private async ValueTask<FallbackBusinessHours> ResolveAsync(PolicyPlacement placement, LocalDate day, CancellationToken cancellationToken)
    {
        var candidates = await PolicyPlacements.CandidatesAsync(context, placement, day, ApprovalPolicyValues.FallbackKeys, cancellationToken).ConfigureAwait(false);
        return ApprovalPolicyValues.ResolveFallback(candidates, placement, day);
    }
}
