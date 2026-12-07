using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// Whom a person proposes corrections to (RN-161; 07 §2.3 <c>Correction.Propose</c>: "T (proponer si política) · O · A"): HR in its scope and the
/// administrator always, and a manager their team only while the policy of that worker allows it (<c>Correction.manager_can_propose</c>).
/// </summary>
/// <param name="Granted">The reach of the grants without a condition (<see cref="IScopeResolver.ResolveAsync"/>): HR in its scope and the administrator.</param>
/// <param name="ByPolicy">
/// The reach of the grant "si política" (<see cref="IScopeResolver.ResolveConditionalAsync"/> with <c>CompanyPolicy</c>): the team of a manager, before the
/// policy of each worker.
/// </param>
/// <remarks>
/// <c>SUPUESTO:</c> the policy is the one of the worker on the workday the correction corrects (RN-220, RN-222), as every other value the correction reads;
/// a worker not placed that day has none, and their manager does not reach them. An administrator proposes as HR (origin <c>Hr</c>): 06 has no origin of
/// its own for them.
/// </remarks>
internal sealed record ProposerScope(EmployeeScope Granted, EmployeeScope ByPolicy)
{
    /// <summary>
    /// The origin a proposal of this person about <paramref name="employee"/> takes (06 <c>Origin</c>): <see cref="CorrectionOrigin.Hr"/> when a grant
    /// without a condition reaches them, <see cref="CorrectionOrigin.Manager"/> when only the team does and the policy of the worker that day allows it;
    /// null when the person does not reach them (07 §2.3: 404).
    /// </summary>
    public async ValueTask<CorrectionOrigin?> OriginAsync(
        EmployeeId employee, LocalDate workday, IEmployeeScopeFilter filter, IOrganizationQueries organization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        if (await Granted.IncludesAsync(employee, filter, cancellationToken).ConfigureAwait(false))
        {
            return CorrectionOrigin.Hr;
        }

        if (!await ByPolicy.IncludesAsync(employee, filter, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var policies = await organization.GetCorrectionPoliciesAsync(employee, workday, cancellationToken).ConfigureAwait(false);
        return policies is { ManagerCanPropose: true } ? CorrectionOrigin.Manager : null;
    }
}
