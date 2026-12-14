using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Scheduling.Contracts;

/// <summary>The work mode of a day (RN-140): where it is worked. Never hybrid: a hybrid mode becomes, each day, what its calendar says.</summary>
public enum DayMode
{
    /// <summary>At the work site.</summary>
    OnSite,

    /// <summary>Remote (art. 330-A).</summary>
    Remote,

    /// <summary>In the field, away from a fixed place.</summary>
    Field,
}

/// <summary>Where the mode of a day comes from (RN-140 without trips or exceptions of a day, which come with BLK-F2-006).</summary>
public enum DayModeSource
{
    /// <summary>No base mode is in force: on site (<c>SUPUESTO</c> of BLK-F1-004 part 4e-1).</summary>
    NoAssignment,

    /// <summary>The base mode in force, which is not hybrid.</summary>
    Assignment,

    /// <summary>A hybrid base mode, and the calendar of the worker in force that day.</summary>
    EmployeePattern,

    /// <summary>A hybrid base mode, and the calendar of a team of the worker in force that day.</summary>
    TeamPattern,

    /// <summary>A hybrid base mode, and the calendar it names, of a team the worker is not a member of that day.</summary>
    AssignedPattern,

    /// <summary>A hybrid base mode with no calendar in force that day: on site, a configuration to review.</summary>
    NoPatternInForce,
}

/// <summary>The context of a worker on a day (<see cref="ISchedulingQueries.GetDayContextAsync"/>).</summary>
/// <param name="Employee">The worker.</param>
/// <param name="Date">The day (<c>WorkdayDate</c>).</param>
/// <param name="ReferenceZone">The zone that governs the day (RN-002) and in which its scheduled hours are converted (RN-003).</param>
/// <param name="WorkMode">The work mode of the day (RN-140).</param>
/// <param name="Schedule">The effective schedule of the day (RN-040).</param>
public sealed record DayContext(EmployeeId Employee, LocalDate Date, ReferenceZoneOfDay ReferenceZone, WorkModeOfDay WorkMode, ScheduleOfDay Schedule);

/// <summary>The reference zone of a day (RN-002 without trips, which come with BLK-F2-006).</summary>
/// <param name="TimeZone">The IANA name of the zone (tzdb).</param>
/// <param name="MissingTeleworkLocation">
/// Whether the day is remote and the worker has no telework location in force, so the zone is that of the work site of the adscription (RN-002: "si no
/// existe → zona del centro + alerta <c>MissingTeleworkLocation</c>").
/// </param>
public sealed record ReferenceZoneOfDay(string TimeZone, bool MissingTeleworkLocation);

/// <summary>The work mode of a worker on a day (RN-140 without trips or exceptions).</summary>
/// <param name="Mode">The mode of the day.</param>
/// <param name="Source">Where it comes from.</param>
/// <param name="WorkModeAssignmentId">The base mode in force (06 ENT-WorkModeAssignment); null without one.</param>
/// <param name="BaseMode">Its mode (<c>OnSite</c>, <c>Remote</c>, <c>Hybrid</c> or <c>Field</c>); null without one.</param>
/// <param name="HybridPatternId">The hybrid calendar that gave the day (06 ENT-HybridPattern); null when none did.</param>
/// <param name="AmbiguousTeams">Whether that calendar won among those of several teams of the worker by the tie-break: a configuration to review.</param>
public sealed record WorkModeOfDay(DayMode Mode, DayModeSource Source, Guid? WorkModeAssignmentId, string? BaseMode, Guid? HybridPatternId, bool AmbiguousTeams);

