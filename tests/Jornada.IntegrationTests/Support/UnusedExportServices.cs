using System.Linq.Expressions;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// What the request and the reads of the exports (BLK-F1-029 parts 29e) and the reports (BLK-F1-032 part 32d-1: the structure and the legal
/// parameters; part 32i-1: the access of the requester of an exported report) take from Organization, Platform and Compliance, for a composition of
/// Reporting whose tests are of its daily facts and leave those modules out: the container is validated when it is built, so every handler of the
/// module must be constructible, and nothing of such a test reaches them, so any call fails. A service already registered is kept.
/// </summary>
internal static class UnusedExportServices
{
    public static IServiceCollection AddUnusedExportServices(this IServiceCollection services)
    {
        services.TryAddSingleton<IEmployeeScopeFilter>(Refusal.Instance);
        services.TryAddSingleton<IAssignedRoles>(Refusal.Instance);
        services.TryAddSingleton<ITenantMembers>(Refusal.Instance);
        services.TryAddSingleton<IAuditTrail>(Refusal.Instance);
        services.TryAddSingleton<IAuthorityExportTemplates>(Refusal.Instance);
        services.TryAddSingleton<IReportStructure>(Refusal.Instance);
        services.TryAddSingleton<ILegalParameters>(Refusal.Instance);

        // What the generation of the export of a report reads of the requester (BLK-F1-032 part 32i-1).
        services.TryAddSingleton<IPersonAccess>(Refusal.Instance);
        services.TryAddSingleton<IManagerReachPolicy>(Refusal.Instance);
        return services;
    }

    private sealed class Refusal
        : IEmployeeScopeFilter, IAssignedRoles, ITenantMembers, IAuditTrail, IAuthorityExportTemplates, IReportStructure, ILegalParameters, IPersonAccess,
            IManagerReachPolicy
    {
        public static readonly Refusal Instance = new();

        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope) => throw Unused();

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyList<AssignedRole>> GetAsync(UserId user, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<TenantMember?> FindAsync(UserId user, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyList<TenantMember>> ListAsync(TenantMemberQuery query, CancellationToken cancellationToken) => throw Unused();

        public Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken) => throw Unused();

        public Task<IReadOnlyList<AuthorityExportTemplateChoice>> GetChoicesAsync(LocalDate day, CancellationToken cancellationToken) => throw Unused();

        public Task<AuthorityExportTemplate?> FindAsync(Guid id, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyList<Guid>> GetDepartmentSubtreeAsync(Guid department, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyList<TeamMembershipPeriod>> ListTeamMembershipsAsync(
            IReadOnlyCollection<Guid>? teams, DateInterval dates, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetDepartmentNamesAsync(IReadOnlyCollection<Guid> departments, CancellationToken cancellationToken) =>
            throw Unused();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetTeamNamesAsync(IReadOnlyCollection<Guid> teams, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<EvaluationClosingPolicies> GetLargestEvaluationClosingAsync(DateInterval dates, CancellationToken cancellationToken) => throw Unused();

        public Task<LegalParameterValue?> GetAsync(string key, LocalDate day, CancellationToken cancellationToken) => throw Unused();

        public Task<LocalDate?> GetNextChangeAsync(string key, LocalDate day, CancellationToken cancellationToken) => throw Unused();

        public Task<IReadOnlyList<LegalParameterValue>> GetAllAsync(LocalDate day, CancellationToken cancellationToken) => throw Unused();

        public Task<WeeklyLegalValue> GetWeeklyAsync(string key, LocalDate weekStart, WeekCrossingRule rule, CancellationToken cancellationToken) => throw Unused();

        public Task<IReadOnlyList<StatutoryHoliday>> GetHolidaysAsync(int year, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<PersonAccess> ReadAsync(UserId user, CancellationToken cancellationToken) => throw Unused();

        public ValueTask<ManagerReach> GetAsync(CancellationToken cancellationToken) => throw Unused();

        private static NotSupportedException Unused() => new("The test leaves the exports and the reports out: their requests and their reads are tested elsewhere.");
    }
}
