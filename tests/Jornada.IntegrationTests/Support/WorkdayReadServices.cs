using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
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
        return services.AddUnusedTimesheetIssuingServices();
    }

    /// <summary>
    /// What the issuing of the weekly summary (BLK-F1-028 part 28d-1) takes from Platform and Integrity, and its answers (part 28e-1) from the audit log, for
    /// the same compositions: refusals, unless a test or a module already registered its own.
    /// </summary>
    public static IServiceCollection AddUnusedTimesheetIssuingServices(this IServiceCollection services)
    {
        services.TryAddSingleton<IRegistrationRules>(Refusal.Instance);
        services.TryAddSingleton<IIntegrityLedger>(Refusal.Instance);
        services.TryAddSingleton<ICanonicalJson>(Refusal.Instance);
        services.TryAddSingleton<IAuditTrail>(Refusal.Instance);
        services.TryAddSingleton<IAuditActorAccessor>(Refusal.Instance);
        return services;
    }

    private sealed class Refusal : IEmployeeScopeFilter, ITenantMembers, IReportStructure, IRegistrationRules, IIntegrityLedger, ICanonicalJson, IAuditTrail,
        IAuditActorAccessor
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

        public Task<RegistrationObligation> GetObligationAsync(EmployerRegistrationProfile employer, LocalDate day, CancellationToken cancellationToken) => throw Unused();

        public Task<RegistrationSubjection> GetSubjectionAsync(
            EmployeeRegistrationProfile employee, IReadOnlyList<RegistrationExemptionRule> tenantExemptions, LocalDate day, CancellationToken cancellationToken) =>
            throw Unused();

        public Task<LedgerReceipt> AppendAsync(LedgerFact fact, CancellationToken cancellationToken) => throw Unused();

        public Task<IReadOnlyDictionary<long, string>> GetFingerprintsAsync(EmployeeId employee, IReadOnlyCollection<long> seqs, CancellationToken cancellationToken) =>
            throw Unused();

        public Task<IReadOnlyDictionary<long, ReadOnlyMemory<byte>>> GetEntryHashesAsync(
            EmployeeId employee, IReadOnlyCollection<long> seqs, CancellationToken cancellationToken) => throw Unused();

        public Task<ChainedFact?> GetFactAsync(EmployeeId employee, long seq, CancellationToken cancellationToken) => throw Unused();

        public Task<IReadOnlyDictionary<EmployeeId, ChainCut>> GetChainHeadsAsync(IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken) =>
            throw Unused();

        public byte[] Sha256(JsonObject value) => throw Unused();

        public byte[] Canonicalize(JsonObject value) => throw Unused();

        public AuditActorContext Current => throw Unused();

        public Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken) => throw Unused();

        private static NotSupportedException Unused() => new("The test leaves the reads of the workdays out: they are tested elsewhere.");
    }
}
