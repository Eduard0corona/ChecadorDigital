using System.Data;
using System.Data.SqlTypes;
using System.Xml.Linq;
using Jornada.Application;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.WorkdayWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The open and escalated occurrences of missing punches that Attendance gives the reconciliation of Notifications through
/// <see cref="IAttendanceQueries"/> (RN-025 "Conciliación", D59; BLK-F1-017 part 17d-3c), over SQL Server with row-level security on: pages in the order
/// <c>(EscalatedAtUtc, OccurrenceId)</c> of SQL Server within a window <c>[from, to)</c> and after a cursor, each occurrence once across pages, only the
/// open and escalated rows with an occurrence and only those of the tenant, read on the filtered index of 06 ENT-MissingPunch; and the state of one
/// occurrence when its notice is revalidated, through the moves, resolutions, reopenings and deletions the recalculation makes.
/// </summary>
public sealed class EscalatedOccurrencesTests(SqlServerFixture sql)
{
    /// <summary>Friday 12 March 2027 04:00Z: 48 h after a missing exit of Wednesday detected at 22:00 in Mexico City.</summary>
    private static readonly Instant Escalation = Instant.FromUtc(2027, 3, 12, 4, 0);

    private static readonly Instant Detection = Escalation - Duration.FromHours(48);

    /// <summary>The order of SQL Server for <c>uniqueidentifier</c> (its last six bytes first), which <see cref="SqlGuid"/> implements.</summary>
    private static readonly Comparer<Guid> SqlOrder = Comparer<Guid>.Create(static (x, y) => new SqlGuid(x).CompareTo(new SqlGuid(y)));

