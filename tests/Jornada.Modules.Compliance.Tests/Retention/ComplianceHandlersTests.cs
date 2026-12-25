using System.Data.Common;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Compliance.Retention;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// The stores of <c>compl</c> against the contract of BLK-F1-033 (parts 33i-1e-1 and 33i-1e-2a), in what is decided before any row is read: the twelve
/// pairs category–store of the inventory, how each is rectified, what a block, a suppression and each measure of retention do with them, that a subject
/// who is no worker finds nothing where only a worker has rows and that a worker is read under the tenant of the request. The context never connects: it stops where it would open its connection and says
/// under which tenant (<see cref="TenantProbe"/>). What they read in SQL Server, under the row-level security and the legal holds, is in
/// <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Compliance.cs</c> and <c>ArcoAccessExportTests.Audit.cs</c>.
/// </summary>
public sealed class ComplianceHandlersTests
{
    private const string Dpa = "Account compl.DpaAcceptance";
    private const string Request = "Requests compl.ArcoRequest";
    private const string Audit = "Audit compl.AuditEntry";
    private const string Network = "Network compl.AuditEntryNetwork";
    private const string Hold = "Audit compl.LegalHold";
    private const string Purge = "Audit compl.PurgeLogEntry";

    /// <summary>The stores read by the user of the titular as well as by their worker: a subject who is only a user has rows in them.</summary>
    private static readonly string[] ByUser = [Dpa, Audit, Network];

    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a005"));

    private static readonly TenantId OtherTenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000b005"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Pairs => [.. Handlers(Context(), new Accounts(null)).Select(static handler => Pair(handler))];

    public static TheoryData<string> PairsOfAWorker =>
        [.. Handlers(Context(), new Accounts(null)).Select(static handler => Pair(handler)).Where(static pair => !ByUser.Contains(pair))];

    [Fact]
    public void D56_compliance_has_one_handler_per_pair_of_the_inventory_each_rectified_as_08_says()
    {
        using var context = Context();
        var handlers = Handlers(context, new Accounts(null));

        handlers.Select(static handler => Pair(handler)).ShouldBe(
            [
                "TimeRecord compl.AgreementAcceptance", "TimeRecord compl.EmployeeAgreementStatus", "TimeRecord compl.ConsentEvent", Dpa, Request,
                "Requests compl.ArcoRequestEvent", "Requests compl.ArcoResolution", "Requests compl.ArcoCommandRun", Audit, Network, Hold, Purge,
            ],
            ignoreOrder: true);
        handlers.ShouldAllBe(handler => PersonalDataInventory.Entries.Single(entry => entry.Category == handler.Category && entry.Store == handler.Store).Status
            == PersonalDataStoreStatus.Handled);
        foreach (var handler in handlers)
        {
            handler.Rectification.ShouldBe(
                handler.Category switch
                {
                    DataCategory.TimeRecord => PersonalDataRectification.ByCorrectionEvent,
                    DataCategory.Audit => PersonalDataRectification.NotApplicable(PersonalDataGround.SecurityAndIntegrity),
                    DataCategory.Network => PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum),
                    _ => PersonalDataRectification.NotApplicable(PersonalDataGround.LegalObligation),
                },
                $"{Pair(handler)}: a new act rectifies the agreement and the consents (D15); the DPA and the ARCO procedure are kept as they were; 08 §4.10: "
                + "the logs, 'No aplica' (security and integrity), and the network, a captured technical datum");
        }
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task SUPUESTO_11_an_ARCO_block_records_only_the_resolution_and_touches_nothing(string pair)
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        var handler = Handler(context, pair, new Accounts(null));
        var holds = new Holds();

