using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Attendance.Tests.Attendance;

/// <summary>
/// The values of the attendance of a date that come from its schedule, its policies and its zone (04 §2.2, MET-005; BLK-F1-032 part 32b-1): the kind of
/// schedule from the kind of the template (or <c>Rotating</c> with a rotation, BLK-F2-003 part 3e), the local minute of the expected start, the end of the date and the tolerance of "sin registrar".
/// </summary>
public sealed class AttendanceDaysTests
{
    private static readonly DateTimeZone Tijuana = DateTimeZoneProviders.Tzdb["America/Tijuana"];

    private static readonly DateTimeZone MexicoCity = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    [Theory]
    [InlineData("Fixed", "Fixed")]
    [InlineData("WeeklyVariable", "Fixed")]
    [InlineData("Flexible", "Flexible")]
    public void The_kind_of_schedule_comes_from_the_kind_of_its_template(string template, string expected)
    {
        AttendanceDays.ScheduleKind(Schedule(template)).ShouldBe(expected);
    }

    [Fact]
    public void RN_044_without_an_assignment_or_with_a_template_without_schedule_it_is_None()
    {
        AttendanceDays.ScheduleKind(new ScheduleOfDay(DayKind.Workday, false, false, null, [], null, null)).ShouldBe(AttendanceDays.None);
        AttendanceDays.ScheduleKind(Schedule("Unscheduled", unscheduled: true)).ShouldBe(AttendanceDays.None);
    }

    [Fact]
    public void An_assignment_of_a_rotation_is_Rotating_on_a_shift_and_on_a_rest_position()
    {
        var id = Guid.Parse("0199c000-0000-7000-8000-0000000000b2");
        var shift = new ScheduleAssignmentOfDay(id, ScheduleAssignmentTarget.Team, id, false, id, id, 1, false, "Fixed")
        {
            ShiftRotationId = id, CrewCode = "B", RotationPosition = 14,
        };
        var rest = new ScheduleAssignmentOfDay(id, ScheduleAssignmentTarget.Team, id, false, null, null, null, false, null)
        {
            ShiftRotationId = id, CrewCode = "B", RotationPosition = 19,
        };

        AttendanceDays.ScheduleKind(new ScheduleOfDay(DayKind.Workday, false, false, shift, [], null, null)).ShouldBe(AttendanceDays.Rotating);
        AttendanceDays.ScheduleKind(new ScheduleOfDay(DayKind.RestDay, false, false, rest, [], null, null)).ShouldBe(AttendanceDays.Rotating);
    }

    [Fact]
    public void RN_040_a_day_with_a_change_of_shift_is_Fixed_and_governed_by_its_template_or_Rotating_within_a_rotation()
    {
        // BLK-F2-003 part 3f: the change wins over a flexible template, over a template without schedule and over no assignment at all (RN-040 step 1).
        var template = Guid.Parse("0199c000-0000-7000-8000-0000000000c1");
        var version = Guid.Parse("0199c000-0000-7000-8000-0000000000c2");
        var shift = new ShiftOverrideOfDay(Guid.Parse("0199c000-0000-7000-8000-0000000000c3"), template, version, 2, "WeeklyVariable", false);
        var rest = new ShiftOverrideOfDay(Guid.Parse("0199c000-0000-7000-8000-0000000000c4"), null, null, null, null, false);

        var flexible = Schedule("Flexible") with { Override = shift };
        AttendanceDays.ScheduleKind(flexible).ShouldBe(AttendanceDays.Fixed);
        flexible.WorkScheduleId.ShouldBe(template, "the template of the change, not the one of the assignment it replaces");
        flexible.VersionId.ShouldBe(version);
        flexible.Unscheduled.ShouldBeFalse();

        var unscheduled = Schedule("Unscheduled", unscheduled: true) with { Override = rest };
        AttendanceDays.ScheduleKind(unscheduled).ShouldBe(AttendanceDays.Fixed);
        unscheduled.Unscheduled.ShouldBeFalse("a day given rest by a change is not a day without schedule (RN-044)");
        unscheduled.WorkScheduleId.ShouldBeNull();
        unscheduled.VersionId.ShouldBeNull();

        var none = new ScheduleOfDay(DayKind.Workday, false, false, null, [], null, null) { Override = shift };
        AttendanceDays.ScheduleKind(none).ShouldBe(AttendanceDays.Fixed);
        none.WorkScheduleId.ShouldBe(template);

        var id = Guid.Parse("0199c000-0000-7000-8000-0000000000b2");
        var rotation = new ScheduleAssignmentOfDay(id, ScheduleAssignmentTarget.Team, id, false, id, id, 1, false, "Fixed")
        {
            ShiftRotationId = id, CrewCode = "B", RotationPosition = 14,
        };
        var changedShift = new ScheduleOfDay(DayKind.NonWorkingDay, false, false, rotation, [], null, null) { Override = rest };
        AttendanceDays.ScheduleKind(changedShift).ShouldBe(AttendanceDays.Rotating);
        changedShift.VersionId.ShouldBeNull("rest replaces the shift of the rotation on that day");

        Schedule("Fixed").WorkScheduleId.ShouldBe(Guid.Parse("0199c000-0000-7000-8000-0000000000b1"), "without a change, the template of the assignment");
    }

