using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// What the generation of an export decides without the database (BLK-F1-029 part 29g-3): the shape of its cut, the names of its event and the instants
/// it writes.
/// </summary>
public sealed class ExportGenerationsTests
{
    private static readonly Instant TakenAt = Instant.FromUtc(2027, 7, 15, 18, 0, 5) + Duration.FromTicks(1_234_567);

    [Fact]
    public void The_cut_names_the_head_of_each_chain_by_worker_in_order_and_reads_back_as_the_cut_of_the_export()
    {
        var first = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-000000000001"));
        var second = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a2"));
        var chains = new Dictionary<EmployeeId, ChainCut>
        {
            [second] = new(7, new byte[] { 0xfb, 0xff, 0x00 }),
            [first] = new(42, new byte[] { 0x01, 0x02, 0x03, 0x04 }),
        };

        var json = ExportCutoffs.Json(TakenAt, chains);

        json.ShouldBe(
            """{"basis":"ChainHeadSeq","takenAt":"2027-07-15T18:00:05.123Z","chains":[""" +
            """{"employeeId":"0199c000-0000-7000-8000-000000000001","seq":42,"entryHash":"AQIDBA"},""" +
            """{"employeeId":"0199c000-0000-7000-8000-0000000000a2","seq":7,"entryHash":"-_8A"}]}""",
            "ordered by the id of the worker, the instant to the millisecond and the hash in base64url without padding (05 §7.3)");
        var cut = ExportReads.Cutoff(json).ShouldNotBeNull("the reads of part 29e-2 show the cut the generation writes");
        cut.Basis.ShouldBe(ExportCutoffs.Basis);
        cut.TakenAt.ShouldBe("2027-07-15T18:00:05.123Z");
    }

    [Fact]
    public void An_export_of_workers_without_a_chain_still_says_when_it_was_cut()
    {
        ExportCutoffs.Json(TakenAt, new Dictionary<EmployeeId, ChainCut>())
            .ShouldBe("""{"basis":"ChainHeadSeq","takenAt":"2027-07-15T18:00:05.123Z","chains":[]}""");
    }

    [Fact]
    public void Every_kind_of_an_export_is_a_kind_of_its_event_and_an_outcome_is_the_status_it_ends_in()
    {
        Enum.GetNames<ExportJobKind>().ShouldBe(Enum.GetNames<ExportKind>(), "the event names the kind of the row (07 §5.2), so the two lists are the same");
        Enum.GetNames<ExportJobOutcome>().ShouldBe([nameof(ExportJobStatus.Completed), nameof(ExportJobStatus.Failed)]);
        foreach (var kind in Enum.GetValues<ExportKind>())
        {
            var job = new Persistence.ExportJob { Id = Guid.CreateVersion7(), Kind = kind.ToString() };
            ExportGenerations.Ended(job, ExportJobOutcome.Completed)
                .ShouldBe(new ExportCompletedV1(job.Id, Enum.Parse<ExportJobKind>(kind.ToString()), ExportJobOutcome.Completed));
        }
    }

    [Fact]
    public void An_instant_is_written_to_the_millisecond_as_utc()
    {
        var utc = ExportGenerations.Utc(TakenAt);

        utc.ShouldBe(new DateTime(2027, 7, 15, 18, 0, 5, 123, DateTimeKind.Utc), "datetime2(3) keeps milliseconds, so the row says what the event said");
        utc.Kind.ShouldBe(DateTimeKind.Utc);
    }

    [Fact]
    public void A_generation_owns_its_export_only_while_it_runs_in_the_row_version_it_took()
    {
        byte[] taken = [0, 0, 0, 0, 0, 0, 0, 9];
        var job = new Persistence.ExportJob { Status = nameof(ExportJobStatus.Running), RowVersion = [0, 0, 0, 0, 0, 0, 0, 9] };

        ExportGenerations.IsRunningIn(job, taken).ShouldBeTrue();
        ExportGenerations.IsRunningIn(job, [0, 0, 0, 0, 0, 0, 0, 10]).ShouldBeFalse("another worker took it back");
        job.Status = nameof(ExportJobStatus.Cancelled);
        ExportGenerations.IsRunningIn(job, taken).ShouldBeFalse("it is no longer running");
        ExportGenerations.NotTheirs().Code.ShouldBe(ExportErrors.InvalidStateTransition);
    }
}
