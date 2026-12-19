using System.Data.Common;
using Jornada.Application;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Notifications.Retention;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Retention;

/// <summary>
/// The notice of an escalated missing punch (<c>notif.MissingPunchEscalationNotice</c>) against the contract of BLK-F1-033 (part 33i-1d-2a), in what is
/// decided before any row is read: its pair category–store of the inventory, how it is rectified, what a block, a suppression and each measure of retention
/// do with it, that a subject who is no worker finds nothing and that a worker is read under the tenant of the request. The context never connects: it stops
/// where it would open its connection and says under which tenant (<see cref="TenantProbe"/>). What it reads in SQL Server, under the row-level security and
/// the legal holds, is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.EscalationNotice.cs</c>.
/// </summary>
public sealed class EscalationNoticeHandlerTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a021"));

    private static readonly TenantId OtherTenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000b021"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void D56_the_notice_is_a_request_or_incident_of_the_worker_rectified_by_correcting_the_record_it_copies()
    {
        using var context = Context();
        var handler = new MissingPunchEscalationNoticeHandler(context);

        (handler.Category, handler.Store).ShouldBe(
            (DataCategory.Requests, PersonalDataStore.Table("notif.MissingPunchEscalationNotice")),
            "06 §8: «Solicitudes e incidencias», R-LAB, not the 90 days of the notifications");
        handler.Rectification.ShouldBe(
            PersonalDataRectification.ByCorrectionEvent, "08 §4.10: by correction of the record of the workday, whose date and type the notice copies; never an edit");
    }

    [Fact]
    public async Task SUPUESTO_11_an_ARCO_block_records_only_the_resolution_and_touches_nothing()
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        var holds = new Holds();

        var result = await new MissingPunchEscalationNoticeHandler(context).BlockAsync(Personal(Worker(), holds), Token);

        (result.Applies, result.Outcomes.Count, holds.Asked, probe.Seen.Count).ShouldBe((true, 0, 0, 0));
    }

    [Fact]
    public async Task PRV_018_a_subject_who_is_no_worker_has_no_notice_and_nothing_is_read()
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        var handler = new MissingPunchEscalationNoticeHandler(context);
        var nobody = PersonalDataSubject.Of(UserId.From(Guid.CreateVersion7()));
        var delivery = new Delivery();

        (await handler.AccessAsync(Personal(nobody, new Holds()), Token)).Outcomes.ShouldBeEmpty();
        (await handler.DeliverAsync(Personal(nobody, new Holds()), delivery, Token)).Outcomes.ShouldBeEmpty();
        delivery.Records.ShouldBeEmpty();
        probe.Seen.ShouldBeEmpty("the titular of a notice is the worker of its missing punch; its recipients are not stored in it");
    }

    [Fact]
    public async Task PRV_018_a_worker_is_read_from_the_store_under_the_tenant_of_the_request()
    {
        // The read of a worker reaches the database (and its row-level security) under the tenant of the request, the scope the handler opens: it is never
        // answered from memory, nor read under the tenant of the flow. With a scope of another tenant open, it refuses before anything is read.
        var probe = new TenantProbe();
        using var context = Context(probe);
        var handler = new MissingPunchEscalationNoticeHandler(context);
        var worker = Worker();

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
    public async Task PRV_020_the_suppression_of_the_notice_does_not_apply_says_why_and_asks_no_hold()
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        var holds = new Holds();

        var result = await new MissingPunchEscalationNoticeHandler(context).SuppressAsync(Personal(Worker(), holds), Token);

        (result.Applies, result.NotApplicableGround, result.Outcomes.Count, holds.Asked, probe.Seen.Count)
            .ShouldBe((false, PersonalDataGround.LegalObligation, 0, 0, 0), "08 §4.10: the cancellation of a request is not admissible, it is blocked");
    }

    [Fact]
    public async Task SUPUESTO_the_dissociation_keeps_the_pseudonymous_notice_the_block_by_term_waits_for_BLK_F2_001_and_nothing_is_deleted()
    {
        var probe = new TenantProbe();
        using var context = Context(probe);
        var handler = new MissingPunchEscalationNoticeHandler(context);
        foreach (var selection in Selections())
        {
            foreach (var measure in Enum.GetValues<RetentionMeasure>())
            {
                var holds = new Holds();
                Task<PersonalDataResult> Expire() => handler.ExpireAsync(Retention(measure, selection, holds), Token);
                if (measure == RetentionMeasure.Dissociate)
                {
                    var result = await Expire();
                    (result.Applies, result.Outcomes.Count).ShouldBe((true, 0), "06 §8 (R-LAB): the notice has no note, its pseudonymous row stays");
                }
                else
                {
                    (await Should.ThrowAsync<InvalidOperationException>(Expire, $"{measure}"))
                        .Message.ShouldContain(measure == RetentionMeasure.Block ? "BLK-F2-001" : "never deletes");
                }

                holds.Asked.ShouldBe(0, $"{measure}: nothing is erased, so no hold is asked");
            }
        }

        probe.Seen.ShouldBeEmpty("no measure of retention reads or writes a notice, so none changes its status or gives it again");
    }

    private static PersonalDataSubject Worker() => PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7()));

    private static IEnumerable<RetentionSelection> Selections() =>
    [
        new RetentionSelection.OfSubjects(Worker()),
        new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 9, 1, 0, 0)),
    ];

    private static PersonalDataContext Personal(PersonalDataSubject subject, ILegalHoldFilter holds) => new(Tenant, Guid.CreateVersion7(), subject, false, holds);

    private static RetentionContext Retention(RetentionMeasure measure, RetentionSelection selection, ILegalHoldFilter holds) =>
        new(Tenant, Guid.CreateVersion7(), measure, selection, false, holds);

    private static NotificationsDbContext Context(TenantProbe? probe = null) => new(
        new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseSqlServer("Server=unreachable.invalid;Connect Timeout=1")
            .AddInterceptors(probe ?? new TenantProbe())
            .Options,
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
