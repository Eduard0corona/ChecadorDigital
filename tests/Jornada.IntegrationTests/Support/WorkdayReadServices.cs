using System.Linq.Expressions;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// What the reads of the workdays of Attendance (BLK-F1-022 part 22a: <c>GET /me/workdays</c> and <c>GET /employees/{employeeId}/workdays</c>) take
/// from Organization, for a composition of Attendance whose tests are of its calculation, its queue or its missing punches and leave Organization out:
/// the container is validated when it is built, so every handler of the module must be constructible, and nothing of such a test reaches them, so any
/// call fails. A service already registered is kept.
/// </summary>
internal static class WorkdayReadServices
{
    public static IServiceCollection AddUnusedWorkdayReadServices(this IServiceCollection services)
    {
        services.TryAddSingleton<IEmployeeScopeFilter>(Refusal.Instance);
        services.TryAddSingleton<ITenantMembers>(Refusal.Instance);
        services.TryAddSingleton<IReportStructure>(Refusal.Instance);
        return services;
    }

    private sealed class Refusal : IEmployeeScopeFilter, ITenantMembers, IReportStructure
    {
        public static readonly Refusal Instance = new();

        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope) => throw Unused();

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<TenantMember?> FindAsync(UserId user, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyList<TenantMember>> ListAsync(TenantMemberQuery query, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyList<Guid>> GetDepartmentSubtreeAsync(Guid department, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyList<TeamMembershipPeriod>> ListTeamMembershipsAsync(
            IReadOnlyCollection<Guid>? teams, DateInterval dates, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetDepartmentNamesAsync(IReadOnlyCollection<Guid> departments, CancellationToken cancellationToken) =>
            throw Unused();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetTeamNamesAsync(IReadOnlyCollection<Guid> teams, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<EvaluationClosingPolicies> GetLargestEvaluationClosingAsync(DateInterval dates, CancellationToken cancellationToken) => throw Unused();

        private static NotSupportedException Unused() => new("The test leaves the reads of the workdays out: they are tested elsewhere.");
    }
}
