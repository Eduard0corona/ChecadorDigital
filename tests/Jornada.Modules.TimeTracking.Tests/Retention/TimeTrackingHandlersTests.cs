using System.Data.Common;
using Jornada.Application;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Retention;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Retention;

/// <summary>
/// The stores of the punch against the contract of BLK-F1-033 (part 33i-1b-1), in what is decided before any row is read: the six pairs category–store of
/// the inventory, how each is rectified, what a block, a suppression and each measure of retention do with them, that a subject who is no worker finds
/// nothing and that a worker is read under the tenant of the request. The context never connects: it stops where it would open its connection and says under
/// which tenant (<see cref="TenantProbe"/>). What they read in SQL Server, under the row-level security and the legal holds, is in
/// <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.TimeTracking.cs</c>.
/// </summary>
public sealed class TimeTrackingHandlersTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a004"));

    private static readonly TenantId OtherTenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000b004"));

    // The rows of the chain of the worker (06 §5.1 AppendOnly, 06 §5.3): no measure of retention changes them.
    private static readonly string[] Chained =
        ["TimeRecord time.Punch", "TimeRecord time.PunchAttempt", "TimeRecord time.PunchAnnotation", "TimeRecord time.PunchStatusChange"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Pairs => [.. Handlers(Context()).Select(static handler => Pair(handler))];

    [Fact]
    public void D56_the_punch_has_one_handler_per_pair_of_the_inventory_each_rectified_by_an_event_of_correction()
    {
        using var context = Context();
        var handlers = Handlers(context);

        handlers.Select(static handler => Pair(handler)).ShouldBe(
            [.. Chained, "TimeRecord time.EmployeePunchState", "TimeRecord time.PunchView"],
            ignoreOrder: true);
        handlers.ShouldAllBe(
            static handler => handler.Rectification == PersonalDataRectification.ByCorrectionEvent,
            "08 §4.10: the record only by an event of correction that the worker accepts or rejects; the original is never touched (PRV-019)");
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task SUPUESTO_11_an_ARCO_block_records_only_the_resolution_and_touches_nothing(string pair)
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        var handler = Handler(context, pair);
        var holds = new Holds();

        var result = await handler.BlockAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token);

        (result.Applies, result.Outcomes.Count, holds.Asked, probe.Seen.Count).ShouldBe((true, 0, 0, 0), "the state Blocked comes with the term (BLK-F2-001)");
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task PRV_018_a_subject_who_is_no_worker_has_nothing_in_time_and_nothing_is_read(string pair)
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
    public async Task PRV_020_the_law_keeps_the_record_of_the_workday_so_its_suppression_does_not_apply_says_why_and_asks_no_hold()
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        foreach (var handler in Handlers(context))
        {
            var holds = new Holds();
            var result = await handler.SuppressAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token);

            (result.Applies, result.NotApplicableGround, result.Outcomes.Count, holds.Asked, probe.Seen.Count)
                .ShouldBe((false, PersonalDataGround.LegalObligation, 0, 0, 0), Pair(handler));
        }
    }

    [Fact]
    public async Task SUPUESTO_no_measure_of_retention_changes_the_chain_the_view_keeps_its_rows_and_the_state_of_the_sequence_waits_for_the_privileged_path()
    {
        // The rows of the chain: the dissociation does not apply (the pseudonymous header stays with its hash, 08 §4.4), with its ground. The view: it keeps
        // its pseudonymous rows (06 §8, R-LAB), touching nothing. The state of the sequence: only the retention role deletes it (06 §5.1, Suppressible), so
        // the dissociation fails closed until 33g-1. For all: the block by term is of BLK-F2-001, and R-LAB never deletes.
        var probe = new TenantProbe();
        using var context = Context(probe);
        foreach (var handler in Handlers(context))
        {
            var pair = Pair(handler);
            foreach (var selection in Selections())
            {
                foreach (var measure in Enum.GetValues<RetentionMeasure>())
                {
                    var holds = new Holds();
                    Task<PersonalDataResult> Expire() => handler.ExpireAsync(Retention(measure, selection, holds), Token);
                    if (measure == RetentionMeasure.Dissociate && Chained.Contains(pair))
                    {
                        var result = await Expire();
                        (result.Applies, result.NotApplicableGround, result.Outcomes.Count)
                            .ShouldBe((false, PersonalDataGround.SecurityAndIntegrity, 0), $"{pair}: the chain stays verifiable");
                    }
                    else if (measure == RetentionMeasure.Dissociate && pair == "TimeRecord time.PunchView")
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

        probe.Seen.ShouldBeEmpty("no measure of retention reads or writes a row of time");
    }

    private static IEnumerable<RetentionSelection> Selections() =>
    [
        new RetentionSelection.OfSubjects(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()))),
        new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 9, 1, 0, 0)),
    ];

    private static string Pair(IPersonalDataHandler handler) => $"{handler.Category} {handler.Store.Name}";

    private static IPersonalDataHandler Handler(TimeTrackingDbContext context, string pair) => Handlers(context).Single(handler => Pair(handler) == pair);

    private static List<IPersonalDataHandler> Handlers(TimeTrackingDbContext context) =>
    [
        new PunchHandler(context), new PunchAttemptHandler(context), new PunchAnnotationHandler(context), new PunchStatusChangeHandler(context),
        new EmployeePunchStateHandler(context), new PunchViewHandler(context),
    ];

    private static PersonalDataContext Personal(PersonalDataSubject subject, ILegalHoldFilter holds) => new(Tenant, Guid.CreateVersion7(), subject, false, holds);

    private static RetentionContext Retention(RetentionMeasure measure, RetentionSelection selection, ILegalHoldFilter holds) =>
        new(Tenant, Guid.CreateVersion7(), measure, selection, false, holds);

    private static TimeTrackingDbContext Context(TenantProbe? probe = null) => new(
        new DbContextOptionsBuilder<TimeTrackingDbContext>().UseSqlServer("Server=unreachable.invalid;Connect Timeout=1").AddInterceptors(probe ?? new TenantProbe()).Options,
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
