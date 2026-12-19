using System.Buffers.Binary;
using Jornada.Application;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The occurrence of a missing punch (06 ENT-MissingPunch: <c>OccurrenceId</c>, the key of its escalation notice; RN-025, D59; BLK-F1-017 part 17d-3a), as
/// <see cref="MissingPunches.Reconcile"/> writes it: a new row and a row that opens again, or comes back with the same <c>Id</c>, are a new occurrence; a
/// recalculation with the same facts, a retry or a move are not. The rows live in memory between recalculations (<see cref="Table"/>), and the context
/// never connects: it only tracks what the reconciliation adds and deletes. Over SQL Server, in <c>MissingPunchTests</c> of the integration tests.
/// </summary>
public sealed class MissingPunchOccurrencesTests
{
    private const string Wednesday = "2027-03-10";

    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000aaaa"));

    private static readonly EmployeeId Employee = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a1"));

    /// <summary>The shift of 09:00 to 18:00: with the catalogue (4 h of grace) a workday without its exit lacks it from 22:00.</summary>
    private static readonly List<WorkdayDay> Days = Week(Wednesday, Wednesday, (Wednesday, Calendars.Shift(($"{Wednesday}T09:00", $"{Wednesday}T18:00"))));

    [Fact]
    public void RN_025_a_new_missing_punch_is_a_new_occurrence_of_its_instant_and_a_recalculation_with_the_same_facts_or_a_retry_keeps_it()
    {
        var entry = In($"{Wednesday}T09:00");
        var table = new Table();

        table.Recalculate(At($"{Wednesday}T22:30"), entry).ShouldBeTrue();
        var row = table.Rows.ShouldHaveSingleItem();
        var occurrence = row.OccurrenceId.ShouldNotBeNull();
        occurrence.Version.ShouldBe(7, "a UUIDv7, as the other identifiers of the repository");
        row.Id.Version.ShouldBe(5, "the Id is the UUIDv5 of the missing punch, so the two never match");
        UnixMilliseconds(occurrence).ShouldBe(At($"{Wednesday}T22:30").ToUnixTimeMilliseconds(), "the instant of the detection");

        // Later, with the same facts, and once more as a retry would: nothing to write, the same occurrence, no other event.
        table.Recalculate(At($"{Wednesday}T23:00"), entry).ShouldBeFalse();
        table.Recalculate(At($"{Wednesday}T23:00"), entry).ShouldBeFalse();
        var same = table.Rows.ShouldHaveSingleItem();
        (same.OccurrenceId, same.DetectedAtUtc).ShouldBe((occurrence, At($"{Wednesday}T22:30").ToDateTimeUtc()));
        table.Detected.Count.ShouldBe(1);
    }

    [Fact]
    public void RN_025_a_missing_punch_that_moves_to_another_punch_keeps_its_occurrence_its_detection_and_its_escalation()
    {
        var entry = In($"{Wednesday}T09:00");
        var earlier = In($"{Wednesday}T08:00");
        var table = new Table();
        table.Recalculate(At($"{Wednesday}T22:30"), entry);
        var first = table.Rows.ShouldHaveSingleItem();
        first.EscalatedAtUtc = At($"{Wednesday}T23:00").ToDateTimeUtc();
        var occurrence = first.OccurrenceId.ShouldNotBeNull();

        // The entry of 08:00 syncs late and takes the place of the one of 09:00 (RN-022): a row of another Id, the same occurrence.
        table.Recalculate(At($"{Wednesday}T23:30"), earlier, entry).ShouldBeTrue();
        var moved = table.Rows.ShouldHaveSingleItem();
        moved.Id.ShouldBe(MissingPunchIds.Of(Tenant, Employee, Day(Wednesday), PunchTypeCode.ClockOut, earlier.PunchId));
        (moved.OccurrenceId, moved.DetectedAtUtc, moved.EscalatedAtUtc)
            .ShouldBe((occurrence, At($"{Wednesday}T22:30").ToDateTimeUtc(), (DateTime?)At($"{Wednesday}T23:00").ToDateTimeUtc()));
        table.Detected.Count.ShouldBe(1, "a move is not a detection");

        // A row the code of the previous version wrote has no occurrence: the row that replaces it takes the one the backfill would give it, its Id.
        var legacy = new Table();
        legacy.Recalculate(At($"{Wednesday}T22:30"), entry);
        var old = legacy.Rows.ShouldHaveSingleItem();
        old.OccurrenceId = null;
        legacy.Recalculate(At($"{Wednesday}T23:30"), earlier, entry);
        legacy.Rows.ShouldHaveSingleItem().OccurrenceId.ShouldBe(old.Id);
    }

    [Fact]
    public void RN_025_a_missing_punch_that_opens_again_is_a_new_occurrence_detected_then_and_not_escalated()
    {
        var entry = In($"{Wednesday}T09:00");
        var exit = Out($"{Wednesday}T18:00");
        var table = new Table();
        table.Recalculate(At($"{Wednesday}T22:30"), entry);
        var row = table.Rows.ShouldHaveSingleItem();
        row.EscalatedAtUtc = At($"{Wednesday}T23:00").ToDateTimeUtc();
        var occurrence = row.OccurrenceId.ShouldNotBeNull();

        // The exit syncs: resolved, and the resolution keeps the occurrence that ended.
        table.Recalculate(At($"{Wednesday}T23:30"), entry, exit).ShouldBeTrue();
        (row.Status, row.OccurrenceId).ShouldBe((AttendanceVocabulary.ResolvedByPunch, (Guid?)occurrence));

        // The exit no longer counts: the same row opens again as another occurrence, with its own detection and nothing escalated.
        table.Recalculate(At($"{Wednesday}T23:45"), entry).ShouldBeTrue();
        var reopened = table.Rows.ShouldHaveSingleItem();
        reopened.ShouldBeSameAs(row);
        reopened.Status.ShouldBe(AttendanceVocabulary.Open);
        var again = reopened.OccurrenceId.ShouldNotBeNull();
        again.ShouldNotBe(occurrence);
        again.ShouldNotBe(reopened.Id);
        (reopened.DetectedAtUtc, reopened.EscalatedAtUtc).ShouldBe((At($"{Wednesday}T23:45").ToDateTimeUtc(), (DateTime?)null));
        table.Detected.Count.ShouldBe(2);
    }

