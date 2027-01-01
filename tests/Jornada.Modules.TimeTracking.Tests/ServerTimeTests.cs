using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Time;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// <c>GET /time</c> without its endpoint (BLK-F1-006 part 6g-1; 07 <c>ServerTime</c>, RN-007): the instant to the millisecond, and whose values it reads.
/// The values of a worker with a labour relation in force, read from the context of their punch, are in the integration test.
/// </summary>
public sealed class ServerTimeTests
{
    // 15 January 2027, 15:00:04.2109999 UTC: the milliseconds stay, the rest is cut, never rounded up.
    private static readonly Instant Now = Instant.FromUtc(2027, 1, 15, 15, 0, 4) + Duration.FromTicks(2_109_999);

    private static readonly PunchPolicies TenantLevel = new(
        Duration.FromSeconds(60), Duration.FromSeconds(200), RiskSeverities.Medium, 50, Duration.FromHours(4), Duration.FromHours(16), Duration.FromHours(48), 100, 0, 250);

    // The defaults of 03 §12.3, which the real query reads outside a tenant (ServerTimeTests of the integration tests).
    private static readonly PunchPolicies Defaults = new(
        Duration.FromSeconds(60), Duration.FromSeconds(300), RiskSeverities.Medium, 50, Duration.FromHours(4), Duration.FromHours(16), Duration.FromHours(72), 100, 0, 250);

    [Fact]
    public async Task Outside_a_tenant_nobody_is_a_member_the_values_are_those_of_the_tenant_level()
    {
        // Without a tenant (a job of the platform; every session names one): the members of a tenant are never read, and the tenant level is read, which
        // outside a tenant has no row of any tenant (the filter of EF and the RLS). This structure answers the defaults there, as the real query does.
        var members = new Members(employee: null);
        var organization = new Organization(inTenant: false);

        var time = await HandleAsync(tenant: null, members, organization, UserId.From(Guid.CreateVersion7()));

        time.ShouldBe(new ServerTime("2027-01-15T15:00:04.210Z", 300, 72, TimeToken: null));
        members.Reads.ShouldBe(0);
        organization.ContextReads.ShouldBe(0);
    }

    [Fact]
    public async Task A_person_without_an_employee_record_or_without_a_relation_in_force_gets_the_tenant_level()
    {
        var organization = new Organization();
        (await HandleAsync(TestTenant, new Members(employee: null), organization, UserId.From(Guid.CreateVersion7())))
            .ShouldBe(new ServerTime("2027-01-15T15:00:04.210Z", 200, 48, TimeToken: null));
        organization.ContextReads.ShouldBe(0);

        // A worker whose relation is not in force now has no context: the tenant level too, read at the same instant.
        var worker = new Organization();
        (await HandleAsync(TestTenant, new Members(EmployeeId.From(Guid.CreateVersion7())), worker, UserId.From(Guid.CreateVersion7())))
            .ShouldBe(new ServerTime("2027-01-15T15:00:04.210Z", 200, 48, TimeToken: null));
        worker.ContextReads.ShouldBe(1);
        worker.Instants.ShouldBe([Instant.FromUtc(2027, 1, 15, 15, 0, 4) + Duration.FromMilliseconds(210), Instant.FromUtc(2027, 1, 15, 15, 0, 4) + Duration.FromMilliseconds(210)]);

        // A session that names nobody: no member to read.
        var members = new Members(employee: null);
        (await HandleAsync(TestTenant, members, new Organization(), person: null)).MaxClockSkewSeconds.ShouldBe(200);
        members.Reads.ShouldBe(0);
    }

    private static TenantId TestTenant { get; } = TenantId.From(Guid.CreateVersion7());

    private static async Task<ServerTime> HandleAsync(TenantId? tenant, Members members, Organization organization, UserId? person)
    {
        var handler = new GetServerTimeHandler(new Tenant(tenant), members, organization, new StoppedClock(Now));
        var result = await handler.Handle(new GetServerTimeQuery(person), TestContext.Current.CancellationToken);
        result.IsSuccess.ShouldBeTrue();
        return result.Value;
    }

    private sealed class Tenant(TenantId? tenant) : ITenantContext
    {
        public TenantId? TenantId => tenant;
    }

    private sealed class StoppedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }

    private sealed class Members(EmployeeId? employee) : ITenantMembers
    {
        public int Reads { get; private set; }

        public ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken)
        {
            Reads++;
            return ValueTask.FromResult(employee);
        }

        public ValueTask<TenantMember?> FindAsync(UserId user, CancellationToken cancellationToken) => ValueTask.FromResult<TenantMember?>(null);

        public ValueTask<IReadOnlyList<TenantMember>> ListAsync(TenantMemberQuery query, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<TenantMember>>([]);
    }

    /// <summary>A structure where no worker has a relation in force, and whose tenant sets 200 s and 48 h; outside a tenant, the defaults.</summary>
    private sealed class Organization(bool inTenant = true) : IOrganizationQueries
    {
        public int ContextReads { get; private set; }

        public List<Instant> Instants { get; } = [];

        public ValueTask<PunchContext?> GetPunchContextAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken)
        {
            ContextReads++;
            Instants.Add(instant);
            return ValueTask.FromResult<PunchContext?>(null);
        }

        public ValueTask<WorkdayPolicies?> GetWorkdayPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<CorrectionPolicies?> GetCorrectionPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<ApprovalPolicies?> GetApprovalPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<TimesheetPolicies?> GetTimesheetPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<DirectManagerReading> ReadDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EmployeeId?> GetDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EscalationRecipient> GetEscalationRecipientAsync(
            EmployeeId employee, LocalDate workdayDate, Instant instant, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<PunchPolicies> GetTenantPunchPoliciesAsync(Instant instant, CancellationToken cancellationToken)
        {
            Instants.Add(instant);
            return ValueTask.FromResult(inTenant ? TenantLevel : Defaults);
        }

        public ValueTask<WorkSiteEmployers?> GetWorkSiteEmployersAsync(Guid workSite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetWorkSiteNamesAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<EmployeeId, string>> GetEmployeeDisplayNamesAsync(
            IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<bool> EmployerExistsAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<string?> GetEmployerLegalNameAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployerWorker>> ListEmployerWorkersAsync(Guid employer, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<Guid>> GetEmployersInForceAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EmployerProfile?> GetEmployerProfileAsync(Guid employer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<Guid, WorkSiteLabel>> GetWorkSiteLabelsAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployerEmployment>> ListEmployerEmploymentsAsync(
            Guid employer,
            DateInterval dates,
            EmployeeId? after,
            int limit,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> EmployeeExistsAsync(EmployeeId employee, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> DepartmentExistsAsync(Guid department, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> TeamExistsAsync(Guid team, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<bool> PolicyGroupExistsAsync(Guid policyGroup, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<EmployeePlacements?> GetEmployeePlacementsAsync(EmployeeId employee, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployeeId>> ListEmployeesInForceAsync(DateInterval dates, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<Guid?> FindAllowedIpRangeAsync(Guid workSite, LocalDate day, System.Net.IPAddress address, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<GeofenceOutcome> EvaluateGeofencesAsync(
            Guid workSite, Instant at, GeofenceReading reading, int maxAccuracyM, int marginM, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<GeofenceInForce>> GetGeofencesInForceAsync(Guid workSite, Instant at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
