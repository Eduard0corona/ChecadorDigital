using System.Data.Common;
using Jornada.Application;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Retention;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NodaTime;

namespace Jornada.Modules.Attendance.Tests.Retention;

/// <summary>
/// The stores of <c>att</c> against the contract of BLK-F1-033 (part 33i-1d-1; the weekly summary, BLK-F1-028 part 28c), in what is decided before any row
/// is read: the nine pairs category–store of the inventory (the events of a case and their notes since part 28f-1b-1, its operations and links since part 28f-2a-2), how each is rectified, what a block, a suppression and each measure of retention do with them,
/// that a subject who is no worker finds nothing and that a worker is read under the tenant of the request. The context never connects: it stops where it would open its connection and says under
/// which tenant (<see cref="TenantProbe"/>). What they read in SQL Server, under the row-level security and the legal holds, is in
/// <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Attendance.cs</c>.
/// </summary>
public sealed class AttendanceHandlersTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a003"));

    private static readonly TenantId OtherTenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000b003"));

    // The version of the weekly summary and its answer: their hash is in the chain of the worker (TimesheetAcknowledged), so their dissociation does not
    // apply (08 §4.4, "se conserva el encabezado seudónimo con su hash").
    private static readonly string[] Chained = ["TimeRecord att.Timesheet", "TimeRecord att.TimesheetAcknowledgement"];

    // The note of att (part 28f-1b-1): its text is erased with the dissociation of the worker, through the privileged path (part 33g-1, PR #48), which asks
    // IsHeld() before erasing (D28); until then the dissociation fails closed.
    private const string Suppressible = "TimeRecord att.AttendanceNote";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Pairs => [.. Handlers(Context()).Select(static handler => Pair(handler))];

    [Fact]
    public void D56_attendance_has_one_handler_per_pair_of_the_inventory_each_rectified_by_an_event_of_correction()
    {
        using var context = Context();
        var handlers = Handlers(context);

        handlers.Select(static handler => Pair(handler)).ShouldBe(
            [
                "TimeRecord att.WorkdayRecord", "TimeRecord att.MissingPunch",
                "TimeRecord att.Timesheet", "TimeRecord att.TimesheetAcknowledgement", "TimeRecord att.TimesheetObjectionCase",
                "TimeRecord att.AttendanceEvent", "TimeRecord att.AttendanceNote",
                "TimeRecord att.TimesheetObjectionCaseOperation", "TimeRecord att.TimesheetObjectionCaseLink",
            ],
            ignoreOrder: true);
        handlers.ShouldAllBe(
            static handler => handler.Rectification == PersonalDataRectification.ByCorrectionEvent,
            "08 §4.10: the record, its weekly summaries and their objections only by an event of correction; what derives from it is recalculated, and a " +
            "summary is never rewritten: a new version is issued");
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
    public async Task PRV_018_a_subject_who_is_no_worker_has_nothing_in_att_and_nothing_is_read(string pair)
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
    public async Task PRV_020_what_derives_from_the_record_of_the_workday_follows_it_so_its_suppression_does_not_apply_says_why_and_asks_no_hold()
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
    public async Task SUPUESTO_the_dissociation_keeps_the_pseudonymous_rows_the_block_by_term_waits_for_BLK_F2_001_and_nothing_is_deleted()
    {
        // The projections, the case of an objection, its events, operations and links keep their pseudonymous rows (06 §8, R-LAB), touching nothing; the text of a note waits
        // for the privileged path (part 33g-1) and fails closed. A version of the summary and its answer
        // are in the chain of the worker: their dissociation does not apply, with its ground (part 28c). For all: the block by term is of BLK-F2-001, and
        // R-LAB never deletes.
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
                    if (measure == RetentionMeasure.Dissociate && pair == Suppressible)
                    {
                        (await Should.ThrowAsync<InvalidOperationException>(Expire, pair)).Message.ShouldContain("33g-1", Case.Sensitive, "its text waits for PR #48");
                    }
                    else if (measure == RetentionMeasure.Dissociate && Chained.Contains(pair))
                    {
                        var result = await Expire();
                        (result.Applies, result.NotApplicableGround, result.Outcomes.Count)
                            .ShouldBe((false, PersonalDataGround.SecurityAndIntegrity, 0), $"{pair}: the chain stays verifiable");
                    }
                    else if (measure == RetentionMeasure.Dissociate)
                    {
                        var result = await Expire();
                        (result.Applies, result.NotApplicableGround, result.Outcomes.Count)
                            .ShouldBe((true, null, 0), $"{pair}: 06 §8 (R-LAB) keeps the pseudonymous row");
                    }
                    else
                    {
                        (await Should.ThrowAsync<InvalidOperationException>(Expire, $"{pair} {measure}"))
                            .Message.ShouldContain(measure == RetentionMeasure.Block ? "BLK-F2-001" : "never deletes");
                    }

                    holds.Asked.ShouldBe(0, $"{pair} {measure}: nothing is erased, so no hold is asked");
                }
            }
        }

        probe.Seen.ShouldBeEmpty("no measure of retention reads or writes a row of att");
    }

    private static IEnumerable<RetentionSelection> Selections() =>
    [
        new RetentionSelection.OfSubjects(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()))),
        new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 9, 1, 0, 0)),
    ];

    private static string Pair(IPersonalDataHandler handler) => $"{handler.Category} {handler.Store.Name}";

    private static IPersonalDataHandler Handler(AttendanceDbContext context, string pair) => Handlers(context).Single(handler => Pair(handler) == pair);

    private static List<IPersonalDataHandler> Handlers(AttendanceDbContext context) =>
    [
        new WorkdayRecordHandler(context), new MissingPunchHandler(context),
        new TimesheetHandler(context), new TimesheetAcknowledgementHandler(context), new TimesheetObjectionCaseHandler(context),
        new AttendanceEventHandler(context), new AttendanceNoteHandler(context),
        new TimesheetObjectionCaseOperationHandler(context), new TimesheetObjectionCaseLinkHandler(context),
    ];

    private static PersonalDataContext Personal(PersonalDataSubject subject, ILegalHoldFilter holds) => new(Tenant, Guid.CreateVersion7(), subject, false, holds);

    private static RetentionContext Retention(RetentionMeasure measure, RetentionSelection selection, ILegalHoldFilter holds) =>
        new(Tenant, Guid.CreateVersion7(), measure, selection, false, holds);

    private static AttendanceDbContext Context(TenantProbe? probe = null) => new(
        new DbContextOptionsBuilder<AttendanceDbContext>().UseSqlServer("Server=unreachable.invalid;Connect Timeout=1").AddInterceptors(probe ?? new TenantProbe()).Options,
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