    [Fact]
    public void RN_025_a_missing_punch_deleted_and_brought_back_with_the_same_id_is_a_new_occurrence_and_never_takes_its_id()
    {
        var entry = In($"{Wednesday}T09:00");
        var table = new Table();
        table.Recalculate(At($"{Wednesday}T22:30"), entry);
        var first = table.Rows.ShouldHaveSingleItem();

        // As the backfill leaves a row written before the column: its occurrence is its Id.
        first.OccurrenceId = first.Id;
        first.EscalatedAtUtc = At($"{Wednesday}T23:00").ToDateTimeUtc();

        // The workday is open again (as if its deadline moved later), so the row goes; then it lacks its exit again: the same Id, another occurrence.
        table.Recalculate(At($"{Wednesday}T21:59"), entry).ShouldBeTrue();
        table.Rows.ShouldBeEmpty();
        table.Recalculate(At($"{Wednesday}T23:30"), entry).ShouldBeTrue();
        var back = table.Rows.ShouldHaveSingleItem();
        back.Id.ShouldBe(first.Id);
        back.OccurrenceId.ShouldNotBeNull().ShouldNotBe(first.Id, "the occurrence of its first life");
        (back.Status, back.DetectedAtUtc, back.EscalatedAtUtc)
            .ShouldBe((AttendanceVocabulary.Open, At($"{Wednesday}T23:30").ToDateTimeUtc(), (DateTime?)null));

        // And once more, from an occurrence of this code: still another one.
        var second = back.OccurrenceId;
        table.Recalculate(At($"{Wednesday}T21:59"), entry);
        table.Recalculate(At($"{Wednesday}T23:45"), entry);
        table.Rows.ShouldHaveSingleItem().OccurrenceId.ShouldNotBeNull().ShouldNotBeOneOf(second!.Value, first.Id);
        table.Detected.Count.ShouldBe(3);
    }

    [Fact]
    public void RN_025_two_missing_punches_of_the_same_type_and_day_are_two_occurrences()
    {
        // Two exits without their entry, hours apart: the entry is missing twice on the same date, each a row and an occurrence of its own.
        var morning = Out($"{Wednesday}T12:00");
        var evening = Out($"{Wednesday}T18:00");
        var table = new Table();
        table.Recalculate(At($"{Wednesday}T19:00"), morning, evening).ShouldBeTrue();

        table.Rows.Select(static row => row.MissingType).ShouldBe(["ClockIn", "ClockIn"]);
        table.Rows.Select(static row => row.OccurrenceId).Distinct().Count().ShouldBe(2);
        table.Rows.ShouldAllBe(static row => row.OccurrenceId != null && row.OccurrenceId != row.Id);
    }

    /// <summary>The milliseconds since the Unix epoch in the first 48 bits of a UUIDv7 (RFC 9562 §5.7).</summary>
    private static long UnixMilliseconds(Guid uuid)
    {
        Span<byte> bytes = stackalloc byte[16];
        uuid.TryWriteBytes(bytes, bigEndian: true, out _);
        return (long)(BinaryPrimitives.ReadUInt64BigEndian(bytes) >> 16);
    }

    /// <summary>The rows of <c>att.MissingPunch</c> of the date of a worker between recalculations, and the detections they published.</summary>
    private sealed class Table
    {
        public List<MissingPunchRecord> Rows { get; private set; } = [];

        public List<MissingPunchDetectedV1> Detected { get; } = [];

        /// <summary>Reconciles the rows with the workdays of the punches at <paramref name="now"/> and keeps what the context added and not what it deleted.</summary>
        public bool Recalculate(Instant now, params WorkdayPunch[] punches)
        {
            using var context = new AttendanceDbContext(
                new DbContextOptionsBuilder<AttendanceDbContext>().UseSqlServer("Server=unreachable.invalid;Connect Timeout=1").Options, new OneTenant());
            var outbox = new RecordingOutbox();
            var workdays = Calculate(Days, now, punches).Where(static workday => workday.WorkdayDate == Day(Wednesday)).ToList();
            var changed = MissingPunches.Reconcile(context, outbox, new MissingPunchesOfDate(Tenant, Employee, Day(Wednesday), workdays), Rows, now);

            var entries = context.ChangeTracker.Entries<MissingPunchRecord>().ToList();
            var deleted = entries.Where(static entry => entry.State == EntityState.Deleted).Select(static entry => entry.Entity).ToHashSet();
            Rows = [.. Rows.Where(row => !deleted.Contains(row)), .. entries.Where(static entry => entry.State == EntityState.Added).Select(static entry => entry.Entity)];
            Detected.AddRange(outbox.Events.OfType<MissingPunchDetectedV1>());
            return changed;
        }
    }

    private sealed class OneTenant : ITenantContext
    {
        public TenantId? TenantId => Tenant;
    }

    private sealed class RecordingOutbox : IOutbox
    {
        public List<object> Events { get; } = [];

        public void Add<TEvent>(TEvent integrationEvent)
            where TEvent : class => Events.Add(integrationEvent);
    }
}
