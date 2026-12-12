using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Anchors;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The weekly rotation of <c>VerifyIntegrityJob</c> (05 §5.7, "muestra rotatoria de 1/7 de los trabajadores con recálculo completo"; BLK-F1-015 part 15e-2):
/// the run of a day verifies again the anchors <c>Ok</c> of the days of its slot and recomputes from the genesis the chain of every worker of its slot, so a
/// change made after a day was verified is caught within a week.
/// </summary>
public sealed partial class VerifyIntegrityJobTests
{
    private static readonly int[] SevenSlots = [0, 1, 2, 3, 4, 5, 6];

    [Fact]
    public void Every_day_and_every_worker_has_one_of_seven_slots_and_keeps_it()
    {
        Enumerable.Range(0, 7).Select(static days => VerifyIntegrityJob.Slot(Day.AddDays(days))).Order().ToArray().ShouldBe(SevenSlots);
        VerifyIntegrityJob.Slot(Day.AddDays(7)).ShouldBe(VerifyIntegrityJob.Slot(Day), "a day comes back to its slot a week later");

        Enumerable.Range(0, 7)
            .Select(static last => VerifyIntegrityJob.Bucket(Guid.Parse($"0199d000-0000-7000-8000-00000000001{last}")))
            .Order()
            .ToArray()
            .ShouldBe(SevenSlots, "seven consecutive values of the last 64 bits fill the seven slots");
        VerifyIntegrityJob.Bucket(Guid.Parse("ffffffff-ffff-7fff-8000-000000000001")).ShouldBe(
            VerifyIntegrityJob.Bucket(WorkerOne.Value), "only the last 64 bits, in the order of RFC 9562, choose the slot");
        (VerifyIntegrityJob.Bucket(WorkerOne.Value), VerifyIntegrityJob.Bucket(WorkerTwo.Value), VerifyIntegrityJob.Bucket(WorkerThree.Value)).ShouldBe((2, 3, 4));
    }

