using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The identifier of a row of <c>att.MissingPunch</c> and the missing punches that stand in the workdays of a date or that a punch filled (RN-025,
/// RF-MAR-010; BLK-F1-017 part 17d-1, <see cref="MissingPunchIds"/> and <see cref="MissingPunches"/>). Over SQL Server, in the integration tests.
/// </summary>
public sealed class MissingPunchesTests
{
    private const string Wednesday = "2027-03-10";

    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000aaaa"));

    private static readonly EmployeeId Employee = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a1"));

    /// <summary>The shift of 09:00 to 18:00: with the catalogue (4 h of grace, 16 h open at most) a workday without its exit is open until 22:00.</summary>
    private static readonly ScheduledHours Shift = Calendars.Shift(($"{Wednesday}T09:00", $"{Wednesday}T18:00"));

    [Fact]
    public void The_identifier_is_the_uuid_version_5_of_rfc_9562()
    {
        // RFC 9562 Appendix A.4: "www.example.com" in the namespace of DNS names.
        MissingPunchIds.V5(Guid.Parse("6ba7b810-9dad-11d1-80b4-00c04fd430c8"), "www.example.com").ShouldBe(Guid.Parse("2ed6657d-e927-568b-95e1-2665a8aea6a2"));
        // The name in UTF-8 (Python: uuid.uuid5(uuid.NAMESPACE_DNS, "año")).
        MissingPunchIds.V5(Guid.Parse("6ba7b810-9dad-11d1-80b4-00c04fd430c8"), "año").ShouldBe(Guid.Parse("0973620a-5bf4-5e92-8f26-09ddc45371a7"));
    }

    [Fact]
    public void The_identifier_of_a_missing_punch_is_fixed_by_its_tenant_worker_date_type_and_punch()
    {
        var punch = Guid.Parse("0199c000-0000-7000-8000-000000000101");
        var id = MissingPunchIds.Of(Tenant, Employee, Day(Wednesday), PunchTypeCode.ClockOut, punch);

        // Python: uuid.uuid5(UUID("dce954a6-…"), "0199c000-…aaaa|0199c000-…a1|2027-03-10|ClockOut|0199c000-…101").
        id.ShouldBe(Guid.Parse("df656a76-d14c-57d0-92b4-6aba29349b06"));
        new[]
        {
            MissingPunchIds.Of(TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000bbbb")), Employee, Day(Wednesday), PunchTypeCode.ClockOut, punch),
            MissingPunchIds.Of(Tenant, EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a2")), Day(Wednesday), PunchTypeCode.ClockOut, punch),
            MissingPunchIds.Of(Tenant, Employee, Day("2027-03-11"), PunchTypeCode.ClockOut, punch),
            MissingPunchIds.Of(Tenant, Employee, Day(Wednesday), PunchTypeCode.BreakEnd, punch),
            MissingPunchIds.Of(Tenant, Employee, Day(Wednesday), PunchTypeCode.ClockOut, Guid.Parse("0199c000-0000-7000-8000-000000000102")),
        }.ShouldAllBe(other => other != id);
    }

    [Fact]
    public void RN_025_a_workday_still_open_lacks_nothing_and_from_its_deadline_on_it_lacks_its_exit_and_the_end_of_its_break()
    {
        var entry = In($"{Wednesday}T09:00");
        var meal = BreakStart($"{Wednesday}T14:00");
        var days = Week(Wednesday, Wednesday, (Wednesday, Shift));

        MissingPunches.Standing(Date(Calculate(days, At($"{Wednesday}T21:59"), entry, meal))).ShouldBeEmpty();

        MissingPunches.Standing(Date(Calculate(days, At($"{Wednesday}T22:00"), entry, meal))).ShouldBe([
            (MissingPunchIds.Of(Tenant, Employee, Day(Wednesday), PunchTypeCode.BreakEnd, meal.PunchId), PunchTypeCode.BreakEnd),
            (MissingPunchIds.Of(Tenant, Employee, Day(Wednesday), PunchTypeCode.ClockOut, entry.PunchId), PunchTypeCode.ClockOut),
        ]);
    }

    [Fact]
    public void RN_025_c_an_exit_without_its_entry_lacks_its_entry_at_once_and_an_exempt_workday_lacks_nothing()
    {
        var exit = Out($"{Wednesday}T18:00");
        var days = Week(Wednesday, Wednesday, (Wednesday, Shift));

        MissingPunches.Standing(Date(Calculate(days, At($"{Wednesday}T18:01"), exit))).ShouldBe([
            (MissingPunchIds.Of(Tenant, Employee, Day(Wednesday), PunchTypeCode.ClockIn, exit.PunchId), PunchTypeCode.ClockIn),
        ]);

        var exempt = days.Select(static day => day with { Exempt = true }).ToList();
        MissingPunches.Standing(Date(Calculate(exempt, At($"{Wednesday}T23:00"), exit))).ShouldBeEmpty();
    }

    [Fact]
    public void RN_025_a_missing_exit_is_filled_only_when_its_entry_starts_a_segment_that_has_its_exit()
    {
        var entry = In($"{Wednesday}T09:00");
        var days = Week(Wednesday, Wednesday, (Wednesday, Shift));
        var row = Row(PunchTypeCode.ClockOut, entry.PunchId);

        // The exit synced late: the segment of the entry has its exit, which is the punch that filled it.
        var exit = Out($"{Wednesday}T18:00");
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T23:00"), entry, exit)), row).ShouldNotBeNull().PunchId.ShouldBe(exit.PunchId);

        // The entry is still there without its exit (the row stands), the workday is open again, or the entry left the date: nothing filled it.
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T23:00"), entry)), row).ShouldBeNull();
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T12:00"), entry)), row).ShouldBeNull();
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T23:00"), In($"{Wednesday}T09:05"), Out($"{Wednesday}T18:00"))), row).ShouldBeNull();
        MissingPunches.FilledBy(Date([]), row).ShouldBeNull();

        // An earlier entry synced late and starts the segment instead (RN-022 leaves this one out of sequence): the exit is still missing, about the
        // other entry. And the date became exempt (RN-241): nothing is missing, and nothing filled it either.
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T23:00"), In($"{Wednesday}T08:00"), entry)), row).ShouldBeNull();
        var exempt = days.Select(static day => day with { Exempt = true }).ToList();
        MissingPunches.FilledBy(Date(Calculate(exempt, At($"{Wednesday}T23:00"), entry)), row).ShouldBeNull();
    }

    [Fact]
    public void RN_025_b_a_missing_end_of_break_is_filled_by_its_end_or_by_the_exit_that_closed_it()
    {
        var entry = In($"{Wednesday}T09:00");
        var meal = BreakStart($"{Wednesday}T14:00");
        var days = Week(Wednesday, Wednesday, (Wednesday, Shift));
        var row = Row(PunchTypeCode.BreakEnd, meal.PunchId);

        var end = BreakEnd($"{Wednesday}T15:00");
        var exit = Out($"{Wednesday}T18:00");
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T23:00"), entry, meal, end)), row).ShouldNotBeNull().PunchId.ShouldBe(end.PunchId);
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T23:00"), entry, meal, exit)), row).ShouldNotBeNull().PunchId
            .ShouldBe(exit.PunchId, "RN-022: the exit closes the break (ClosedByClockOut)");
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T23:00"), entry, meal)), row).ShouldBeNull("the break is still open");
    }

    [Fact]
    public void RN_025_an_exit_without_its_entry_is_filled_by_an_entry_that_synced_late()
    {
        var exit = Out($"{Wednesday}T18:00");
        var days = Week(Wednesday, Wednesday, (Wednesday, Shift));

        var entry = In($"{Wednesday}T09:00");
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T19:00"), entry, exit)), Row(PunchTypeCode.ClockIn, exit.PunchId))
            .ShouldNotBeNull().PunchId.ShouldBe(entry.PunchId);
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T19:00"), exit)), Row(PunchTypeCode.ClockIn, exit.PunchId)).ShouldBeNull();
    }

    [Fact]
    public void RN_025_the_punch_that_fills_a_missing_punch_says_whether_a_correction_added_or_changed_it()
    {
        // RN-025: a missing punch is resolved by an accepted AddPunch or by a late punch; the recalculation tells them apart by the flag Corrected of the
        // punch that filled it (RN-162), which the punches in force of TimeTracking carry (part 19j).
        var entry = In($"{Wednesday}T09:00");
        var days = Week(Wednesday, Wednesday, (Wednesday, Shift));
        var row = Row(PunchTypeCode.ClockOut, entry.PunchId);
        var added = Punch(PunchTypeCode.ClockOut, $"{Wednesday}T18:00", corrected: true, disputed: true);
        var filled = MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T23:00"), entry, added)), row).ShouldNotBeNull();
        (filled.PunchId, filled.Corrected).ShouldBe((added.PunchId, true));
        var late = Out($"{Wednesday}T18:00");
        MissingPunches.FilledBy(Date(Calculate(days, At($"{Wednesday}T23:00"), entry, late)), row).ShouldNotBeNull().Corrected.ShouldBeFalse();
    }

    [Fact]
    public void RN_022_a_missing_punch_moves_to_the_earlier_punch_that_synced_late_and_took_the_place_of_its_own()
    {
        var days = Week(Wednesday, Wednesday, (Wednesday, Shift));

        // An entry without its exit, and an earlier entry that synced late: this one starts the segment, so the exit is missing about it.
        var entry = In($"{Wednesday}T09:00");
        var earlier = In($"{Wednesday}T08:00");
        MissingPunches.MovedTo(Date(Calculate(days, At($"{Wednesday}T23:00"), earlier, entry)), Row(PunchTypeCode.ClockOut, entry.PunchId))
            .ShouldBe(MissingPunchIds.Of(Tenant, Employee, Day(Wednesday), PunchTypeCode.ClockOut, earlier.PunchId));

        // An exit without its entry, and an earlier exit within duplicate_window_seconds (RN-023): the entry is missing about the earlier one.
        var exit = Out($"{Wednesday}T18:00:30");
        var first = Out($"{Wednesday}T18:00");
        MissingPunches.MovedTo(Date(Calculate(days, At($"{Wednesday}T19:00"), first, exit)), Row(PunchTypeCode.ClockIn, exit.PunchId))
            .ShouldBe(MissingPunchIds.Of(Tenant, Employee, Day(Wednesday), PunchTypeCode.ClockIn, first.PunchId));

        // Its punch left the date, the workday lacks nothing else of that type, or the date became exempt: it moves nowhere.
        var row = Row(PunchTypeCode.ClockOut, entry.PunchId);
        MissingPunches.MovedTo(Date([]), row).ShouldBeNull();
        MissingPunches.MovedTo(Date(Calculate(days, At($"{Wednesday}T23:00"), entry, Out($"{Wednesday}T18:00"))), row).ShouldBeNull();
        var exempt = days.Select(static day => day with { Exempt = true }).ToList();
        MissingPunches.MovedTo(Date(Calculate(exempt, At($"{Wednesday}T23:00"), earlier, entry)), row).ShouldBeNull();
    }

    private static MissingPunchesOfDate Date(IReadOnlyList<WorkdayResult> workdays) =>
        new(Tenant, Employee, Day(Wednesday), [.. workdays.Where(static workday => workday.WorkdayDate == Day(Wednesday))]);

    private static MissingPunchRecord Row(PunchTypeCode missing, Guid punch) => new()
    {
        Id = MissingPunchIds.Of(Tenant, Employee, Day(Wednesday), missing, punch),
        EmployeeId = Employee,
        WorkdayDate = new DateOnly(2027, 3, 10),
        MissingType = missing.ToString(),
        Status = AttendanceVocabulary.Open,
    };
}