    [Fact]
    public void A_template_of_a_kind_06_does_not_have_is_refused()
    {
        Should.Throw<InvalidOperationException>(() => AttendanceDays.ScheduleKind(Schedule("Rotating")));
    }

    [Fact]
    public void The_local_minute_of_the_expected_start_is_the_one_of_the_zone_of_the_date_on_both_sides_of_a_change_of_time()
    {
        AttendanceDays.LocalMinute(Instant.FromUtc(2027, 3, 10, 15, 0), MexicoCity).ShouldBe(540);
        AttendanceDays.LocalMinute(Instant.FromUtc(2027, 3, 12, 17, 0), Tijuana).ShouldBe(540, "09:00 PST is 17:00Z");
        AttendanceDays.LocalMinute(Instant.FromUtc(2027, 3, 15, 16, 30), Tijuana).ShouldBe(570, "09:30 PDT is 16:30Z");
        AttendanceDays.LocalMinute(Instant.FromUtc(2027, 3, 11, 5, 59), MexicoCity).ShouldBe(1439);
    }

    [Fact]
    public void The_end_of_a_date_is_the_start_of_the_next_one_in_its_zone_and_the_day_of_the_change_of_time_lasts_23_hours()
    {
        AttendanceDays.EndOf(new LocalDate(2027, 3, 10), "America/Mexico_City").ShouldBe(Instant.FromUtc(2027, 3, 11, 6, 0));
        AttendanceDays.EndOf(new LocalDate(2027, 3, 13), "America/Tijuana").ShouldBe(Instant.FromUtc(2027, 3, 14, 8, 0));
        AttendanceDays.EndOf(new LocalDate(2027, 3, 14), "America/Tijuana").ShouldBe(Instant.FromUtc(2027, 3, 15, 7, 0));
    }

    [Fact]
    public void MET_005_the_tolerance_of_the_entry_wins_over_the_reminder_even_when_it_is_zero_and_without_policies_there_is_none()
    {
        AttendanceDays.RegistrationGrace(Policies(Duration.FromMinutes(5), Duration.FromMinutes(10))).ShouldBe(5);
        AttendanceDays.RegistrationGrace(Policies(Duration.Zero, Duration.FromMinutes(10))).ShouldBe(0, "a tolerance of zero is a policy, not its absence");
        AttendanceDays.RegistrationGrace(Policies(null, Duration.FromMinutes(10))).ShouldBe(10, "grace_in_minutes ?? reminder_in_minutes");
        AttendanceDays.RegistrationGrace(null).ShouldBeNull();
    }

    private static ScheduleOfDay Schedule(string templateKind, bool unscheduled = false)
    {
        var id = Guid.Parse("0199c000-0000-7000-8000-0000000000b1");
        var assignment = new ScheduleAssignmentOfDay(id, ScheduleAssignmentTarget.Employee, id, false, id, id, 1, unscheduled, templateKind);
        return new ScheduleOfDay(DayKind.Workday, false, false, assignment, [], null, null);
    }

    private static WorkdayPolicies Policies(Duration? graceIn, Duration reminderIn) => new(
        Duration.FromMinutes(240), Duration.FromHours(6), Duration.FromHours(4), Duration.FromHours(16), Duration.FromSeconds(60), Duration.Zero, true,
        graceIn, reminderIn, Duration.FromDays(2));
}
