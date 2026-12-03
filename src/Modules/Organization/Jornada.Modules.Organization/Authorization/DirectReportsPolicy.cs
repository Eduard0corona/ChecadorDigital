using Jornada.Application.Authorization;

namespace Jornada.Modules.Organization.Authorization;

/// <summary>
/// The reach of a manager in every tenant until the policies of the company store it (BLK-F1-005): the direct reports (02 §5.2, SUPUESTO of
/// <see cref="IManagerReachPolicy"/>). A tenant never gets the whole chain by default.
/// </summary>
internal sealed class DirectReportsPolicy : IManagerReachPolicy
{
    public ValueTask<ManagerReach> GetAsync(CancellationToken cancellationToken) => ValueTask.FromResult(ManagerReach.DirectReports);
}
