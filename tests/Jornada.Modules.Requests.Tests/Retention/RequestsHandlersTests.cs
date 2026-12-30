using System.Data.Common;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Persistence;
using Jornada.Modules.Requests.Retention;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace Jornada.Modules.Requests.Tests.Retention;

/// <summary>
/// The stores of <c>req</c> against the contract of BLK-F1-033 (parts 33i-1e-2b, 33i-1e-3 and 33i-1e-4), in what is decided before any row is read: the six pairs
/// category–store of the inventory and that the module registers them, how each is rectified, what a block, a suppression and each measure of retention do
/// with them, that a subject who is no worker finds nothing and that a worker and their account are read under the tenant of the request. The context never connects: it
/// stops where it would open its connection and says under which tenant (<see cref="TenantProbe"/>). What they read in SQL Server, under the row-level
/// security and the legal holds, is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Requests.cs</c>.
/// </summary>
public sealed class RequestsHandlersTests
{
    private const string Steps = "Requests req.ApprovalStep";

    private const string Notes = "Requests req.RequestNote";

    private const string Delegations = "Requests req.ApprovalDelegation";

    private const string Escalations = "Requests req.ApprovalEscalation";

    private const string Requests = "Requests req.Request";

    private const string Events = "Requests req.RequestEvent";

    private const string Snapshots = "Requests req.ApprovalRouteSnapshot";

    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a034"));

    private static readonly TenantId OtherTenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000b034"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Pairs => [Steps, Notes, Delegations, Escalations, Requests, Events, Snapshots];

    [Fact]
    public void D56_requests_has_one_handler_per_pair_of_the_inventory_each_rectified_by_an_event_of_correction()
    {
        using var context = Context();
        var handlers = Handlers(context, new Accounts(null));

        handlers.Select(static handler => Pair(handler)).ShouldBe([Steps, Notes, Delegations, Escalations, Requests, Events, Snapshots], ignoreOrder: true);
        handlers.ShouldAllBe(
            static handler => handler.Rectification == PersonalDataRectification.ByCorrectionEvent,
            "08 §4.10, Solicitudes: what affects a closed record, by correction (D14)");
    }

