using System.Data.Common;
using Jornada.Application;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Retention;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Retention;

/// <summary>
/// The stores of <c>sched</c> against the contract of BLK-F1-033 (part 33i-1c-2), in what is decided before any row is read: the four pairs
/// category–store of the inventory, how each is rectified, what a block, a suppression and each measure of retention do with them, and that a subject who
/// is no worker finds nothing. The context never connects: it stops where it would open its connection and says under which tenant (<see cref="TenantProbe"/>).
/// What they read in SQL Server, under the row-level security and the legal holds, is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Scheduling.cs</c> and
/// <c>SchedulingRetentionTests.cs</c>.
/// </summary>
public sealed class SchedulingHandlersTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a002"));

    private static readonly TenantId OtherTenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000b002"));

    // The pseudonymous rows of the record of the workday that the dissociation of 06 §8 keeps as they are (§2): nothing of them identifies the person.
    private static readonly string[] KeptAsTheyAre = ["sched.ScheduleAssignment", "sched.HybridPattern"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Pairs => [.. Handlers(Context()).Select(static handler => Pair(handler))];

    [Fact]
    public void D56_scheduling_has_one_handler_per_pair_of_the_inventory_each_rectified_by_an_audited_edit()
    {
        using var context = Context();
        var handlers = Handlers(context);

        handlers.Select(static handler => Pair(handler)).ShouldBe(
            ["TimeRecord sched.ScheduleAssignment", "TimeRecord sched.HybridPattern", "TimeRecord sched.WorkModeAssignment", "TimeRecord sched.ShiftOverride"],
            ignoreOrder: true);
        handlers.Select(static handler => Pair(handler)).Distinct().Count().ShouldBe(4);
        handlers.ShouldAllBe(static handler => handler.Rectification == PersonalDataRectification.ByAuditedEdit, "08 §4.10: the schedules by HR, with audit");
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
    public async Task PRV_018_a_subject_who_is_no_worker_has_nothing_in_sched_and_nothing_is_read(string pair)
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        var handler = Handler(context, pair);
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
        var handler = Handler(context, pair);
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
    }

    [Fact]
    public async Task PRV_020_the_record_of_the_workday_is_kept_by_law_so_its_suppression_does_not_apply_says_why_and_asks_no_hold()
    {
        using var context = Context();
        foreach (var handler in Handlers(context))
        {
            var holds = new Holds();
            var result = await handler.SuppressAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token);

            (result.Applies, result.NotApplicableGround, result.Outcomes.Count, holds.Asked)
                .ShouldBe((false, PersonalDataGround.LegalObligation, 0, 0), Pair(handler));
        }
    }

    [Fact]
    public async Task SUPUESTO_the_measures_of_the_privileged_path_and_of_BLK_F2_001_fail_closed_and_a_pseudonymous_row_dissociates_as_it_is()
    {
        using var context = Context();
        foreach (var handler in Handlers(context))
        {
            var pair = Pair(handler);
            foreach (var selection in Selections())
            {
                foreach (var measure in Enum.GetValues<RetentionMeasure>())
                {
                    var holds = new Holds();
                    Task<PersonalDataResult> Expire() => handler.ExpireAsync(Retention(measure, selection, holds), Token);
                    if (measure == RetentionMeasure.Dissociate && KeptAsTheyAre.Contains(handler.Store.Name))
                    {
                        (await Expire()).Outcomes.ShouldBeEmpty($"{pair}: 06 §8 keeps the pseudonymous row");
                    }
                    else
                    {
                        var failure = await Should.ThrowAsync<InvalidOperationException>(Expire, $"{pair} {measure}");
                        failure.Message.ShouldContain(measure switch
                        {
                            RetentionMeasure.Block => "BLK-F2-001",
                            RetentionMeasure.Dissociate => "33g-1",
                            _ => "does not apply",
                        });
                    }

                    holds.Asked.ShouldBe(0, $"{pair} {measure}: nothing is erased, so no hold is asked");
                }
            }
        }
    }

    private static IEnumerable<RetentionSelection> Selections() =>
    [
        new RetentionSelection.OfSubjects(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()))),
        new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 9, 1, 0, 0)),
    ];

    private static string Pair(IPersonalDataHandler handler) => $"{handler.Category} {handler.Store.Name}";

    private static IPersonalDataHandler Handler(SchedulingDbContext context, string pair) => Handlers(context).Single(handler => Pair(handler) == pair);

    private static List<IPersonalDataHandler> Handlers(SchedulingDbContext context) =>
    [
        new ScheduleAssignmentHandler(context),
        new HybridPatternHandler(context),
        new WorkModeAssignmentHandler(context),
        new ShiftOverrideHandler(context),
    ];

    private static PersonalDataContext Personal(PersonalDataSubject subject, ILegalHoldFilter holds) => new(Tenant, Guid.CreateVersion7(), subject, false, holds);

    private static RetentionContext Retention(RetentionMeasure measure, RetentionSelection selection, ILegalHoldFilter holds) =>
        new(Tenant, Guid.CreateVersion7(), measure, selection, false, holds);

    private static SchedulingDbContext Context(TenantProbe? probe = null) => new(
        new DbContextOptionsBuilder<SchedulingDbContext>().UseSqlServer("Server=unreachable.invalid;Connect Timeout=1").AddInterceptors(probe ?? new TenantProbe()).Options,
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