/// <summary>The effective schedule of a worker on a day (RN-040), with its kind (RN-041) and its holidays (RN-048).</summary>
/// <param name="Kind">Its kind (RN-041).</param>
/// <param name="IsHoliday">Whether a mandatory rest day applies (RN-041 <c>IsHoliday</c>): also on a <see cref="DayKind.RestDay"/>, which stays a rest day.</param>
/// <param name="DesignatedToWork">
/// Whether the worker is designated to work on that holiday (art. 75): only by a change of shift of the day that designates it (<see cref="Override"/>), and
/// then the day is evaluated as a programmed one (RN-041).
/// </param>
/// <param name="Assignment">
/// The assignment and version of RN-040 step 2; null when none applies (step 3). With a change of shift (<see cref="Override"/>), the assignment it
/// replaces on that day: <see cref="WorkScheduleId"/> and <see cref="VersionId"/> say what governs the day.
/// </param>
/// <param name="Holidays">The mandatory rest days that apply, national first and then by calendar.</param>
/// <param name="Scheduled">
/// The scheduled hours: only on a <see cref="DayKind.Workday"/> of a fixed, weekly or flexible schedule (<see cref="ScheduledHours.Flexible"/>), a shift of
/// a rotation or of a change of shift (also on a <see cref="DayKind.RestDay"/>, which stays a rest day: the work on it is rest day work), or a holiday a
/// change of shift designates to be worked; null otherwise.
/// </param>
/// <param name="Classification">The classification of the scheduled hours (RN-045) with the values in force on the day; null without them.</param>
public sealed record ScheduleOfDay(
    DayKind Kind,
    bool IsHoliday,
    bool DesignatedToWork,
    ScheduleAssignmentOfDay? Assignment,
    IReadOnlyList<HolidayOfDay> Holidays,
    ScheduledHours? Scheduled,
    WorkdayClassification? Classification)
{
    /// <summary>
    /// The change of shift of the day (RN-040 step 1; 06 ENT-ShiftOverride; BLK-F2-003 part 3f), which wins over <see cref="Assignment"/>; null without
    /// one.
    /// </summary>
    public ShiftOverrideOfDay? Override { get; init; }

    /// <summary>
    /// Whether the day is "sin horario" (RN-044): no change of shift and no assignment govern it, or the template assigned is <c>Unscheduled</c>. Entries
    /// and exits are recorded and <c>W_d</c> computed, without lateness, early exits, automatic absences or reminders of entry.
    /// </summary>
    public bool Unscheduled => Override is null && (Assignment is null || Assignment.Unscheduled);

    /// <summary>The template that governs the day: the one of the change of shift, if any (null for rest), or the one of <see cref="Assignment"/>.</summary>
    public Guid? WorkScheduleId => Override is { } change ? change.WorkScheduleId : Assignment?.WorkScheduleId;

    /// <summary>
    /// The version that governs the day (<c>ScheduleVersionId</c> of the workday): the one of the change of shift, if any (null for rest), or the one of
    /// <see cref="Assignment"/>.
    /// </summary>
    public Guid? VersionId => Override is { } change ? change.VersionId : Assignment?.VersionId;
}

/// <summary>
/// The change of shift of a worker on a day (RN-040 step 1; 06 ENT-ShiftOverride; BLK-F2-003 part 3f): the shift of a day of a version of a template, or
/// rest, instead of what the assignment says, and whether it designates a holiday to be worked (art. 75).
/// </summary>
/// <param name="OverrideId">The change (06 ENT-ShiftOverride).</param>
/// <param name="WorkScheduleId">The template of the shift; null for rest.</param>
/// <param name="VersionId">The version of the shift; null for rest.</param>
/// <param name="VersionNumber">Its number; null for rest.</param>
/// <param name="TemplateKind">The kind of its template: <c>Fixed</c> or <c>WeeklyVariable</c>; null for rest.</param>
/// <param name="IsHolidayWorkDesignation">Whether it designates a holiday of the day to be worked (06 <c>IsHolidayWorkDesignation</c>).</param>
public sealed record ShiftOverrideOfDay(
    Guid OverrideId, Guid? WorkScheduleId, Guid? VersionId, int? VersionNumber, string? TemplateKind, bool IsHolidayWorkDesignation);

/// <summary>
/// The assignment of schedule that governs a day (RN-040 step 2) and the version of its template in force on it or, for an assignment of a rotation
/// (BLK-F2-003 part 3e), the version the position of the day names (RN-042).
/// </summary>
/// <param name="AssignmentId">The assignment (06 ENT-ScheduleAssignment).</param>
/// <param name="Level">Its level.</param>
/// <param name="TargetId">Its target; null for the whole tenant.</param>
/// <param name="Ambiguous">
/// Whether it won by the tie-break among the assignments of several teams, or of several groups of policies with the same priority (RN-220): a
/// configuration to review.
/// </param>
/// <param name="WorkScheduleId">The template (06 ENT-WorkSchedule); null on a rest position of a rotation.</param>
/// <param name="VersionId">
/// The version of the template in force on the day (<c>ScheduleVersionId</c> of the workday) or, with a rotation, the version of the shift of the day; null on
/// a rest position of a rotation.
/// </param>
/// <param name="VersionNumber">Its number; null on a rest position of a rotation.</param>
/// <param name="Unscheduled">Whether the template is <c>Unscheduled</c> (RN-044); never with a rotation.</param>
/// <param name="TemplateKind">
/// The kind of the template (06 ENT-WorkSchedule <c>Kind</c>): <c>Fixed</c>, <c>WeeklyVariable</c>, <c>Flexible</c> or <c>Unscheduled</c>; with a rotation,
/// the kind of the template of the shift of the day, and null on a rest position. The <c>ScheduleKind</c> of the daily fact (04 §2.2; BLK-F1-032 part
/// 32b-1) reads it, or <c>Rotating</c> with <see cref="ShiftRotationId"/>.
/// </param>
public sealed record ScheduleAssignmentOfDay(
    Guid AssignmentId,
    ScheduleAssignmentTarget Level,
    Guid? TargetId,
    bool Ambiguous,
    Guid? WorkScheduleId,
    Guid? VersionId,
    int? VersionNumber,
    bool Unscheduled,
    string? TemplateKind)
{
    /// <summary>The rotation of the assignment (06 ENT-ShiftRotation); null for an assignment of a template.</summary>
    public Guid? ShiftRotationId { get; init; }

    /// <summary>The crew of the rotation the worker follows (06 <c>ShiftRotationCrew.CrewCode</c>); null for an assignment of a template.</summary>
    public string? CrewCode { get; init; }

    /// <summary>The position of the cycle on the day, RN-042 <c>pos(d)</c> from 0; null for an assignment of a template.</summary>
    public int? RotationPosition { get; init; }
}