    [Fact]
    public void D56_the_module_registers_the_seven_handlers_and_the_accounts_of_the_workers()
    {
        var services = new ServiceCollection().AddRequestsModule();

        services.Where(static d => d.ServiceType == typeof(IPersonalDataHandler)).Select(static d => d.ImplementationType)
            .ShouldBe(
                [
                    typeof(ApprovalStepHandler), typeof(RequestNoteHandler), typeof(ApprovalDelegationHandler), typeof(ApprovalEscalationHandler),
                    typeof(RequestHandler), typeof(RequestEventHandler), typeof(ApprovalRouteSnapshotHandler),
                ],
                ignoreOrder: true);
        services.Where(static d => d.ServiceType == typeof(IPersonalDataHandler)).ShouldAllBe(static d => d.Lifetime == ServiceLifetime.Scoped);
        services.ShouldContain(static d => d.ServiceType == typeof(IEmployeeAccounts), "the handlers find the user of the worker");
        services.ShouldNotContain(static d => d.ServiceType == typeof(IRetentionHandler), "never the facet alone");
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task SUPUESTO_11_an_ARCO_block_records_only_the_resolution_and_touches_nothing(string pair)
    {
        var probe = new TenantProbe();
        var accounts = new Accounts(UserId.From(Guid.CreateVersion7()));
        using var context = Context(probe);
        var handler = Handler(context, accounts, pair);
        var holds = new Holds();

        var result = await handler.BlockAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token);

        (result.Applies, result.Outcomes.Count, holds.Asked, probe.Seen.Count, accounts.Asked.Count)
            .ShouldBe((true, 0, 0, 0, 0), "the state Blocked comes with the term (BLK-F2-001)");
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task PRV_018_a_subject_who_is_no_worker_has_nothing_in_req_and_nothing_is_read(string pair)
    {
        var probe = new TenantProbe();
        var accounts = new Accounts(UserId.From(Guid.CreateVersion7()));
        using var context = Context(probe);
        var handler = Handler(context, accounts, pair);
        var nobody = PersonalDataSubject.Of(UserId.From(Guid.CreateVersion7()));
        var delivery = new Delivery();

        (await handler.AccessAsync(Personal(nobody, new Holds()), Token)).Outcomes.ShouldBeEmpty();
        (await handler.DeliverAsync(Personal(nobody, new Holds()), delivery, Token)).Outcomes.ShouldBeEmpty();
        delivery.Records.ShouldBeEmpty();
        (probe.Seen.Count, accounts.Asked.Count).ShouldBe((0, 0), "nothing is read for a subject who is no worker, not even an account");
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task PRV_018_a_worker_and_their_account_are_read_under_the_tenant_of_the_request(string pair)
    {
        // The account and the rows of a worker are read (under row-level security) in the tenant of the request, the scope the handler opens: never answered
        // from memory, nor read under the tenant of the flow. With a scope of another tenant open, it refuses before anything is read.
        var probe = new TenantProbe();
        var accounts = new Accounts(UserId.From(Guid.CreateVersion7()));
        using var context = Context(probe);
        var handler = Handler(context, accounts, pair);
        var worker = PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()));

        await Should.ThrowAsync<TenantProbe.Reached>(() => handler.AccessAsync(Personal(worker, new Holds()), Token));
        await Should.ThrowAsync<TenantProbe.Reached>(() => handler.DeliverAsync(Personal(worker, new Holds()), new Delivery(), Token));
        probe.Seen.ShouldBe([Tenant, Tenant]);
        accounts.Asked.ShouldBe([Tenant, Tenant]);

        using (TenantScope.Begin(OtherTenant))
        {
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.AccessAsync(Personal(worker, new Holds()), Token))).Message.ShouldContain("another tenant");
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.DeliverAsync(Personal(worker, new Holds()), new Delivery(), Token)))
                .Message.ShouldContain("another tenant");
        }

        (probe.Seen.Count, accounts.Asked.Count).ShouldBe((2, 2), "nothing is read with another tenant open in the flow");
    }

    [Fact]
    public async Task PRV_020_the_cancellation_of_a_step_a_note_a_delegation_an_escalation_a_request_or_its_event_does_not_apply_while_it_supports_the_record_and_none_asks_a_hold()
    {
        // 08 §4.10, "Solicitudes": "Bloqueo mientras sirvan de soporte laboral; luego se suprimen". Since part 33g-1f-2b (open question 121) the note
        // answers as the other stores: the cancellation is a block recorded by the resolution, not an early deletion. Dry run or not, whether a hold would
        // cover the titular or not, and whatever the state of the request the note is about (nothing of it is read), no row is read and no hold is asked.
        var probe = new TenantProbe();
        var accounts = new Accounts(UserId.From(Guid.CreateVersion7()));
        using var context = Context(probe);
        var subject = PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()));

        foreach (var pair in new[] { Steps, Notes, Delegations, Escalations, Requests, Events, Snapshots })
        {
            foreach (var (dryRun, held) in new[] { (true, false), (false, false), (false, true) })
            {
                var holds = new Holds(held);
                var kept = await Handler(context, accounts, pair).SuppressAsync(new(Tenant, Guid.CreateVersion7(), subject, dryRun, holds), Token);
                (kept.Applies, kept.NotApplicableGround, kept.Outcomes.Count, holds.Asked).ShouldBe(
                    (false, PersonalDataGround.LegalObligation, 0, 0), $"{pair}, dry run {dryRun}, held {held}, 08 §4.10: block while it supports the record of the workday");
            }
        }

        (probe.Seen.Count, accounts.Asked.Count).ShouldBe((0, 0), "nothing is read: the text, the salt and the commitment of a note stay as they are");
    }

    [Fact]
    public async Task SUPUESTO_the_dissociation_keeps_the_steps_delegations_escalations_requests_and_events_waits_for_the_privileged_path_for_the_notes_the_block_by_term_for_BLK_F2_001_and_nothing_is_deleted()
    {
        var probe = new TenantProbe();
        var accounts = new Accounts(UserId.From(Guid.CreateVersion7()));
        using var context = Context(probe);
        foreach (var handler in Handlers(context, accounts))
        {
            var pair = Pair(handler);
            foreach (var selection in Selections())
            {
                foreach (var measure in Enum.GetValues<RetentionMeasure>())
                {
                    var holds = new Holds();
                    Task<PersonalDataResult> Expire() => handler.ExpireAsync(Retention(measure, selection, holds), Token);
                    if (measure == RetentionMeasure.Dissociate && pair != Notes)
                    {
                        var result = await Expire();
                        (result.Applies, result.Outcomes.Count).ShouldBe((true, 0), $"{pair}: 06 §8 (R-LAB) keeps the pseudonymous row");
                    }
                    else
                    {
                        var expected = measure switch
                        {
                            RetentionMeasure.Dissociate => "part 33g-1, PR #48",
                            RetentionMeasure.Block => "BLK-F2-001",
                            _ => "never deletes",
                        };
                        (await Should.ThrowAsync<InvalidOperationException>(Expire, $"{pair} {measure}")).Message.ShouldContain(expected);
                    }

                    holds.Asked.ShouldBe(0, $"{pair} {measure}: nothing is erased, so no hold is asked");
                }
            }
        }

        (probe.Seen.Count, accounts.Asked.Count).ShouldBe((0, 0), "no measure of retention reads or writes a row of req");
    }

    private static IEnumerable<RetentionSelection> Selections() =>
    [
        new RetentionSelection.OfSubjects(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()))),
        new RetentionSelection.RecordedBefore(Instant.FromUtc(2027, 9, 1, 0, 0)),
    ];

    private static string Pair(IPersonalDataHandler handler) => $"{handler.Category} {handler.Store.Name}";

    private static IPersonalDataHandler Handler(RequestsDbContext context, IEmployeeAccounts accounts, string pair) =>
        Handlers(context, accounts).Single(handler => Pair(handler) == pair);

    private static List<IPersonalDataHandler> Handlers(RequestsDbContext context, IEmployeeAccounts accounts) =>
        [
            new ApprovalStepHandler(context, accounts), new RequestNoteHandler(context, accounts), new ApprovalDelegationHandler(context, accounts),
            new ApprovalEscalationHandler(context, accounts), new RequestHandler(context, accounts), new RequestEventHandler(context, accounts),
            new ApprovalRouteSnapshotHandler(context, accounts),
        ];

    private static PersonalDataContext Personal(PersonalDataSubject subject, ILegalHoldFilter holds) => new(Tenant, Guid.CreateVersion7(), subject, false, holds);

    private static RetentionContext Retention(RetentionMeasure measure, RetentionSelection selection, ILegalHoldFilter holds) =>
        new(Tenant, Guid.CreateVersion7(), measure, selection, false, holds);

    private static RequestsDbContext Context(TenantProbe? probe = null) => new(
        new DbContextOptionsBuilder<RequestsDbContext>().UseSqlServer("Server=unreachable.invalid;Connect Timeout=1").AddInterceptors(probe ?? new TenantProbe()).Options,
        new FlowTenant());

    /// <summary>The tenant of the flow, as the hosts give it to a context (<c>AmbientTenantContext</c>).</summary>
    private sealed class FlowTenant : ITenantContext
    {
        public TenantId? TenantId => TenantScope.Current;
    }

    /// <summary>The account of every worker: the user given, under the tenant of the flow it records.</summary>
    private sealed class Accounts(UserId? user) : IEmployeeAccounts
    {
        public List<TenantId?> Asked { get; } = [];

        public ValueTask<UserId?> FindUserAsync(EmployeeId employee, CancellationToken cancellationToken)
        {
            Asked.Add(TenantScope.Current);
            return ValueTask.FromResult(user);
        }

        public ValueTask<UserId?> FindActiveUserAsync(EmployeeId employee, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The access reads the account whatever its status.");

        public ValueTask<IReadOnlyDictionary<EmployeeId, UserId>> FindActiveUsersAsync(IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The access reads one worker.");

        public ValueTask<(TenantMemberStatus Status, EmployeeId? Employee)> FindMembershipAsync(UserId user, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The access never reads a membership.");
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

    private sealed class Delivery : IPersonalDataDelivery
    {
        public List<PersonalDataRecord> Records { get; } = [];

        public void Write(PersonalDataRecord record) => Records.Add(record);
    }

    /// <summary>Counts what it is asked; holds everybody when <paramref name="held"/>, nobody otherwise.</summary>
    private sealed class Holds(bool held = false) : ILegalHoldFilter
    {
        public int Asked { get; private set; }

        public ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken)
        {
            Asked++;
            return ValueTask.FromResult(held ? LegalHoldVerdict.CoveredBy(Guid.CreateVersion7()) : LegalHoldVerdict.NotHeld);
        }
    }
}