        var result = await handler.BlockAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token);

        (result.Applies, result.Outcomes.Count, holds.Asked, probe.Seen.Count).ShouldBe((true, 0, 0, 0), "the state Blocked comes with the term (BLK-F2-001)");
    }

    [Theory]
    [MemberData(nameof(PairsOfAWorker))]
    public async Task PRV_018_a_subject_who_is_no_worker_has_nothing_in_the_record_or_the_requests_and_nothing_is_read(string pair)
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        var handler = Handler(context, pair, new Accounts(null));
        var nobody = PersonalDataSubject.Of(UserId.From(Guid.CreateVersion7()));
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
        // The read of a worker reaches the database (and its row-level security) under the tenant of the request, the scope the handler opens: it is never
        // answered from memory, nor read under the tenant of the flow. With a scope of another tenant open, it refuses before anything is read.
        var probe = new TenantProbe();
        using var context = Context(probe);
        var accounts = new Accounts(UserId.From(Guid.CreateVersion7()));
        var handler = Handler(context, pair, accounts);
        var worker = PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()));

        await Should.ThrowAsync<TenantProbe.Reached>(() => handler.AccessAsync(Personal(worker, new Holds()), Token));
        await Should.ThrowAsync<TenantProbe.Reached>(() => handler.DeliverAsync(Personal(worker, new Holds()), new Delivery(), Token));
        probe.Seen.ShouldBe([Tenant, Tenant]);

        using (TenantScope.Begin(OtherTenant))
        {
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.AccessAsync(Personal(worker, new Holds()), Token))).Message.ShouldContain("another tenant");
            (await Should.ThrowAsync<InvalidOperationException>(() => handler.DeliverAsync(Personal(worker, new Holds()), new Delivery(), Token)))
                .Message.ShouldContain("another tenant");
        }

        probe.Seen.Count.ShouldBe(2, "nothing is read with another tenant open in the flow");
        List<TenantId?> asked = ByUser.Contains(pair) ? [Tenant, Tenant] : [];
        accounts.Asked.ShouldBe(asked, "only the DPA, the audit log and its network look for the user of the worker, under the tenant of the request");
    }

    [Fact]
    public async Task PRV_018_the_DPA_is_read_by_the_user_given_or_that_of_the_worker_and_a_worker_without_an_account_reads_nothing()
    {
        var probe = new TenantProbe();
        using var context = Context(probe);

        var withoutAccount = new Accounts(null);
        var result = await Handler(context, Dpa, withoutAccount).AccessAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), new Holds()), Token);
        (result.Outcomes.Count, withoutAccount.Asked.Count, probe.Seen.Count).ShouldBe((0, 1, 0), "a worker who never had an account accepted nothing");

        await Should.ThrowAsync<TenantProbe.Reached>(
            () => Handler(context, Dpa, withoutAccount).AccessAsync(Personal(PersonalDataSubject.Of(UserId.From(Guid.CreateVersion7())), new Holds()), Token));
        probe.Seen.ShouldBe([Tenant], "a user is read as given, under the tenant of the request");
        withoutAccount.Asked.Count.ShouldBe(1, "and no account is looked for");
    }

    [Fact]
    public async Task PRV_018_the_audit_log_is_read_by_the_worker_even_without_an_account_and_its_network_only_by_a_user_of_the_titular()
    {
        // The entries about the worker are theirs whether or not they ever had an account; the network is only that of the entries where they acted, so a
        // worker without an account has none and nothing is read. A user given is read as given, without looking for an account.
        var probe = new TenantProbe();
        using var context = Context(probe);
        var withoutAccount = new Accounts(null);
        var worker = PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()));

        await Should.ThrowAsync<TenantProbe.Reached>(() => Handler(context, Audit, withoutAccount).AccessAsync(Personal(worker, new Holds()), Token));
        var network = await Handler(context, Network, withoutAccount).DeliverAsync(Personal(worker, new Holds()), new Delivery(), Token);
        (network.Applies, network.Outcomes.Count, withoutAccount.Asked.Count).ShouldBe((true, 0, 2), "a worker without an account acted in no entry");
        probe.Seen.ShouldBe([Tenant], "only the audit log is read");

        var user = PersonalDataSubject.Of(UserId.From(Guid.CreateVersion7()));
        await Should.ThrowAsync<TenantProbe.Reached>(() => Handler(context, Network, withoutAccount).AccessAsync(Personal(user, new Holds()), Token));
        await Should.ThrowAsync<TenantProbe.Reached>(() => Handler(context, Audit, withoutAccount).DeliverAsync(Personal(user, new Holds()), new Delivery(), Token));
        probe.Seen.ShouldBe([Tenant, Tenant, Tenant], "a user is read as given, under the tenant of the request");
        withoutAccount.Asked.Count.ShouldBe(2, "and no account is looked for");
    }

    [Fact]
    public async Task PRV_020_the_suppression_does_not_apply_to_the_acts_the_DPA_the_ARCO_procedure_or_the_logs_and_the_network_erases_only_inside_a_command()
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        foreach (var handler in Handlers(context, new Accounts(UserId.From(Guid.CreateVersion7()))))
        {
            var pair = Pair(handler);
            var holds = new Holds();
            Task<PersonalDataResult> Suppress() => handler.SuppressAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token);
            if (pair == Network)
            {
                // 08 §4.10: the cancellation of the network proceeds; it erases only through its signed procedure (part 33g-1f-1), inside the transaction of
                // a command: outside one it is not reached, nothing is listed and no hold is asked.
                (await Should.ThrowAsync<InvalidOperationException>(Suppress, pair)).Message.ShouldContain("inside the transaction of a command");
            }
            else
            {
                var result = await Suppress();
                var ground = pair is Audit or Purge ? PersonalDataGround.SecurityAndIntegrity : PersonalDataGround.LegalObligation;
                (result.Applies, result.NotApplicableGround, result.Outcomes.Count).ShouldBe((false, ground, 0), pair);
            }

            holds.Asked.ShouldBe(0, $"{pair}: nothing is erased, so no hold is asked");
        }

        probe.Seen.ShouldBeEmpty("no suppression reads or writes a row of compl");
    }

    [Fact]
    public async Task SUPUESTO_the_retention_by_term_keeps_the_pseudonymous_rows_fails_closed_where_it_cannot_and_never_deletes_nor_asks_a_hold()
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        foreach (var handler in Handlers(context, new Accounts(null)))
        {
            var pair = Pair(handler);
            foreach (var selection in Selections())
            {
                foreach (var measure in Enum.GetValues<RetentionMeasure>())
                {
                    var holds = new Holds();
                    Task<PersonalDataResult> Expire() => handler.ExpireAsync(Retention(measure, selection, holds), Token);
                    switch (pair, measure)
                    {
                        case (_, RetentionMeasure.Block):
                            (await Should.ThrowAsync<InvalidOperationException>(Expire, pair)).Message.ShouldContain("BLK-F2-001");
                            break;
                        case (Dpa or Hold, _):
                            (await Expire()).NotApplicableGround.ShouldBe(PersonalDataGround.LegalObligation, $"{pair} {measure}: R-TEN, it goes with the tenant");
                            break;
                        case (Request, RetentionMeasure.Dissociate):
                            (await Should.ThrowAsync<InvalidOperationException>(Expire, pair)).Message.ShouldContain("33g-1", Case.Sensitive, "the note and the reason");
                            break;
                        case (Network, RetentionMeasure.Delete):
                            // R-IP: by age, deferred until the retention policy is in the database; by people, never (part 33g-1f-1).
                            (await Should.ThrowAsync<InvalidOperationException>(Expire, $"{pair} {measure}")).Message
                                .ShouldContain(selection is RetentionSelection.RecordedBefore ? "BLK-F2-001" : "never by people");
                            break;
                        case (Network, _):
                            (await Should.ThrowAsync<InvalidOperationException>(Expire, $"{pair} {measure}")).Message.ShouldContain("does not apply to it");
                            break;
                        case (Audit or Purge, RetentionMeasure.Delete):
                            // R-IP, and R-AUD of the logs (retention.usp_PurgeAuditOlderThan): the privileged path of part 33g-1.
                            (await Should.ThrowAsync<InvalidOperationException>(Expire, $"{pair} {measure}")).Message.ShouldContain("33g-1");
                            break;
                        case (_, RetentionMeasure.Dissociate):
                            var kept = await Expire();
                            (kept.Applies, kept.Outcomes.Count).ShouldBe((true, 0), $"{pair}: 06 §8 (R-LAB) keeps the pseudonymous row");
                            break;
                        default:
                            (await Should.ThrowAsync<InvalidOperationException>(Expire, $"{pair} {measure}")).Message.ShouldContain("never deletes");
                            break;
                    }

                    holds.Asked.ShouldBe(0, $"{pair} {measure}: nothing is erased, so no hold is asked");
                }
            }
        }

        probe.Seen.ShouldBeEmpty("no measure of retention reads or writes a row of compl");
    }

    private static IEnumerable<RetentionSelection> Selections() =>
    [
        new RetentionSelection.OfSubjects(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()))),
        new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 9, 1, 0, 0)),
    ];

    private static string Pair(IPersonalDataHandler handler) => $"{handler.Category} {handler.Store.Name}";

    private static IPersonalDataHandler Handler(ComplianceDbContext context, string pair, IEmployeeAccounts accounts) =>
        Handlers(context, accounts).Single(handler => Pair(handler) == pair);

    private static List<IPersonalDataHandler> Handlers(ComplianceDbContext context, IEmployeeAccounts accounts) =>
    [
        new AgreementAcceptanceHandler(context), new EmployeeAgreementStatusHandler(context), new ConsentEventHandler(context),
        new DpaAcceptanceHandler(context, accounts), new ArcoRequestHandler(context), new ArcoRequestEventHandler(context), new ArcoResolutionHandler(context),
        new ArcoCommandRunHandler(context), new AuditEntryHandler(context, accounts), new AuditEntryNetworkHandler(context, accounts, Suppression()),
        new LegalHoldHandler(context), new PurgeLogEntryHandler(context),
    ];

    private static SignedAuditNetworkSuppressionReader Suppression() => new(new UnitOfWorkConnection(static () => "Server=unreachable.invalid;Connect Timeout=1"));

    private static PersonalDataContext Personal(PersonalDataSubject subject, ILegalHoldFilter holds) => new(Tenant, Guid.CreateVersion7(), subject, false, holds);

    private static RetentionContext Retention(RetentionMeasure measure, RetentionSelection selection, ILegalHoldFilter holds) =>
        new(Tenant, Guid.CreateVersion7(), measure, selection, false, holds);

    private static ComplianceDbContext Context(TenantProbe? probe = null) => new(
        new DbContextOptionsBuilder<ComplianceDbContext>().UseSqlServer("Server=unreachable.invalid;Connect Timeout=1").AddInterceptors(probe ?? new TenantProbe()).Options,
        new FlowTenant());

    /// <summary>The tenant of the flow, as the hosts give it to a context (<c>AmbientTenantContext</c>).</summary>
    private sealed class FlowTenant : ITenantContext
    {
        public TenantId? TenantId => TenantScope.Current;
    }

    /// <summary>The account of every worker (or none), and the tenant of the flow each time it is asked.</summary>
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