/// <summary>A mandatory rest day that applies to the worker on a day (RN-048), with where it comes from.</summary>
/// <param name="Source"><c>National</c> (art. 74, from the catalogue) or <c>Calendar</c>.</param>
/// <param name="Kind"><c>Statutory</c>, <c>Election</c>, <c>Company</c>, <c>Cct</c> or <c>ElectionLocal</c>.</param>
/// <param name="Key">The key of the catalogue (<c>holiday.new_year</c>…), for a day of art. 74.</param>
/// <param name="HolidayCalendarId">The calendar (06 ENT-HolidayCalendar), for a day of a calendar or a local election it includes.</param>
public sealed record HolidayOfDay(string Source, string Kind, string? Key, Guid? HolidayCalendarId);

/// <summary>
/// The scheduled hours of a day in its reference zone, as UTC instants (RN-003). For a flexible day (<see cref="Flexible"/>; RN-043, BLK-F2-003 part 3g),
/// <c>SUPUESTO</c> 43 of the note of the block: its one segment is the span in which it may be worked, from the start of the band to the end of the day of
/// whoever enters at the end of the band and works the target; what RN-045 classifies is the target from the start of the band.
/// </summary>
/// <param name="Segments">The scheduled segments, in order; for a flexible day, the one span in which it may be worked.</param>
/// <param name="DeductedBreaks">The parts of the segments taken by the breaks that do not count, in order; for a flexible day, of what RN-045 classifies.</param>
/// <param name="Effective">
/// The segments minus those breaks: the intervals RN-045 classifies; for a flexible day, the target from the start of the band (<c>SUPUESTO</c> 10 and 24).
/// </param>
/// <param name="Scheduled">
/// <c>S_d</c> = Σ segments − breaks that do not count, in real time (differences of UTC instants); for a flexible day, <c>T_d</c>, or <c>L_d</c> with a
/// weekly target (RN-043).
/// </param>
/// <param name="Continuous">Whether the day is a continuous shift (art. 63, <c>ContinuousShift</c>); never a flexible day (<c>SUPUESTO</c> 41).</param>
public sealed record ScheduledHours(
    IReadOnlyList<Interval> Segments, IReadOnlyList<Interval> DeductedBreaks, IReadOnlyList<Interval> Effective, Duration Scheduled, bool Continuous)
{
    /// <summary><c>ExpectedStart</c> (RN-060): the start of the first segment; for a flexible day, <c>LateRef</c> (RN-043), the reference of lateness.</summary>
    public Instant ExpectedStart => Flexible?.LateRef ?? Segments[0].Start;

    /// <summary>
    /// <c>ExpectedEnd</c>: the end of the last segment, which bounds the association of a punch (RN-004) and the open workday (RN-005); for a flexible
    /// day, the end of its span.
    /// </summary>
    public Instant ExpectedEnd => Segments[^1].End;

    /// <summary><c>ExpectedEndOrdinary</c> (RN-060): the end of the last segment; none for a flexible day, which has no early exit.</summary>
    public Instant? ExpectedEndOrdinary => Flexible is null ? Segments[^1].End : null;

    /// <summary>The band and the reference of lateness of a flexible day (RN-043); null for a fixed or weekly schedule.</summary>
    public FlexibleHours? Flexible { get; init; }

    /// <summary>
    /// The breaks of the schedule on that day (RN-026), in the order of the template, each with its window placed in the reference zone (RN-003): the
    /// calculation of the workday (BLK-F1-017) matches the breaks punched against them and does not place the windows again.
    /// </summary>
    public IReadOnlyList<ScheduledBreakOfDay> Breaks { get; init; } = [];
}

/// <summary>What a day of a flexible schedule has of its own (RN-043), as UTC instants (RN-003).</summary>
/// <param name="Band">The band of entry <c>[BandStart, BandEnd]</c>.</param>
/// <param name="LateRef"><c>LateRef = CoreStart ?? BandEnd</c>: the <c>ExpectedStart</c> of the day (RN-060) and the reference of lateness (RN-061).</param>
public sealed record FlexibleHours(Interval Band, Instant LateRef);

/// <summary>A break of the schedule of a day (RN-026), with its window as UTC instants (RN-003).</summary>
/// <param name="Type">Its type.</param>
/// <param name="Window">Its window: each wall-clock minute of the template converted in the reference zone of the day, as the segments are.</param>
/// <param name="Expected">Its expected minutes (<c>expectedMinutes</c>).</param>
/// <param name="PunchRequired">Whether the worker punches it (<c>punchRequired</c>).</param>
/// <param name="Computable">Whether it counts as time worked by the template (<c>computable</c>); a nursing break always counts (RN-026).</param>
public sealed record ScheduledBreakOfDay(BreakTypeCode Type, Interval Window, Duration Expected, bool PunchRequired, bool Computable);