    private static readonly Interval Everything = new(null, null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_025_the_pages_hold_only_the_open_and_escalated_occurrences_by_their_escalation_and_then_their_occurrence_as_sql_server_sorts_it()
    {
        await using var database = await CreateAsync(new WorkdayWorld());

        // Three occurrences escalated at the same instant, whose order in SQL Server (its last group) is not that of .NET (its first group), and whose rows
        // go the other way round in the table; one escalated before them with the greatest occurrence, and one a millisecond after them with the smallest.
        Seeded[] open =
        [
            Open(Occurrence(sql: 3, net: 1), Escalation, row: 1),
            Open(Occurrence(sql: 1, net: 2), Escalation, row: 3),
            Open(Occurrence(sql: 2, net: 3), Escalation, row: 2),
            Open(Occurrence(sql: 9, net: 0), Escalation - Duration.FromHours(1), row: 4),
            Open(Occurrence(sql: 0, net: 9), Escalation + Duration.FromMilliseconds(1), row: 5),
        ];

        // Left out: escalated and resolved either way, open and not escalated yet, and the other tenant's.
        await SeedAsync(database, TestDatabase.TenantA, [
            .. open,
            Open(Occurrence(sql: 4, net: 4), Escalation, row: 6) with { Status = AttendanceVocabulary.ResolvedByPunch },
            Open(Occurrence(sql: 5, net: 5), Escalation, row: 7) with { Status = AttendanceVocabulary.ResolvedByCorrection },
            Open(Occurrence(sql: 6, net: 6), escalated: null, row: 8),
        ]);
        await SeedAsync(database, TestDatabase.TenantB, Open(Occurrence(sql: 7, net: 7), Escalation, row: 9));

        var page = await PageAsync(database, TestDatabase.TenantA, Everything, after: null, EscalatedOccurrencePage.MaxLimit);

        var expected = open.OrderBy(static row => row.EscalatedAt).ThenBy(static row => row.Occurrence!.Value, SqlOrder).ToList();
        expected.Select(static row => row.Occurrence!.Value).ShouldNotBe(
            open.OrderBy(static row => row.EscalatedAt).ThenBy(static row => row.Occurrence!.Value).Select(static row => row.Occurrence!.Value),
            "the ties sort otherwise in .NET: the test tells the two orders apart");
        page.Occurrences.Select(static occurrence => occurrence.OccurrenceId).ShouldBe(expected.Select(static row => row.Occurrence!.Value));
        page.Occurrences.Select(static occurrence => occurrence.OccurrenceId).Take(4).ShouldBe([
            Occurrence(sql: 9, net: 0), Occurrence(sql: 1, net: 2), Occurrence(sql: 2, net: 3), Occurrence(sql: 3, net: 1),
        ]);
        page.Next.ShouldBeNull();

        // The order is the query's, not the index's: with the table read through its clustered index (the rows of the tie the other way round), the same.
        (await ThroughTheTableAsync(database, Everything, after: null, take: 10)).Select(static position => position.OccurrenceId)
            .ShouldBe(expected.Select(static row => row.Occurrence!.Value));

        // What the notice needs, and nothing else: the fields of MissingPunchEscalatedV1 but its recipient, and when it was escalated.
        page.Occurrences[0].ShouldBe(new EscalatedOccurrence(
            Row(4), Occurrence(sql: 9, net: 0), Ana, Wednesday, MissingPunchKind.ClockOut, Detection, Escalation - Duration.FromHours(1)));
    }

    [Fact]
    public async Task RN_025_the_pages_read_every_occurrence_once_across_ties_and_with_rows_written_between_them()
    {
        await using var database = await CreateAsync(new WorkdayWorld());
        var first = Escalation;
        var second = Escalation + Duration.FromMinutes(5);
        var third = Escalation + Duration.FromMinutes(10);

        // Nine occurrences in three ties, whose rows go the other way round in the table; pages of three end inside the second and the third tie.
        Seeded[] seeded =
        [
            Open(Occurrence(sql: 20, net: 2), first, row: 11), Open(Occurrence(sql: 10, net: 1), first, row: 12),
            Open(Occurrence(sql: 70, net: 4), second, row: 13), Open(Occurrence(sql: 40, net: 7), second, row: 16), Open(Occurrence(sql: 60, net: 5), second, row: 14),
            Open(Occurrence(sql: 50, net: 6), second, row: 15),
            Open(Occurrence(sql: 99, net: 0), third, row: 17), Open(Occurrence(sql: 80, net: 9), third, row: 19), Open(Occurrence(sql: 90, net: 8), third, row: 18),
        ];
        await SeedAsync(database, TestDatabase.TenantA, seeded);

        // Between the first and the second page (the cursor is at the first occurrence of the second tie): a row ahead of the cursor in its own tie and
        // one in the last tie are read later; a row behind it in its tie and one in the first tie are not (their EscalatedAtUtc was taken before their
        // commit: the next pass reads them, RN-025); a row ahead that is resolved before it is read is left out.
        var ahead = Open(Occurrence(sql: 45, net: 45), second, row: 21);
        var later = Open(Occurrence(sql: 95, net: 95), third, row: 22);
        var behindInTie = Open(Occurrence(sql: 35, net: 35), second, row: 23);
        var behind = Open(Occurrence(sql: 25, net: 25), first, row: 24);
        var read = await AllPagesAsync(database, TestDatabase.TenantA, Everything, limit: 3, between: async page =>
        {
            if (page == 1)
            {
                await SeedAsync(database, TestDatabase.TenantA, ahead, later, behindInTie, behind);
                await ResolveAsync(database, TestDatabase.TenantA, Row(18));
            }
        });

        var occurrences = read.Select(static occurrence => occurrence.OccurrenceId).ToList();
        occurrences.ShouldBeUnique();
        occurrences.ShouldBe([
            Occurrence(sql: 10, net: 1), Occurrence(sql: 20, net: 2), Occurrence(sql: 40, net: 7),
            Occurrence(sql: 45, net: 45), Occurrence(sql: 50, net: 6), Occurrence(sql: 60, net: 5),
            Occurrence(sql: 70, net: 4), Occurrence(sql: 80, net: 9), Occurrence(sql: 95, net: 95),
            Occurrence(sql: 99, net: 0),
        ]);

        // The next pass starts again at the beginning and reads what the previous one could not.
        Guid[] all =
        [
            Occurrence(sql: 10, net: 1), Occurrence(sql: 20, net: 2), Occurrence(sql: 25, net: 25),
            Occurrence(sql: 35, net: 35), Occurrence(sql: 40, net: 7), Occurrence(sql: 45, net: 45), Occurrence(sql: 50, net: 6), Occurrence(sql: 60, net: 5),
            Occurrence(sql: 70, net: 4),
            Occurrence(sql: 80, net: 9), Occurrence(sql: 95, net: 95), Occurrence(sql: 99, net: 0),
        ];
        (await AllPagesAsync(database, TestDatabase.TenantA, Everything, limit: 3)).Select(static occurrence => occurrence.OccurrenceId).ShouldBe(all);

        // The same pages with the table read through its clustered index: the cursor and the order are the query's, whatever index the plan reads.
        List<Guid> throughTheTable = [];
        EscalatedOccurrenceCursor? cursor = null;
        while (true)
        {
            var rows = await ThroughTheTableAsync(database, Everything, cursor, take: 4);
            throughTheTable.AddRange(rows.Take(3).Select(static position => position.OccurrenceId));
            if (rows.Count <= 3)
            {
                break;
            }

            cursor = rows[2];
        }

        throughTheTable.ShouldBe(all);

        // A page that holds exactly what is left says so: no page after it.
        var two = await PageAsync(database, TestDatabase.TenantA, new Interval(third, null), after: null, limit: 3);
        (two.Occurrences.Count, two.Next).ShouldBe((3, (EscalatedOccurrenceCursor?)null));
        var one = await PageAsync(database, TestDatabase.TenantA, new Interval(third, null), after: null, limit: 2);
        one.Next.ShouldBe(one.Occurrences[^1].Position);
    }

    [Fact]
    public async Task RN_025_the_window_takes_its_start_and_leaves_out_its_end_also_between_two_milliseconds_and_either_can_be_open()
    {
        await using var database = await CreateAsync(new WorkdayWorld());
        var ms = Duration.FromMilliseconds(1);
        var fraction = Duration.FromTicks(4_000);
        Seeded[] rows =
        [
            Open(Occurrence(sql: 1, net: 1), Escalation - ms, row: 31),
            Open(Occurrence(sql: 2, net: 2), Escalation, row: 32),
            Open(Occurrence(sql: 3, net: 3), Escalation + ms, row: 33),
            Open(Occurrence(sql: 4, net: 4), Escalation + ms + ms, row: 34),
        ];
        await SeedAsync(database, TestDatabase.TenantA, rows);

        async Task<int[]> Within(Interval window, EscalatedOccurrenceCursor? after = null) =>
            [.. (await PageAsync(database, TestDatabase.TenantA, window, after, 10)).Occurrences.Select(occurrence => rows.Single(row => row.Occurrence == occurrence.OccurrenceId).Number)];

        (await Within(new Interval(Escalation, Escalation + ms + ms))).ShouldBe([32, 33], "the start is in, the end is out");
        (await Within(new Interval(null, Escalation + ms))).ShouldBe([31, 32], "the initial reconciliation: before the cutoff");
        (await Within(new Interval(Escalation + ms, null))).ShouldBe([33, 34]);
        (await Within(Everything)).ShouldBe([31, 32, 33, 34], "the backup pass: no bound");
        (await Within(new Interval(Escalation, Escalation))).ShouldBeEmpty();

        // An instant between two milliseconds of the column: the row of the millisecond before it is before it, so out of a start and in an end.
        (await Within(new Interval(Escalation + fraction, null))).ShouldBe([33, 34]);
        (await Within(new Interval(null, Escalation + fraction))).ShouldBe([31, 32]);
        (await Within(Everything, new EscalatedOccurrenceCursor(Escalation + fraction, Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff")))).ShouldBe([33, 34]);
        (await Within(Everything, new EscalatedOccurrenceCursor(Escalation + fraction, Guid.Empty))).ShouldBe([33, 34]);

        // A cursor inside the window and one before it.
        (await Within(new Interval(Escalation, null), new EscalatedOccurrenceCursor(Escalation, Occurrence(sql: 2, net: 2)))).ShouldBe([33, 34]);
        (await Within(new Interval(Escalation, null), new EscalatedOccurrenceCursor(Escalation - ms, Occurrence(sql: 1, net: 1)))).ShouldBe([32, 33, 34]);
    }

    [Fact]
    public async Task RN_025_an_occurrence_reads_open_while_a_row_carries_it_open_and_escalated_also_after_a_move_and_closed_once_resolved_or_opened_again()
    {
        var earlier = Guid.Parse("0199c000-0000-7000-8000-000000000104");
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(20, 30) };
        await using var database = await CreateAsync(world);

        // Detected: an occurrence, not escalated yet, so not one the reconciliation reads.
        await RecalculateAsync(database);
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        var occurrence = row.OccurrenceId.ShouldNotBeNull();
        (await StateAsync(database, TestDatabase.TenantA, occurrence)).ShouldBe(EscalatedOccurrenceState.Closed);
        (await PageAsync(database, TestDatabase.TenantA, Everything, null, 10)).Occurrences.ShouldBeEmpty();

        // Escalated: open, as its row carries it.
        await EscalateAsync(database, At(21, 0));
        var escalated = new EscalatedOccurrence(row.Id, occurrence, Ana, Wednesday, MissingPunchKind.ClockOut, At(20, 30), At(21, 0));
        (await StateAsync(database, TestDatabase.TenantA, occurrence)).ShouldBe(EscalatedOccurrenceState.Open(escalated));
        (await PageAsync(database, TestDatabase.TenantA, Everything, null, 10)).Occurrences.ShouldBe([escalated]);

        // An earlier entry syncs late: the row moves to it and keeps the occurrence, its detection and its escalation; still open, on the new row.
        world.Punches = [Punch(earlier, PunchTypeCode.ClockIn, 8), Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        world.Now = At(21, 30);
        await RecalculateAsync(database);
        var movedId = MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockOut, earlier);
        var moved = escalated with { MissingPunchId = movedId };
        (await StateAsync(database, TestDatabase.TenantA, occurrence)).ShouldBe(EscalatedOccurrenceState.Open(moved));
        (await PageAsync(database, TestDatabase.TenantA, Everything, null, 10)).Occurrences.ShouldBe([moved]);

        // Its exit syncs: resolved by a punch, so closed, and out of the pages.
        world.Punches = [Punch(earlier, PunchTypeCode.ClockIn, 8), Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = At(22, 0);
        await RecalculateAsync(database);
        (await StateAsync(database, TestDatabase.TenantA, occurrence)).ShouldBe(EscalatedOccurrenceState.Closed);
        (await PageAsync(database, TestDatabase.TenantA, Everything, null, 10)).Occurrences.ShouldBeEmpty();

        // The exit no longer counts: the row opens again as another occurrence. The old one stays closed; the new one is open once it is escalated.
        world.Punches = [Punch(earlier, PunchTypeCode.ClockIn, 8), Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        world.Now = At(22, 30);
        await RecalculateAsync(database);
        var again = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().OccurrenceId.ShouldNotBeNull();
        again.ShouldNotBe(occurrence);
        (await StateAsync(database, TestDatabase.TenantA, occurrence)).ShouldBe(EscalatedOccurrenceState.Closed);
        (await StateAsync(database, TestDatabase.TenantA, again)).ShouldBe(EscalatedOccurrenceState.Closed, "not escalated yet");
        await EscalateAsync(database, At(23, 0));
        var reopened = new EscalatedOccurrence(movedId, again, Ana, Wednesday, MissingPunchKind.ClockOut, At(22, 30), At(23, 0));
        (await StateAsync(database, TestDatabase.TenantA, again)).ShouldBe(EscalatedOccurrenceState.Open(reopened));
        (await StateAsync(database, TestDatabase.TenantA, occurrence)).ShouldBe(EscalatedOccurrenceState.Closed, "the first occurrence never reads open again");
        (await PageAsync(database, TestDatabase.TenantA, Everything, null, 10)).Occurrences.ShouldBe([reopened]);
    }

    [Fact]
    public async Task RN_025_an_occurrence_whose_row_was_deleted_because_its_missing_punch_no_longer_stands_reads_closed()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(21, 0) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database);
        var occurrence = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().OccurrenceId.ShouldNotBeNull();
        await EscalateAsync(database, At(21, 30));
        (await StateAsync(database, TestDatabase.TenantA, occurrence)).Status.ShouldBe(EscalatedOccurrenceStatus.Open);

        // The worker is no longer placed on the date: the entry left it, so the open row is deleted (nothing was resolved).
        world.Placed = false;
        await RecalculateAsync(database);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await StateAsync(database, TestDatabase.TenantA, occurrence)).ShouldBe(EscalatedOccurrenceState.Closed);
        (await PageAsync(database, TestDatabase.TenantA, Everything, null, 10)).Occurrences.ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_025_a_row_without_an_occurrence_is_left_out_until_the_backfill_gives_it_its_id()
    {
        await using var database = await CreateAsync(new WorkdayWorld());
        var legacy = Open(occurrence: null, Escalation, row: 41);
        await SeedAsync(database, TestDatabase.TenantA, legacy, Open(Occurrence(sql: 1, net: 1), Escalation, row: 42));

        (await PageAsync(database, TestDatabase.TenantA, Everything, null, 10)).Occurrences.Select(static occurrence => occurrence.MissingPunchId).ShouldBe([Row(42)]);
        (await StateAsync(database, TestDatabase.TenantA, Row(41))).ShouldBe(EscalatedOccurrenceState.Closed);

        // The backfill of the migrator (06 ENT-MissingPunch): OccurrenceId = Id. From then on it is read like any other.
        (await AttendanceModule.BackfillMissingPunchOccurrencesAsync(database.ConnectionString, [TestDatabase.TenantA], Token)).ShouldBe(1);
        var page = await PageAsync(database, TestDatabase.TenantA, Everything, null, 10);
        page.Occurrences.Select(static occurrence => (occurrence.MissingPunchId, occurrence.OccurrenceId))
            .ShouldBe(new[] { (Row(41), Row(41)), (Row(42), Occurrence(sql: 1, net: 1)) }.OrderBy(static pair => pair.Item2, SqlOrder));
        (await StateAsync(database, TestDatabase.TenantA, Row(41))).Occurrence.ShouldNotBeNull().MissingPunchId.ShouldBe(Row(41));
    }

    [Fact]
    public async Task SEC_002_a_tenant_neither_pages_nor_looks_up_the_occurrences_of_another()
    {
        await using var database = await CreateAsync(new WorkdayWorld());
        var ofA = Open(Occurrence(sql: 1, net: 1), Escalation, row: 51);
        var ofB = Open(Occurrence(sql: 2, net: 2), Escalation, row: 52);
        await SeedAsync(database, TestDatabase.TenantA, ofA);
        await SeedAsync(database, TestDatabase.TenantB, ofB);

        (await PageAsync(database, TestDatabase.TenantA, Everything, null, 10)).Occurrences.Select(static occurrence => occurrence.OccurrenceId).ShouldBe([ofA.Occurrence!.Value]);
        (await PageAsync(database, TestDatabase.TenantB, Everything, null, 10)).Occurrences.Select(static occurrence => occurrence.OccurrenceId).ShouldBe([ofB.Occurrence!.Value]);
        (await StateAsync(database, TestDatabase.TenantB, ofA.Occurrence!.Value)).ShouldBe(EscalatedOccurrenceState.Closed);
        (await StateAsync(database, TestDatabase.TenantA, ofB.Occurrence!.Value)).ShouldBe(EscalatedOccurrenceState.Closed);
        (await StateAsync(database, TestDatabase.TenantA, ofA.Occurrence!.Value)).Status.ShouldBe(EscalatedOccurrenceStatus.Open);

        // Row-level security is the first barrier, not the filter of EF: the session of B sees no row of A in the filtered index.
        await using var asB = await database.OpenAsync(TestDatabase.TenantB);
        await using var command = asB.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM att.MissingPunch WITH (INDEX([IX_MissingPunch_Escalated])) WHERE [Status] = 'Open' AND EscalatedAtUtc IS NOT NULL;";
        ((int)(await command.ExecuteScalarAsync(Token))!).ShouldBe(1);
    }

    [Fact]
    public async Task RN_025_the_pages_and_the_lookup_of_an_occurrence_read_the_filtered_index_of_the_reconciliation()
    {
        await using var database = await CreateAsync(new WorkdayWorld());

        // A tenant with its history: 40,000 rows, most of them resolved, 800 open and escalated (one an hour of escalations per 72 s) and 800 open and
        // recent. With a page of 50, a scan of the table and a sort cost more than a seek of the filtered index and its lookups, as with any real volume.
        await using (var a = await database.OpenAsync(TestDatabase.TenantA))
        {
            await ExecuteAsync(a, """
                INSERT INTO att.MissingPunch (Id, TenantId, EmployeeId, WorkdayDate, MissingType, DetectedAtUtc, Status, EscalatedAtUtc, OccurrenceId)
                SELECT NEWID(), @tenant, @employee, '2027-03-10', 'ClockOut', '2027-03-11T04:00:00',
                       CASE WHEN n % 50 IN (0, 1) THEN 'Open' ELSE 'ResolvedByPunch' END,
                       CASE WHEN n % 50 = 1 THEN NULL ELSE DATEADD(SECOND, n, '2027-03-13T04:00:00') END,
                       NEWID()
                FROM (SELECT TOP (40000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n FROM sys.all_objects AS x CROSS JOIN sys.all_objects AS y) AS numbers;
                UPDATE STATISTICS att.MissingPunch WITH FULLSCAN;
                """);
        }

        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        var cursor = new EscalatedOccurrenceCursor(Instant.FromUtc(2027, 3, 13, 4, 10), Guid.NewGuid());
        var window = new Interval(Instant.FromUtc(2027, 3, 13, 4, 0), Instant.FromUtc(2027, 3, 13, 6, 0));

        var page = await PlanAsync(database, EscalatedOccurrenceQueries.Page(context, window, cursor, 51));
        var backup = await PlanAsync(database, EscalatedOccurrenceQueries.Page(context, Everything, cursor, 51));
        var lookup = await PlanAsync(database, EscalatedOccurrenceQueries.Occurrence(context, Guid.NewGuid()));

        // Each is a seek of the filtered index (the tenant of the session, then the range of the window or the cursor) and the lookup of its rows: never a
        // scan of the table, and the pages never sort, because they go in the order of the keys of the index.
        foreach (var (plan, name) in new[] { (page, "page"), (backup, "backup pass"), (lookup, "lookup") })
        {
            plan.ShouldContain(("Index Seek", "[IX_MissingPunch_Escalated]"), name);
            plan.ShouldNotContain(static step => step.Operation == "Clustered Index Scan" || step.Operation == "Index Scan" || step.Operation == "Table Scan", name);
            plan.ShouldNotContain(static step => step.Operation == "Sort", name);
        }
    }

    /// <summary>A row of <c>att.MissingPunch</c> of Ana's Wednesday to seed: <see cref="Number"/> names it (<see cref="Row"/>).</summary>
    private sealed record Seeded(int Number, Guid? Occurrence, string Status, Instant? EscalatedAt);

    /// <summary>An open missing exit, detected at <see cref="Detection"/>, escalated at <paramref name="escalated"/> (or not), with its occurrence.</summary>
    private static Seeded Open(Guid? occurrence, Instant? escalated, int row) => new(row, occurrence, AttendanceVocabulary.Open, escalated);

    /// <summary>The id of the row numbered <paramref name="number"/>: the clustered key, so the rows lie in the table in the order of their numbers.</summary>
    private static Guid Row(int number) => Guid.Parse($"0199c000-0000-7000-8000-{number:x12}");

    /// <summary>
    /// An occurrence whose place in the order of SQL Server is <paramref name="sql"/> (its last group, which SQL Server compares first) and in that of .NET
    /// <paramref name="net"/> (its first group, which <see cref="Guid.CompareTo(Guid)"/> compares first).
    /// </summary>
    private static Guid Occurrence(int sql, int net) => Guid.Parse($"{net:x8}-0000-7000-8000-{sql:x12}");

    private Task<TestDatabase> CreateAsync(WorkdayWorld world) => TestDatabase.CreateAsync(sql, withAttendance: true, withOutbox: true, configure: services =>
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddAttendanceModule();
        services.AddUnusedWorkdayReadServices();
        world.Register(services);
    });

    /// <summary>Seeds rows of a tenant with plain SQL in its session (row-level security), as the recalculation and the escalation leave them.</summary>
    private static async Task SeedAsync(TestDatabase database, TenantId tenant, params Seeded[] rows)
    {
        await using var connection = await database.OpenAsync(tenant);
        foreach (var row in rows)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO att.MissingPunch (Id, TenantId, EmployeeId, WorkdayDate, MissingType, DetectedAtUtc, Status, EscalatedAtUtc, OccurrenceId)
                VALUES (@id, @tenant, @employee, '2027-03-10', 'ClockOut', @detected, @status, @escalated, @occurrence);
                """;
            command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = Row(row.Number);
            command.Parameters.Add("@tenant", SqlDbType.UniqueIdentifier).Value = tenant.Value;
            command.Parameters.Add("@employee", SqlDbType.UniqueIdentifier).Value = Ana.Value;
            command.Parameters.Add("@detected", SqlDbType.DateTime2).Value = Detection.ToDateTimeUtc();
            command.Parameters.Add("@status", SqlDbType.VarChar, 20).Value = row.Status;
            command.Parameters.Add("@escalated", SqlDbType.DateTime2).Value = row.EscalatedAt is { } at ? at.ToDateTimeUtc() : DBNull.Value;
            command.Parameters.Add("@occurrence", SqlDbType.UniqueIdentifier).Value = row.Occurrence is { } value ? value : DBNull.Value;
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }
    }

    private static async Task ResolveAsync(TestDatabase database, TenantId tenant, Guid id)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE att.MissingPunch SET Status = 'ResolvedByPunch' WHERE Id = @id;";
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static async Task ExecuteAsync(SqlConnection connection, string text)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        command.Parameters.Add("@tenant", SqlDbType.UniqueIdentifier).Value = TestDatabase.TenantA.Value;
        command.Parameters.Add("@employee", SqlDbType.UniqueIdentifier).Value = Ana.Value;
        await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<EscalatedOccurrencePage> PageAsync(TestDatabase database, TenantId tenant, Interval window, EscalatedOccurrenceCursor? after, int limit)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAttendanceQueries>().ListEscalatedOccurrencesAsync(window, after, limit, Token);
    }

    /// <summary>Every page of the window from the beginning, as a reconciliation reads them; <paramref name="between"/> runs after each page but the last.</summary>
    private static async Task<List<EscalatedOccurrence>> AllPagesAsync(TestDatabase database, TenantId tenant, Interval window, int limit, Func<int, Task>? between = null)
    {
        List<EscalatedOccurrence> read = [];
        EscalatedOccurrenceCursor? after = null;
        for (var number = 1; number < 100; number++)
        {
            var page = await PageAsync(database, tenant, window, after, limit);
            page.Occurrences.Count.ShouldBeInRange(1, limit);
            read.AddRange(page.Occurrences);
            if (page.Next is not { } next)
            {
                return read;
            }

            next.ShouldBe(page.Occurrences[^1].Position);
            if (between is not null)
            {
                await between(number);
            }

            after = next;
        }

        throw new InvalidOperationException("The pages never end.");
    }

    /// <summary>
    /// The positions of the rows of a page of the tenant A, read with the command EF writes for it (<see cref="EscalatedOccurrenceQueries.Page"/>) but with
    /// the table forced through its clustered index, where the rows lie by their ids: whatever order they come back in is the one of the query.
    /// </summary>
    private static async Task<List<EscalatedOccurrenceCursor>> ThroughTheTableAsync(TestDatabase database, Interval window, EscalatedOccurrenceCursor? after, int take)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        await using var command = (SqlCommand)EscalatedOccurrenceQueries.Page(context, window, after, take).CreateDbCommand();
        command.CommandText += "\nOPTION (TABLE HINT([m], INDEX([PK_MissingPunch])));";
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        command.Connection = connection;
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<EscalatedOccurrenceCursor> positions = [];
        while (await reader.ReadAsync(Token))
        {
            var escalated = DateTime.SpecifyKind(reader.GetDateTime(reader.GetOrdinal("EscalatedAtUtc")), DateTimeKind.Utc);
            positions.Add(new EscalatedOccurrenceCursor(Instant.FromDateTimeUtc(escalated), reader.GetGuid(reader.GetOrdinal("OccurrenceId"))));
        }

        return positions;
    }

    private static async Task<EscalatedOccurrenceState> StateAsync(TestDatabase database, TenantId tenant, Guid occurrence)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAttendanceQueries>().GetEscalatedOccurrenceAsync(occurrence, Token);
    }

    private static async Task RecalculateAsync(TestDatabase database)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecalculateWorkdayCommand(Ana, Wednesday, "PunchRecorded"), Token);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
    }

    private static async Task<List<MissingPunchRecord>> RowsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().MissingPunches.AsNoTracking().ToListAsync(Token);
    }

    /// <summary>What the escalation of part 17d-3b leaves on the open row of the tenant A: <c>EscalatedAtUtc</c>, once.</summary>
    private static async Task EscalateAsync(TestDatabase database, Instant at)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        (await context.MissingPunches.Where(static row => row.Status == AttendanceVocabulary.Open && row.EscalatedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(static row => row.EscalatedAtUtc, at.ToDateTimeUtc()), Token)).ShouldBe(1);
    }

    /// <summary>
    /// The operators of the plan SQL Server ran for the command EF writes for <paramref name="query"/> (its text and its parameters, as it sends them), in a
    /// session of the tenant A, with the index each one reads: the XML that <c>SET STATISTICS XML ON</c> returns after the rows.
    /// </summary>
    private static async Task<List<(string Operation, string? Index)>> PlanAsync<T>(TestDatabase database, IQueryable<T> query)
    {
        await using var command = (SqlCommand)query.CreateDbCommand();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using (var on = connection.CreateCommand())
        {
            on.CommandText = "SET STATISTICS XML ON;";
            await on.ExecuteNonQueryAsync(Token);
        }

        command.Connection = connection;
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<string> plans = [];
        do
        {
            var isPlan = reader.FieldCount == 1 && reader.GetName(0).Contains("Showplan", StringComparison.Ordinal);
            while (await reader.ReadAsync(Token))
            {
                if (isPlan)
                {
                    plans.Add(reader.GetString(0));
                }
            }
        }
        while (await reader.NextResultAsync(Token));

        plans.ShouldNotBeEmpty("SQL Server returns the plan it ran");
        XNamespace showplan = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
        return [.. plans.SelectMany(xml => XDocument.Parse(xml).Descendants(showplan + "RelOp")).Select(step => (
            (string)step.Attribute("PhysicalOp")!,
            (string?)step.Element(showplan + "IndexScan")?.Element(showplan + "Object")?.Attribute("Index")))];
    }
}
