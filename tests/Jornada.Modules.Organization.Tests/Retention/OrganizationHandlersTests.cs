using System.Data.Common;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Retention;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Retention;

/// <summary>
/// The stores of <c>org</c> against the contract of BLK-F1-033 (part 33i-1c-1), in what is decided before any row is read: the thirteen pairs
/// category–store of the inventory, how each is rectified, what a block, a suppression and each measure of retention do with them, and that a subject who
/// is no worker finds nothing. The context never connects: it stops where it would open its connection and says under which tenant (<see cref="TenantProbe"/>).
/// What they read and delete in SQL Server,
/// under the row-level security and the legal holds, is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Organization.cs</c>.
/// </summary>
public sealed class OrganizationHandlersTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a001"));

    private static readonly TenantId OtherTenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000b001"));

    // The pseudonymous relations of the record of the workday that the dissociation of 06 §8 keeps (§2).
    private static readonly string[] KeptRelations =
        ["org.EmployeeAssignment", "org.ManagerAssignment", "org.ManagerClosure", "org.TeamMembership", "org.Team", "org.WorkSite", "org.RoleAssignment", "org.PolicyGroupMembership"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Pairs => [.. Handlers(Context()).Select(static handler => Pair(handler))];

    [Fact]
    public void D56_organization_has_one_handler_per_pair_of_the_inventory_each_rectified_by_an_audited_edit()
    {
        using var context = Context();
        var handlers = Handlers(context);

        handlers.Select(static handler => Pair(handler)).ShouldBe(
        [
            .. ((string[])["org.Employee", "org.Employment", .. KeptRelations, "org.PolicyValue"]).Select(static table => $"TimeRecord {table}"),
            "Account org.Employee",
            "Account org.Invitation",
        ],
        ignoreOrder: true);
        handlers.Select(static handler => Pair(handler)).Distinct().Count().ShouldBe(13);
        handlers.ShouldAllBe(static handler => handler.Rectification == PersonalDataRectification.ByAuditedEdit, "08 §4.10: the profile and the relations by HR, with audit");
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task SUPUESTO_11_an_ARCO_block_records_only_the_resolution_and_touches_nothing(string pair)
    {
        using var context = Context();
        var handler = Handler(context, pair);
        var holds = new Holds();

        var result = await handler.BlockAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token);

        (result.Applies, result.Outcomes.Count, holds.Asked).ShouldBe((true, 0, 0), "the state Blocked comes with the term (BLK-F2-001)");
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task PRV_018_a_subject_who_is_no_worker_has_nothing_in_org_and_nothing_is_read(string pair)
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        var handler = Handler(context, pair);
        var nobody = PersonalDataSubject.Of(UserId.From(Guid.CreateVersion7()));
        if (pair == "TimeRecord org.RoleAssignment")
        {
            // A user names their roles: it reads them, under the tenant of the request.
            await Should.ThrowAsync<TenantProbe.Reached>(() => handler.AccessAsync(Personal(nobody, new Holds()), Token));
            probe.Seen.ShouldBe([Tenant]);
            return;
        }

        var delivery = new Delivery();
        (await handler.AccessAsync(Personal(nobody, new Holds()), Token)).Outcomes.ShouldBeEmpty();
        (await handler.DeliverAsync(Personal(nobody, new Holds()), delivery, Token)).Outcomes.ShouldBeEmpty();
        delivery.Records.ShouldBeEmpty();
        probe.Seen.ShouldBeEmpty("nothing is read for a subject who is no worker");
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task PRV_018_a_worker_is_read_from_the_store_under_the_tenant_of_the_request(string pair)
    {
        // The read of a titular reaches the database (and its row-level security) under the tenant of the request, the scope the handler opens: it is never
        // answered from memory, nor read under the tenant of the flow. With a scope of another tenant open, it refuses before anything is read. The worker
        // has a user too, so that the roles are read by it (no worker has an account here).
        var probe = new TenantProbe();
        using var context = Context(probe);
        var handler = Handler(context, pair);
        var titular = new PersonalDataSubject(EmployeeId.From(Guid.CreateVersion7()), UserId.From(Guid.CreateVersion7()));

        await Should.ThrowAsync<TenantProbe.Reached>(() => handler.AccessAsync(Personal(titular, new Holds()), Token));
        await Should.ThrowAsync<TenantProbe.Reached>(() => handler.DeliverAsync(Personal(titular, new Holds()), new Delivery(), Token));
        probe.Seen.ShouldBe([Tenant, Tenant]);

        using (TenantScope.Begin(OtherTenant))
        {
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.AccessAsync(Personal(titular, new Holds()), Token))).Message.ShouldContain("another tenant");
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.DeliverAsync(Personal(titular, new Holds()), new Delivery(), Token)))
                .Message.ShouldContain("another tenant");
        }

        probe.Seen.Count.ShouldBe(2, "nothing is read with another tenant open in the flow");
    }

    [Fact]
    public async Task D28_the_invitations_of_a_worker_are_read_before_their_erasure_under_the_tenant_of_the_operation()
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        var handler = Handler(context, "Account org.Invitation");
        var worker = PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()));
        var holds = new Holds();
        Task<PersonalDataResult> Suppress() => handler.SuppressAsync(Personal(worker, holds), Token);
        Task<PersonalDataResult> Expire() => handler.ExpireAsync(Retention(RetentionMeasure.Delete, new RetentionSelection.OfSubjects(worker), holds), Token);

        await Should.ThrowAsync<TenantProbe.Reached>(Suppress);
        await Should.ThrowAsync<TenantProbe.Reached>(Expire);
        probe.Seen.ShouldBe([Tenant, Tenant]);

        using (TenantScope.Begin(OtherTenant))
        {
            (await Should.ThrowAsync<InvalidOperationException>(Suppress)).Message.ShouldContain("another tenant");
            (await Should.ThrowAsync<InvalidOperationException>(Expire)).Message.ShouldContain("another tenant");
        }

        (probe.Seen.Count, holds.Asked).ShouldBe((2, 0), "nothing is read, asked or erased with another tenant open in the flow");
    }

    [Fact]
    public async Task PRV_020_the_record_of_the_workday_is_kept_by_law_so_its_suppression_does_not_apply_and_says_why()
    {
        using var context = Context();
        foreach (var handler in Handlers(context).Where(static handler => handler.Category == DataCategory.TimeRecord))
        {
            var holds = new Holds();
            var result = await handler.SuppressAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token);

            (result.Applies, result.NotApplicableGround, holds.Asked).ShouldBe((false, PersonalDataGround.LegalObligation, 0), Pair(handler));
        }
    }

    [Fact]
    public async Task SUPUESTO_the_measures_of_the_privileged_path_and_of_BLK_F2_001_fail_closed_and_a_kept_relation_dissociates_as_it_is()
    {
        using var context = Context();
        foreach (var handler in Handlers(context))
        {
            var pair = Pair(handler);
            foreach (var measure in Enum.GetValues<RetentionMeasure>())
            {
                Task<PersonalDataResult> Expire() =>
                    handler.ExpireAsync(Retention(measure, new RetentionSelection.OfSubjects(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())))), Token);
                var kept = handler.Category == DataCategory.TimeRecord && KeptRelations.Contains(handler.Store.Name) && measure == RetentionMeasure.Dissociate;
                if (kept)
                {
                    (await Expire()).Outcomes.ShouldBeEmpty($"{pair}: 06 §8 keeps the pseudonymous relation");
                }
                else if (pair != "Account org.Invitation" || measure != RetentionMeasure.Delete)
                {
                    var failure = await Should.ThrowAsync<InvalidOperationException>(Expire, $"{pair} {measure}");
                    failure.Message.ShouldContain(measure switch
                    {
                        RetentionMeasure.Block => "BLK-F2-001",
                        RetentionMeasure.Dissociate when pair != "Account org.Invitation" => "33g-1",
                        RetentionMeasure.Delete when pair == "Account org.Employee" => "33g-1",
                        _ => "does not apply",
                    });
                }
            }
        }

        // The contact goes only with the dissociation of the worker; an invitation, by people, never by its age.
        var contact = Handler(context, "Account org.Employee");
        (await Should.ThrowAsync<InvalidOperationException>(() => contact.SuppressAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), new Holds()), Token)))
            .Message.ShouldContain("33g-1");
        var invitations = Handler(context, "Account org.Invitation");
        (await Should.ThrowAsync<InvalidOperationException>(() => invitations.ExpireAsync(
            Retention(RetentionMeasure.Delete, new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 9, 1, 0, 0))), Token))).Message.ShouldContain("R-CTA");
    }

    [Fact]
    public async Task D28_an_invitation_of_a_subject_who_is_no_worker_is_neither_asked_about_nor_erased()
    {
        using var context = Context();
        var handler = Handler(context, "Account org.Invitation");
        var holds = new Holds();
        var nobody = PersonalDataSubject.Of(UserId.From(Guid.CreateVersion7()));

        (await handler.SuppressAsync(Personal(nobody, holds), Token)).Outcomes.ShouldBeEmpty();
        (await handler.ExpireAsync(Retention(RetentionMeasure.Delete, new RetentionSelection.OfSubjects(nobody), holds), Token)).Outcomes.ShouldBeEmpty();
        holds.Asked.ShouldBe(0);
    }

    private static string Pair(IPersonalDataHandler handler) => $"{handler.Category} {handler.Store.Name}";

    private static IPersonalDataHandler Handler(OrganizationDbContext context, string pair) => Handlers(context).Single(handler => Pair(handler) == pair);

    private static List<IPersonalDataHandler> Handlers(OrganizationDbContext context) =>
    [
        new EmployeeIdentificationHandler(context, new NoEncryptor()),
        new EmployeeContactHandler(context),
        new EmploymentHandler(context),
        new EmployeeAssignmentHandler(context),
        new ManagerAssignmentHandler(context),
        new ManagerClosureHandler(context),
        new TeamMembershipHandler(context),
        new TeamLeaderHandler(context),
        new WorkSiteResponsibleHandler(context),
        new RoleAssignmentHandler(context, new NoAccounts()),
        new PolicyGroupMembershipHandler(context),
        new PolicyValueHandler(context),
        new InvitationHandler(context),
    ];

    private static PersonalDataContext Personal(PersonalDataSubject subject, ILegalHoldFilter holds) => new(Tenant, Guid.CreateVersion7(), subject, false, holds);

    private static RetentionContext Retention(RetentionMeasure measure, RetentionSelection selection, ILegalHoldFilter? holds = null) =>
        new(Tenant, Guid.CreateVersion7(), measure, selection, false, holds ?? new Holds());

    private static OrganizationDbContext Context(TenantProbe? probe = null) => new(
        new DbContextOptionsBuilder<OrganizationDbContext>().UseSqlServer("Server=unreachable.invalid;Connect Timeout=1").AddInterceptors(probe ?? new TenantProbe()).Options,
        new FlowTenant());

    /// <summary>The tenant of the flow, as the hosts give it to a context (<c>AmbientTenantContext</c>).</summary>
    private sealed class FlowTenant : ITenantContext
    {
        public TenantId? TenantId => TenantScope.Current;
    }

    /// <summary>Records the tenant of the flow where the context would open its connection, and stops there: no read reaches a server.</summary>
    private sealed class TenantProbe : DbConnectionInterceptor
    {
        public List<TenantId?> Seen { get; } = [];

        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        {
            Seen.Add(TenantScope.Current);
            throw new Reached();
        }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Seen.Add(TenantScope.Current);
            throw new Reached();
        }

        public sealed class Reached() : Exception("The read reached the connection.");
    }

    /// <summary>Never asked: a subject who is no worker has no identifiers to reveal.</summary>
    private sealed class NoEncryptor : IFieldEncryptor
    {
        public Task<byte[]> EncryptAsync(EncryptedColumn column, Guid rowId, string value, CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<string> DecryptAsync(EncryptedColumn column, Guid rowId, byte[] value, CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<byte[]> BlindIndexAsync(EncryptedColumn indexColumn, string normalizedValue, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();
    }

    /// <summary>No worker has an account.</summary>
    private sealed class NoAccounts : IEmployeeAccounts
    {
        public ValueTask<UserId?> FindActiveUserAsync(EmployeeId employee, CancellationToken cancellationToken) => ValueTask.FromResult<UserId?>(null);

        public ValueTask<UserId?> FindUserAsync(EmployeeId employee, CancellationToken cancellationToken) => ValueTask.FromResult<UserId?>(null);

        public ValueTask<IReadOnlyDictionary<EmployeeId, UserId>> FindActiveUsersAsync(IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<EmployeeId, UserId>>(new Dictionary<EmployeeId, UserId>());

        public ValueTask<(TenantMemberStatus Status, EmployeeId? Employee)> FindMembershipAsync(UserId user, CancellationToken cancellationToken) =>
            ValueTask.FromResult<(TenantMemberStatus, EmployeeId?)>((TenantMemberStatus.None, null));
    }

    private sealed class Delivery : IPersonalDataDelivery
    {
        public List<PersonalDataRecord> Records { get; } = [];

        public void Write(PersonalDataRecord record) => Records.Add(record);
    }

    /// <summary>Counts what it is asked; nothing is held.</summary>
    private sealed class Holds : ILegalHoldFilter
    {
        public int Asked { get; private set; }

        public ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken)
        {
            Asked++;
            return ValueTask.FromResult(LegalHoldVerdict.NotHeld);
        }
    }
}