    [Fact]
    [Trait("TST", "TST-042")]
    [Trait("SEC", "SEC-007")]
    public async Task A_verified_day_is_verified_again_in_its_slot_and_an_entry_inserted_after_its_verification_makes_it_Mismatch()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);
        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);

        // A valid entry recorded in the day already verified Ok.
        world.Clock.Now = At(Day, 12, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockOut");

        // The run of the 16th is in another slot than the day and than the worker, so the day stays Ok.
        VerifyIntegrityJob.Slot(Day.AddDays(2)).ShouldNotBeOneOf(VerifyIntegrityJob.Slot(Day), VerifyIntegrityJob.Bucket(WorkerTwo.Value));
        world.Clock.Now = At(Day.AddDays(2), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA, chainPageSize: 1)).ShouldBe(0);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Ok)]);

        // A week after the day, its slot again: the ledger no longer gives the anchored root of the first employer.
        world.Clock.Now = At(Day.AddDays(7), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA, chainPageSize: 1)).ShouldBe(1);
        var row = (await IndexAsync(world, TestDatabase.TenantA)).Anchors.ShouldHaveSingleItem();
        (row.VerificationStatus, row.VerifiedAtUtc).ShouldBe((AnchorVerificationStatuses.Mismatch, (DateTime?)new DateTime(2027, 1, 21, 1, 0, 0, DateTimeKind.Utc)));
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe([Event(4, Day, WorkerTwo, 2)], "its chain, recomputed in the same run, is valid");

        var logs = world.Logs.Snapshot();
        logs.ShouldContain(
            static log => log.Level == LogLevel.Critical && log.Message.Contains("2027-01-14", StringComparison.Ordinal) && log.Message.Contains("LedgerRoot", StringComparison.Ordinal),
            "the alert P1 (RNF-026)");
        logs.ShouldContain(
            static log => log.Level == LogLevel.Information && log.Message.Contains("slot 3 verified again 1 anchored days and 1 chains", StringComparison.Ordinal),
            "the day of the 14th and the chain of the second worker");
    }

    [Fact]
    [Trait("TST", "TST-041")]
    [Trait("SEC", "SEC-006")]
    public async Task The_chain_of_a_worker_is_recomputed_from_its_genesis_in_its_slot_and_an_entry_changed_after_its_day_was_verified_makes_the_day_Mismatch()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);

        // The same worker id in tenant B, in the same slot: the run of tenant A never reads that chain (RLS and the filter of EF, invariant 1). Read with
        // the genesis of tenant A, it would not verify.
        await AppendAsync(world, TestDatabase.TenantB, WorkerOne, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);
        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);

        // After the verification, the owner of the database changes the body of the exit of the first worker; its EntryHash, and so the leaves, still hold.
        await ExecuteAsOwnerAsync(world, $"""
            DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
            UPDATE integ.LedgerEntry
            SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"ClockOut"', '"ClockOff"') AS varbinary(4000))
            WHERE TenantId = @tenant AND EmployeeId = '{WorkerOne.Value}' AND Seq = 2;
            ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
            """);

        world.Clock.Now = At(Day.AddDays(2), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA, chainPageSize: 1)).ShouldBe(0, "neither the worker nor the day is in the slot of the 16th");

        var run = SlotOf(WorkerOne);
        world.Clock.Now = At(run, 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA, chainPageSize: 1)).ShouldBe(1);
        var row = (await IndexAsync(world, TestDatabase.TenantA)).Anchors.ShouldHaveSingleItem();
        (row.VerificationStatus, row.VerifiedAtUtc).ShouldBe((AnchorVerificationStatuses.Mismatch, (DateTime?)run.ToDateTime(new TimeOnly(1, 0), DateTimeKind.Utc)));
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe([Event(1, Day, WorkerOne, 2)], "found on the second page of the chain");
        (await EventsAsync(world, TestDatabase.TenantB, Mismatches)).ShouldBeEmpty();

        var logs = world.Logs.Snapshot();
        logs.ShouldContain(
            static log => log.Level == LogLevel.Critical && log.Message.Contains("2027-01-14", StringComparison.Ordinal) && log.Message.Contains("Chain", StringComparison.Ordinal),
            "the alert P1 (RNF-026)");
        logs.ShouldContain(
            static log => log.Level == LogLevel.Information && log.Message.Contains("slot 2 verified again 0 anchored days and 1 chains", StringComparison.Ordinal),
            "only the chain of the worker in tenant A");
        logs.ShouldNotContain(static log => log.Message.Contains("0199d000", StringComparison.Ordinal), "no worker in the logs (05 §13.5)");

        // The next week the same chain is recomputed again, but the day is already Mismatch: nothing is published twice.
        world.Clock.Now = At(run.AddDays(7), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(0);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).Count.ShouldBe(1);
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task An_entry_removed_from_the_end_of_a_chain_is_caught_by_the_head_of_the_chain()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);
        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        await VerifyAsync(world, TestDatabase.TenantA);

        await ExecuteAsOwnerAsync(world, $"""
            DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
            DELETE FROM integ.LedgerEntry WHERE TenantId = @tenant AND EmployeeId = '{WorkerOne.Value}' AND Seq = 2;
            ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
            """);

        world.Clock.Now = At(SlotOf(WorkerOne), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Mismatch)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe(
            [Event(1, Day, WorkerOne, 2)], "integ.ChainHead still says 2, on the day of its last entry");
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task A_broken_entry_of_a_day_not_anchored_yet_is_only_the_alert()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);
        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        await VerifyAsync(world, TestDatabase.TenantA);

        // An entry of the 15th, a day that is never anchored in this test, changed by the owner of the database.
        world.Clock.Now = At(Day.AddDays(1), 8, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        await ExecuteAsOwnerAsync(world, $"""
            DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
            UPDATE integ.LedgerEntry
            SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"ClockIn"', '"ClockIX"') AS varbinary(4000))
            WHERE TenantId = @tenant AND EmployeeId = '{WorkerOne.Value}' AND Seq = 3;
            ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
            """);

        world.Clock.Now = At(SlotOf(WorkerOne), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(0, "there is no row of the 15th to mark");
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Ok)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBeEmpty();
        world.Logs.Snapshot().ShouldContain(
            static log => log.Level == LogLevel.Critical
                && log.Message.Contains("2027-01-15", StringComparison.Ordinal)
                && log.Message.Contains("Chain", StringComparison.Ordinal)
                && log.Message.Contains("not verified yet", StringComparison.Ordinal),
            "the alert P1 all the same (RNF-026)");
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task A_broken_entry_of_a_day_anchored_but_still_Pending_is_only_the_alert()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);
        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        await VerifyAsync(world, TestDatabase.TenantA);

        // An entry of the 15th, changed by the owner of the database; the 15th is anchored, and the daily part is behind and does not verify it.
        world.Clock.Now = At(Day.AddDays(1), 8, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        await ExecuteAsOwnerAsync(world, $"""
            DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
            UPDATE integ.LedgerEntry
            SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"ClockIn"', '"ClockIX"') AS varbinary(4000))
            WHERE TenantId = @tenant AND EmployeeId = '{WorkerOne.Value}' AND Seq = 3;
            ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
            """);
        world.Clock.Now = At(Day.AddDays(2), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);

        world.Clock.Now = At(SlotOf(WorkerOne), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA, maxDaysPerRun: 0)).ShouldBe(0, "the row of the 15th is Pending, not Ok");
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe(
            [(Day, AnchorVerificationStatuses.Ok), (Day.AddDays(1), AnchorVerificationStatuses.Pending)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBeEmpty();
        world.Logs.Snapshot().ShouldContain(
            static log => log.Level == LogLevel.Critical
                && log.Message.Contains("2027-01-15", StringComparison.Ordinal)
                && log.Message.Contains("Chain", StringComparison.Ordinal)
                && log.Message.Contains("not verified yet", StringComparison.Ordinal),
            "the alert P1 all the same (RNF-026)");
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task A_punch_chained_after_the_rotation_read_the_heads_is_left_for_a_later_run()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);
        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        await VerifyAsync(world, TestDatabase.TenantA);

        // A punch of the first worker chained while the run of its slot goes: the run read the heads before it committed, so it sees the head of the 14th
        // and one entry after it. The head is put back as the run read it.
        var run = SlotOf(WorkerOne);
        world.Clock.Now = At(run, 1, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        await ExecuteAsOwnerAsync(world, $"""
            UPDATE head SET LastSeq = entry.Seq, LastEntryHash = entry.EntryHash, UpdatedAtUtc = entry.RecordedAtUtc
            FROM integ.ChainHead AS head
            JOIN integ.LedgerEntry AS entry ON entry.TenantId = head.TenantId AND entry.EmployeeId = head.EmployeeId AND entry.Seq = 2
            WHERE head.TenantId = @tenant AND head.EmployeeId = '{WorkerOne.Value}';
            """);

        (await VerifyAsync(world, TestDatabase.TenantA, chainPageSize: 1)).ShouldBe(0, "the chain up to the head it read is whole");
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Ok)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBeEmpty();
        world.Logs.Snapshot().ShouldNotContain(static log => log.Level == LogLevel.Critical, "no false alert P1");

        // The head as the append left it: a week later the punch is in the chain the run verifies.
        await ExecuteAsOwnerAsync(world, $"""
            UPDATE head SET LastSeq = entry.Seq, LastEntryHash = entry.EntryHash, UpdatedAtUtc = entry.RecordedAtUtc
            FROM integ.ChainHead AS head
            JOIN integ.LedgerEntry AS entry ON entry.TenantId = head.TenantId AND entry.EmployeeId = head.EmployeeId AND entry.Seq = 3
            WHERE head.TenantId = @tenant AND head.EmployeeId = '{WorkerOne.Value}';
            """);
        world.Clock.Now = At(run.AddDays(7), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA, chainPageSize: 1)).ShouldBe(0);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBeEmpty();
        world.Logs.Snapshot().ShouldNotContain(static log => log.Level == LogLevel.Critical);
    }

    [Fact]
    [Trait("SEC", "SEC-009")]
    public async Task Two_rotations_of_the_same_tenant_at_once_mark_the_verified_day_once_and_publish_its_finding_once()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);
        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        await ExecuteAsOwnerAsync(world, $"""
            DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
            UPDATE integ.LedgerEntry
            SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"ClockOut"', '"ClockOff"') AS varbinary(4000))
            WHERE TenantId = @tenant AND EmployeeId = '{WorkerOne.Value}' AND Seq = 2;
            ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
            """);

        // Both rotations read the day as Ok and find the broken entry before either opens its transaction (a retry of Hangfire while the first run is
        // alive, or the fan-out queued twice): the second loses the conditional update from Ok.
        world.Clock.Now = At(SlotOf(WorkerOne), 1, 0);
        var barrier = new Barrier(2);
        var runs = await Task.WhenAll(
            Task.Run(() => VerifyAsync(world, TestDatabase.TenantA, unitOfWork: inner => new BarrierUnitOfWork(inner, barrier))),
            Task.Run(() => VerifyAsync(world, TestDatabase.TenantA, unitOfWork: inner => new BarrierUnitOfWork(inner, barrier))));

        runs.Order().ToArray().ShouldBe([0, 1], "the run that lost the conditional update marked nothing");
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Mismatch)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe([Event(1, Day, WorkerOne, 2)], "the transaction that lost published nothing");
    }

    // The first run after the day anchored in the tests (the 15th) whose slot is the one of the worker.
    private static DateOnly SlotOf(EmployeeId employee) =>
        Enumerable.Range(2, VerifyIntegrityJob.RotationDays).Select(Day.AddDays).First(day => VerifyIntegrityJob.Slot(day) == VerifyIntegrityJob.Bucket(employee.Value));

    // Runs a batch as the owner of the database in the session of tenant A (a DBA in an emergency, TST-041).
    private static async Task ExecuteAsOwnerAsync(AnchorWorld world, string batch)
    {
        await using var connection = await world.Database.OpenAsync(TestDatabase.TenantA);
        await AppendOnlyTests.ExecuteAsync(connection, batch);
    }
}
