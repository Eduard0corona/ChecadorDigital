using System.Text.Json;
using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using static Jornada.IntegrationTests.Support.WorkdayWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The missing punches the recalculation of a date keeps in <c>att.MissingPunch</c> (RN-025, RF-MAR-010; BLK-F1-017 part 17d-1) over SQL Server: a
/// workday lacks its exit only from its deadline (the schedule of the world ends at 18:00 and its grace is 2 h, so 20:00), the row opens once and
/// publishes <see cref="MissingPunchDetectedV1"/> once, a late punch resolves it, a punch that no longer counts opens it again, a row whose punch left the
/// date is deleted, and each tenant keeps only its own rows (SEC-002). The system never creates the punch (P-2).
/// </summary>
public sealed class MissingPunchTests(SqlServerFixture sql)
{
    private static readonly Guid BreakStart = Guid.Parse("0199c000-0000-7000-8000-000000000103");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_025_a_workday_lacks_its_exit_from_its_deadline_a_late_exit_resolves_it_and_an_exit_that_no_longer_counts_opens_it_again()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(19, 0) };
        await using var database = await CreateAsync(world);
        var id = MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockOut, ClockIn);

        // Before 20:00 the workday is still open: nothing is missing yet.
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await DetectedAsync(database)).ShouldBeEmpty();

        // From 20:00 it lacks its exit: one row, open, detected at the recalculation, and one event.
        world.Now = At(20, 30);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        row.ShouldSatisfyAllConditions(
            () => row.Id.ShouldBe(id),
            () => (row.EmployeeId, row.WorkdayDate).ShouldBe((Ana, new DateOnly(2027, 3, 10))),
            () => row.MissingType.ShouldBe("ClockOut"),
            () => row.Status.ShouldBe(AttendanceVocabulary.Open),
            () => row.DetectedAtUtc.ShouldBe(At(20, 30).ToDateTimeUtc()),
            () => row.EscalatedAtUtc.ShouldBeNull());
        (await DetectedAsync(database)).ShouldBe([(TestDatabase.TenantA.Value, id, (int)MissingPunchKind.ClockOut)]);

        // Later, the same: the row is not written again and the event does not go out again.
        world.Now = At(21, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().RowVersion.ShouldBe(row.RowVersion, "the row was not written");
        (await DetectedAsync(database)).Count.ShouldBe(1);

        // It was escalated; then the exit of 18:00 syncs: resolved by a punch, without another event, and the instants of the detection stay.
        await EscalateAsync(database, TestDatabase.TenantA, At(21, 30));
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = At(22, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var resolved = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (resolved.Status, resolved.DetectedAtUtc, resolved.EscalatedAtUtc, resolved.UpdatedAtUtc)
            .ShouldBe((AttendanceVocabulary.ResolvedByPunch, At(20, 30).ToDateTimeUtc(), (DateTime?)At(21, 30).ToDateTimeUtc(), (DateTime?)At(22, 0).ToDateTimeUtc()));
        (await DetectedAsync(database)).Count.ShouldBe(1);

        // The exit no longer counts: the same row opens again, detected now and not escalated, and the event goes out again.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        world.Now = At(23, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var reopened = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (reopened.Id, reopened.Status, reopened.DetectedAtUtc, reopened.EscalatedAtUtc)
            .ShouldBe((id, AttendanceVocabulary.Open, At(23, 0).ToDateTimeUtc(), (DateTime?)null));
        (await DetectedAsync(database)).ShouldBe([
            (TestDatabase.TenantA.Value, id, (int)MissingPunchKind.ClockOut),
            (TestDatabase.TenantA.Value, id, (int)MissingPunchKind.ClockOut),
        ]);
    }

    [Fact]
    public async Task RN_025_b_and_c_a_break_open_when_the_workday_closed_lacks_its_end_and_an_exit_without_its_entry_lacks_it_until_the_entry_syncs()
    {
        var world = new WorkdayWorld
        {
            Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(BreakStart, PunchTypeCode.BreakStart, 14)],
            Now = At(20, 0),
        };
        await using var database = await CreateAsync(world);

        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).Select(static row => (row.Id, row.MissingType, row.Status)).ShouldBe([
            (MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.BreakEnd, BreakStart), "BreakEnd", AttendanceVocabulary.Open),
            (MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockOut, ClockIn), "ClockOut", AttendanceVocabulary.Open),
        ], ignoreOrder: true);
        (await DetectedAsync(database)).Select(static detected => detected.Kind).ShouldBe([(int)MissingPunchKind.BreakEnd, (int)MissingPunchKind.ClockOut]);

        // Another worker of the world's day only punched her exit: it lacks its entry at once (no deadline), until her entry syncs.
        world.Punches = [Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = At(18, 5);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var entry = MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockIn, ClockOut);
        (await RowsAsync(database, TestDatabase.TenantA)).Select(static row => (row.Id, row.Status)).ShouldBe([(entry, AttendanceVocabulary.Open)]);

        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = At(18, 10);
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).Select(static row => (row.Id, row.Status)).ShouldBe([(entry, AttendanceVocabulary.ResolvedByPunch)]);
    }

    [Fact]
    public async Task RN_025_a_missing_punch_a_correction_fills_is_resolved_by_correction_and_one_a_correction_empties_leaves_no_row()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(21, 0) };
        await using var database = await CreateAsync(world);
        var exit = MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockOut, ClockIn);
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).Select(static row => (row.Id, row.Status)).ShouldBe([(exit, AttendanceVocabulary.Open)]);

        // RN-025: the exit of 18:00 is the punch of an AddPunch accepted or resolved by the employer (RN-162: corrected, here in dispute too), so the
        // missing exit is resolved by correction, with the instant of the recalculation.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18) with { Corrected = true, Disputed = true }];
        world.Now = At(22, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var resolved = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (resolved.Id, resolved.Status, resolved.UpdatedAtUtc).ShouldBe((exit, AttendanceVocabulary.ResolvedByCorrection, (DateTime?)At(22, 0).ToDateTimeUtc()));
        (await DetectedAsync(database)).Count.ShouldBe(1, "a resolution publishes nothing");

        // Then only the exit is left (the entry no longer counts): it lacks its entry at once, and the resolved row stays as history. A correction then
        // invalidates that exit: nothing filled the missing entry and the exit no longer counts (RN-020), so its row goes, like any other whose punch left
        // the date (SUPUESTO of part 19j).
        world.Punches = [Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = At(23, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var entry = MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockIn, ClockOut);
        (await RowsAsync(database, TestDatabase.TenantA)).Select(static row => (row.Id, row.Status))
            .ShouldBe([(exit, AttendanceVocabulary.ResolvedByCorrection), (entry, AttendanceVocabulary.Open)], ignoreOrder: true);
        world.Punches = [Punch(ClockOut, PunchTypeCode.ClockOut, 18) with { Status = PunchStatusCode.Invalidated, Corrected = true }];
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).Select(static row => (row.Id, row.Status)).ShouldBe([(exit, AttendanceVocabulary.ResolvedByCorrection)]);
    }

    [Fact]
    public async Task RN_022_an_earlier_entry_that_syncs_late_takes_the_place_of_the_entry_and_the_missing_exit_moves_to_it_without_another_event()
    {
        var earlier = Guid.Parse("0199c000-0000-7000-8000-000000000104");
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(20, 30) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Id
            .ShouldBe(MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockOut, ClockIn));
        await EscalateAsync(database, TestDatabase.TenantA, At(21, 0));

        // The entry of 08:00 syncs late: it starts the segment and RN-022 leaves the one of 09:00 out of sequence. The exit is still missing, now about the
        // entry of 08:00. It is the same missing punch: nothing resolved it, it keeps when it was detected and escalated, and the event does not go out again.
        world.Punches = [Punch(earlier, PunchTypeCode.ClockIn, 8), Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        world.Now = At(21, 30);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var moved = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (moved.Id, moved.MissingType, moved.Status, moved.DetectedAtUtc, moved.EscalatedAtUtc, moved.UpdatedAtUtc).ShouldBe((
            MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockOut, earlier), "ClockOut", AttendanceVocabulary.Open,
            At(20, 30).ToDateTimeUtc(), (DateTime?)At(21, 0).ToDateTimeUtc(), (DateTime?)At(21, 30).ToDateTimeUtc()));
        (await DetectedAsync(database)).Count.ShouldBe(1);

        // Its exit syncs: now a punch filled it.
        world.Punches = [Punch(earlier, PunchTypeCode.ClockIn, 8), Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = At(22, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var resolved = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (resolved.Id, resolved.Status).ShouldBe((moved.Id, AttendanceVocabulary.ResolvedByPunch));
        (await DetectedAsync(database)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task RN_025_each_occurrence_has_its_own_key_a_recalculation_or_a_move_keeps_it_and_a_reopening_or_a_return_with_the_same_id_takes_another()
    {
        var earlier = Guid.Parse("0199c000-0000-7000-8000-000000000104");
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(20, 30) };
        await using var database = await CreateAsync(world);

        // A new row is a new occurrence (06 ENT-MissingPunch, D59): never its Id, which a move changes.
        await RecalculateAsync(database, TestDatabase.TenantA);
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        var occurrence = row.OccurrenceId.ShouldNotBeNull();
        occurrence.ShouldNotBe(row.Id);

        // The same facts later: the row is not written, the occurrence stays.
        world.Now = At(21, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var same = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        same.OccurrenceId.ShouldBe(occurrence);
        same.RowVersion.ShouldBe(row.RowVersion, "the row was not written");

        // Escalated; then an earlier entry syncs late and the row moves to it: the same occurrence, detection and escalation on a row of another Id.
        await EscalateAsync(database, TestDatabase.TenantA, At(21, 0));
        world.Punches = [Punch(earlier, PunchTypeCode.ClockIn, 8), Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        world.Now = At(21, 30);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var moved = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        moved.Id.ShouldBe(MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockOut, earlier));
        (moved.OccurrenceId, moved.DetectedAtUtc, moved.EscalatedAtUtc)
            .ShouldBe(((Guid?)occurrence, At(20, 30).ToDateTimeUtc(), (DateTime?)At(21, 0).ToDateTimeUtc()));

        // Its exit syncs and then no longer counts: the row opens again as another occurrence, detected then and not escalated.
        world.Punches = [Punch(earlier, PunchTypeCode.ClockIn, 8), Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = At(22, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().OccurrenceId.ShouldBe(occurrence, "a resolution keeps the occurrence that ended");
        world.Punches = [Punch(earlier, PunchTypeCode.ClockIn, 8), Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        world.Now = At(22, 30);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var reopened = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        var again = reopened.OccurrenceId.ShouldNotBeNull();
        again.ShouldNotBeOneOf(occurrence, reopened.Id);
        (reopened.Status, reopened.DetectedAtUtc, reopened.EscalatedAtUtc).ShouldBe((AttendanceVocabulary.Open, At(22, 30).ToDateTimeUtc(), (DateTime?)null));

        // The backfill gives OccurrenceId = Id to a row written before the column. Its workday is open again (its deadline moved later), so the row goes;
        // then it lacks its exit again and comes back with the same Id: another occurrence, never its Id, the key of its first life.
        await SetOccurrenceToIdAsync(database, TestDatabase.TenantA);
        world.Now = At(19, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        world.Now = At(23, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var back = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        back.Id.ShouldBe(reopened.Id);
        back.OccurrenceId.ShouldNotBeNull().ShouldNotBeOneOf(back.Id, occurrence, again);
        (back.Status, back.DetectedAtUtc, back.EscalatedAtUtc).ShouldBe((AttendanceVocabulary.Open, At(23, 0).ToDateTimeUtc(), (DateTime?)null));
        (await DetectedAsync(database)).Count.ShouldBe(3, "the first detection, the reopening and the return; never the move");
    }

    [Fact]
    public async Task RN_025_two_missing_punches_of_the_same_type_and_day_are_two_occurrences()
    {
        var evening = Guid.Parse("0199c000-0000-7000-8000-000000000105");
        var world = new WorkdayWorld { Punches = [Punch(ClockOut, PunchTypeCode.ClockOut, 12), Punch(evening, PunchTypeCode.ClockOut, 18)], Now = At(19, 0) };
        await using var database = await CreateAsync(world);

        await RecalculateAsync(database, TestDatabase.TenantA);
        var rows = await RowsAsync(database, TestDatabase.TenantA);
        rows.Select(static row => (row.Id, row.MissingType)).ShouldBe([
            (MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockIn, ClockOut), "ClockIn"),
            (MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockIn, evening), "ClockIn"),
        ], ignoreOrder: true);
        rows.Select(static row => row.OccurrenceId).Distinct().Count().ShouldBe(2);
        rows.ShouldAllBe(static row => row.OccurrenceId != null && row.OccurrenceId != row.Id);
    }

    [Fact]
    public async Task RN_025_an_open_row_whose_punch_left_the_date_or_whose_workday_is_open_again_is_deleted_and_a_resolved_one_stays()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(21, 0) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();

        // As if the deadline had moved later (another schedule): the workday is open again, so nothing is missing and nothing was resolved.
        world.Now = At(19, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();

        // Missing again, and the worker is no longer placed on the date: the entry left the date, so the open row goes.
        world.Now = At(21, 0);
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        world.Placed = false;
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();

        // A resolved row is history: it stays when its date is later left without workdays.
        world.Placed = true;
        await RecalculateAsync(database, TestDatabase.TenantA);
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        await RecalculateAsync(database, TestDatabase.TenantA);
        world.Placed = false;
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe(AttendanceVocabulary.ResolvedByPunch);
    }

    [Fact]
    public async Task RN_223_the_missing_punches_of_workdays_that_did_not_change_are_brought_in_line_without_another_revision()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(21, 0) };
        await using var database = await CreateAsync(world);
        (await RecalculateAsync(database, TestDatabase.TenantA)).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));

        // The row goes (as a workday written before part 17d-1 would be): the next recalculation writes it back, and only it.
        await DeleteRowsAsync(database, TestDatabase.TenantA);
        world.Now = At(21, 30);
        (await RecalculateAsync(database, TestDatabase.TenantA)).ShouldBe(new RecalculatedWorkday(1, 1, Changed: false));
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().DetectedAtUtc.ShouldBe(At(21, 30).ToDateTimeUtc());
        (await DetectedAsync(database)).Count.ShouldBe(2);
        (await RecalculatedEventsAsync(database)).ShouldBe(1);
    }

    [Fact]
    public async Task SEC_002_the_missing_punches_of_a_tenant_are_neither_seen_nor_touched_by_the_recalculation_of_another()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(21, 0) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);

        // The same worker and date in another tenant: its own row (the tenant is part of the identifier), and leaving it without workdays deletes only it.
        await RecalculateAsync(database, TestDatabase.TenantB);
        (await RowsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().Id.ShouldBe(MissingPunchIds.Of(TestDatabase.TenantB, Ana, Wednesday, PunchTypeCode.ClockOut, ClockIn));
        world.Placed = false;
        await RecalculateAsync(database, TestDatabase.TenantB);

        (await RowsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (row.TenantId, row.Id, row.Status).ShouldBe((TestDatabase.TenantA, MissingPunchIds.Of(TestDatabase.TenantA, Ana, Wednesday, PunchTypeCode.ClockOut, ClockIn), AttendanceVocabulary.Open));
        (await DetectedAsync(database)).Select(static detected => detected.Tenant).ShouldBe([TestDatabase.TenantA.Value, TestDatabase.TenantB.Value]);
    }

    private Task<TestDatabase> CreateAsync(WorkdayWorld world) => TestDatabase.CreateAsync(sql, withAttendance: true, withOutbox: true, configure: services =>
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddAttendanceModule();
        services.AddUnusedWorkdayReadServices();
        world.Register(services);
    });

    private static async Task<RecalculatedWorkday> RecalculateAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecalculateWorkdayCommand(Ana, Wednesday, "PunchRecorded"), Token);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        return result.Value;
    }

    private static async Task<List<MissingPunchRecord>> RowsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().MissingPunches.AsNoTracking().ToListAsync(Token);
    }

    private static async Task EscalateAsync(TestDatabase database, TenantId tenant, NodaTime.Instant at)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        (await context.MissingPunches.ExecuteUpdateAsync(setters => setters.SetProperty(static row => row.EscalatedAtUtc, at.ToDateTimeUtc()), Token)).ShouldBe(1);
    }

    /// <summary>What the backfill leaves on a row written before the column: its occurrence is its Id.</summary>
    private static async Task SetOccurrenceToIdAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        (await context.MissingPunches.ExecuteUpdateAsync(static setters => setters.SetProperty(static row => row.OccurrenceId, static row => (Guid?)row.Id), Token)).ShouldBe(1);
    }

    private static async Task DeleteRowsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().MissingPunches.ExecuteDeleteAsync(Token)).ShouldBe(1);
    }

    /// <summary>The tenant, the identifier and the type of each <see cref="MissingPunchDetectedV1"/> in the outbox, in the order they were added.</summary>
    private static async Task<List<(Guid Tenant, Guid Id, int Kind)>> DetectedAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        var messages = await context.Messages.AsNoTracking().Where(static m => m.Type == nameof(MissingPunchDetectedV1)).OrderBy(static m => m.Id).ToListAsync(Token);
        return [.. messages.Select(static message =>
        {
            using var payload = JsonDocument.Parse(message.PayloadJson);
            payload.RootElement.GetProperty("employeeId").GetGuid().ShouldBe(Ana.Value);
            payload.RootElement.GetProperty("workdayDate").GetString().ShouldBe("2027-03-10");
            return (message.TenantId, payload.RootElement.GetProperty("id").GetGuid(), payload.RootElement.GetProperty("kind").GetInt32());
        })];
    }

    private static async Task<int> RecalculatedEventsAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        return await context.Messages.CountAsync(static m => m.Type == nameof(WorkdayRecalculatedV1), Token);
    }
}
