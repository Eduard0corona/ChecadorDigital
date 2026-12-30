using System.Data.Common;
using Jornada.Application;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Persistence;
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
/// The stores of time against the contract of BLK-F1-033 (parts 33i-1b-1, 33i-1b-2 and 33g-1e), in what is decided before any row is read: the thirteen pairs
/// category–store of the inventory, how each is rectified, what a block, a suppression and each measure of retention do with them, that a subject who is no
/// worker finds nothing and that a worker is read under the tenant of the request. The context never connects: it stops where it would open its connection and says under
/// which tenant (<see cref="TenantProbe"/>). What they read in SQL Server, under the row-level security and the legal holds, is in
/// <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.TimeTracking.cs</c>.
/// </summary>
public sealed class TimeTrackingHandlersTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a004"));

    private static readonly TenantId OtherTenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000b004"));

    // The rows of the chain of the worker (06 §5.1 AppendOnly, 06 §5.3), the corrections whose content it holds (ContentImmutable) and the append-only
    // outcomes of the operations of the port of the objection that follow them (06 §8, PunchCorrection*; part 28f-2a-3): no measure of retention changes
    // them.
    private static readonly string[] Chained =
    [
        "TimeRecord time.Punch", "TimeRecord time.PunchAttempt", "TimeRecord time.PunchAnnotation", "TimeRecord time.PunchStatusChange",
        "TimeRecord time.PunchCorrection", "TimeRecord time.PunchCorrectionEvent", "TimeRecord time.PunchCorrectionOperationOutcome",
    ];

    // Only the retention role suppresses or deletes them (06 §5.1 Suppressible, and the deletion of the signals of 06 ENT-RiskSignal): the privileged path.
    private static readonly string[] Privileged = ["TimeRecord time.EmployeePunchState", "TimeRecord time.PunchNote", "RiskSignals time.RiskSignal"];

    private const string Signals = "RiskSignals time.RiskSignal";

    // Location and Network (part 33g-1e): they erase only through a signed procedure of retention, inside the transaction of the operation.
    private static readonly string[] Signed = ["Location time.PunchLocation", "Network time.PunchNetwork", "Network time.RejectedSubmission"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Pairs => [.. Handlers(Context()).Select(static handler => Pair(handler))];

    [Fact]
    public void D56_time_has_one_handler_per_pair_of_the_inventory_the_record_rectified_by_an_event_of_correction_and_a_signal_not_at_all()
    {
        using var context = Context();
        var handlers = Handlers(context);

        handlers.Select(static handler => Pair(handler)).ShouldBe(
            [.. Chained, "TimeRecord time.EmployeePunchState", "TimeRecord time.PunchView", "TimeRecord time.PunchNote", Signals, .. Signed],
            ignoreOrder: true);
        handlers.Where(static handler => handler.Category == DataCategory.TimeRecord).ShouldAllBe(
            static handler => handler.Rectification == PersonalDataRectification.ByCorrectionEvent,
            "08 §4.10: the record only by an event of correction that the worker accepts or rejects; the original is never touched (PRV-019)");
        Handler(context, Signals).Rectification.ShouldBe(
            PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum), "a datum the system captured; the punch is annotated (D30)");
        Handler(context, "Location time.PunchLocation").Rectification.ShouldBe(PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum));
        Handler(context, "Network time.PunchNetwork").Rectification.ShouldBe(PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum));
        Handler(context, "Network time.RejectedSubmission").Rectification.ShouldBe(PersonalDataRectification.NotApplicable(PersonalDataGround.SecurityAndIntegrity));
    }

    [Fact]
    public async Task D28_the_suppression_of_a_location_or_a_network_goes_only_through_its_signed_procedure_and_asks_no_hold_outside_the_operation()
    {
        // 08 §4.10: "Procede salvo disputa o legal hold". The procedure selects first, inside the transaction of the operation; outside it nothing is read
        // and no hold is asked (the hold is asked per worker of what the procedure gives, D28). A subject who is no worker has nothing of them.
        var probe = new TenantProbe();
        using var context = Context(probe);
        foreach (var pair in new[] { "Location time.PunchLocation", "Network time.PunchNetwork" })
        {
            var handler = Handler(context, pair);
            var holds = new Holds();
            (await Should.ThrowAsync<InvalidOperationException>(
                    () => handler.SuppressAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token)))
                .Message.ShouldContain("inside the transaction of a command", Case.Sensitive, pair);
            var nobody = await handler.SuppressAsync(Personal(PersonalDataSubject.Of(UserId.From(Guid.CreateVersion7())), holds), Token);
            (nobody.Applies, nobody.Outcomes.Count, holds.Asked).ShouldBe((true, 0, 0), pair);
        }

        var rejected = new Holds();
        var result = await Handler(context, "Network time.RejectedSubmission")
            .SuppressAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), rejected), Token);
        (result.Applies, result.NotApplicableGround, result.Outcomes.Count, rejected.Asked)
            .ShouldBe((false, PersonalDataGround.SecurityAndIntegrity, 0, 0), "SUPUESTO of part 33g-1e: a log of security until its year of R-IP");
        probe.Seen.ShouldBeEmpty("nothing of them is read through the context of the module");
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
        foreach (var handler in Handlers(context).Where(static handler => handler.Category == DataCategory.TimeRecord))
        {
            var holds = new Holds();
            var result = await handler.SuppressAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token);

            (result.Applies, result.NotApplicableGround, result.Outcomes.Count, holds.Asked, probe.Seen.Count)
                .ShouldBe((false, PersonalDataGround.LegalObligation, 0, 0, 0), Pair(handler));
        }
    }

    [Fact]
    public async Task SUPUESTO_the_suppression_of_a_risk_signal_has_no_row_in_the_matrix_and_fails_closed_until_the_privileged_path_asking_no_hold()
    {
        // 08 §4.10 has no row for RiskSignals and only the retention role deletes a signal (06 ENT-RiskSignal): nothing is erased, nothing is read.
        var probe = new TenantProbe();
        using var context = Context(probe);
        var holds = new Holds();

        var refused = await Should.ThrowAsync<InvalidOperationException>(
            () => Handler(context, Signals).SuppressAsync(Personal(PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), holds), Token));

        refused.Message.ShouldContain("part 33g-1, PR #48");
        refused.Message.ShouldContain("time.RiskSignal");
        (holds.Asked, probe.Seen.Count).ShouldBe((0, 0));
    }

    [Fact]
    public async Task SUPUESTO_no_measure_of_retention_changes_the_chain_or_a_correction_the_view_keeps_its_rows_and_the_rest_waits_for_the_privileged_path()
    {
        // The rows of the chain and the corrections: the dissociation does not apply (the pseudonymous header stays with its hash, 08 §4.4), with its ground.
        // The view: it keeps its pseudonymous rows (06 §8, R-LAB), touching nothing. The state of the sequence and the notes: only the retention role
        // suppresses them (06 §5.1, Suppressible), so the dissociation fails closed until 33g-1. For all of TimeRecord: the block by term is of BLK-F2-001,
        // and R-LAB never deletes. A risk signal: its deletion and its dissociation (06 ENT-RiskSignal and 08 §4.4) both wait for the privileged path.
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
                    if (Signed.Contains(pair))
                    {
                        // R-GEO and R-IP: a run by age fails closed before calling anything, until the database has the retention policy in force
                        // (BLK-F2-001; correction of review 1); by people, a block or a dissociation, nothing is erased (06 §8 deletes these rows whole, D34).
                        var expected = (measure, selection) switch
                        {
                            (RetentionMeasure.Delete, RetentionSelection.RecordedBefore) => "verifiable retention policy",
                            (RetentionMeasure.Delete, _) => "fixed term",
                            (RetentionMeasure.Block, _) => "BLK-F2-001",
                            _ => "deletes",
                        };
                        (await Should.ThrowAsync<InvalidOperationException>(Expire, $"{pair} {measure}")).Message.ShouldContain(expected);
                    }
                    else if (measure == RetentionMeasure.Dissociate && Chained.Contains(pair))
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
                            _ when pair == Signals => "part 33g-1, PR #48",
                            _ => "never deletes",
                        };
                        if (measure == RetentionMeasure.Dissociate)
                        {
                            Privileged.ShouldContain(pair, "only the stores that the retention role suppresses or deletes wait for 33g-1");
                        }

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
        new EmployeePunchStateHandler(context), new PunchViewHandler(context), new PunchCorrectionHandler(context), new PunchCorrectionEventHandler(context),
        new PunchCorrectionOperationOutcomeHandler(context), new PunchNoteHandler(context), new RiskSignalHandler(context),
        new PunchLocationHandler(context, new RefusingEncryptor(), Suppression()), new PunchNetworkHandler(context, Suppression()),
        new RejectedSubmissionHandler(context),
    ];

    // Outside a command: the procedure is never reached (RetentionProcedureReader refuses before opening a connection).
    private static SignedPunchSuppressionReader Suppression() => new(new UnitOfWorkConnection(static () => "Server=unreachable.invalid;Connect Timeout=1"));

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

    /// <summary>No coordinates are decrypted here: no read reaches a row.</summary>
    private sealed class RefusingEncryptor : IFieldEncryptor
    {
        public Task<byte[]> EncryptAsync(EncryptedColumn column, Guid rowId, string value, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Nothing is encrypted in these tests.");

        public Task<string> DecryptAsync(EncryptedColumn column, Guid rowId, byte[] value, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Nothing is decrypted in these tests.");

        public Task<byte[]> BlindIndexAsync(EncryptedColumn indexColumn, string normalizedValue, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Nothing is indexed in these tests.");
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
