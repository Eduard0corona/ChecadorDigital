using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// The shift of a position of a rotation (06 ENT-ShiftRotation <c>PositionsJson</c>: "<c>WorkScheduleVersionId</c> + día"): the day of the week of a
/// version of a template whose segments and breaks are worked on that position (a <c>Shift</c> of the glossary).
/// </summary>
/// <param name="WorkScheduleVersionId">The version of the template.</param>
/// <param name="Day">The day of the week of that version (<c>days.Mon</c>…) whose shift is worked.</param>
internal readonly record struct RotationShift(Guid WorkScheduleVersionId, IsoDayOfWeek Day);

/// <summary>A position of a rotation: a shift, or rest when <see cref="Shift"/> is null (RN-042: "<c>pos</c> indica turno o descanso").</summary>
/// <param name="Shift">The shift worked on the position; null for rest.</param>
internal readonly record struct RotationPosition(RotationShift? Shift)
{
    /// <summary>A rest position.</summary>
    public static RotationPosition Rest => default;

    /// <summary>Whether the position is rest.</summary>
    public bool IsRest => Shift is null;

    /// <summary>A position that works <paramref name="day"/> of <paramref name="versionId"/>.</summary>
    public static RotationPosition Of(Guid versionId, IsoDayOfWeek day) => new(new RotationShift(versionId, day));
}

/// <summary>
/// A cycle of shifts (glossary <c>ShiftRotation</c>; 06 ENT-ShiftRotation, RN-042, RF-TUR-003): a sequence of N days, each a shift or rest, anchored on
/// a date, that repeats forever in both directions. A crew (or a worker) follows it with an offset (06 <c>ShiftRotationCrew.OffsetDays</c>).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>SUPUESTO:</c> a cycle has from <see cref="MinLength"/> to <see cref="MaxLength"/> days and at least one shift: a cycle of one day, or one
/// without shifts, is a fixed schedule or no schedule, not a rotation; a cycle longer than a year is not a rotation of a plant or a store (06 keeps
/// <c>CycleLengthDays</c> as <c>smallint</c> without a range).</item>
/// <item><c>SUPUESTO:</c> an offset goes from 0 to N − 1, so each crew has one way to be written (the schema of part 3d keeps it so).</item>
/// <item>The cycle has no zone and no hours: the version and the day of each shift do (<see cref="DayDefinition"/>), and the effective schedule converts
/// them in the reference zone of the day (RN-040, RN-003; part 3e).</item>
/// </list>
/// </remarks>
internal sealed record ShiftRotationCycle
{
    /// <summary>The shortest cycle.</summary>
    public const int MinLength = 2;

    /// <summary>The longest cycle.</summary>
    public const int MaxLength = 366;

    /// <summary>The days of a calendar week, and what a window of <see cref="WindowsShortOfRest"/> spans (a fact of the calendar, not a legal value).</summary>
    private const int DaysPerWeek = 7;

    /// <summary>A cycle anchored on <paramref name="anchor"/> (position 0 of offset 0) with <paramref name="positions"/>, in order from position 0.</summary>
    public ShiftRotationCycle(LocalDate anchor, IReadOnlyList<RotationPosition> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);
        if (positions.Count is < MinLength or > MaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(positions), positions.Count, $"A cycle has from {MinLength} to {MaxLength} days.");
        }

        if (positions.All(static position => position.IsRest))
        {
            throw new ArgumentException("A cycle has at least one shift.", nameof(positions));
        }

        Anchor = anchor;
        Positions = [.. positions];
    }

    /// <summary>The date of position 0 for offset 0 (06 <c>AnchorDate</c>).</summary>
    public LocalDate Anchor { get; }

    /// <summary>The positions, from position 0 (06 <c>PositionsJson</c>).</summary>
    public IReadOnlyList<RotationPosition> Positions { get; }

    /// <summary>N, the days of the cycle (06 <c>CycleLengthDays</c>).</summary>
    public int Length => Positions.Count;

    /// <summary>
    /// RN-042: the position (index 0) on <paramref name="date"/> for <paramref name="offset"/>, <c>pos(d) = ((d − Anchor) + Offset) mod N</c>, always in
    /// <c>[0, N)</c>: before the anchor the cycle goes on backwards (<c>SUPUESTO</c>, as the hybrid calendars of 4e-1), so a date before the anchor has a
    /// position too.
    /// </summary>
    /// <param name="date">The day (<c>WorkdayDate</c>).</param>
    /// <param name="offset">The offset of the crew or of the worker, from 0 to N − 1.</param>
    public int PositionOn(LocalDate date, int offset)
    {
        CheckOffset(offset);
        var days = (long)Period.DaysBetween(Anchor, date) + offset;
        return (int)(((days % Length) + Length) % Length);
    }

    /// <summary>The shift or the rest of <paramref name="date"/> for <paramref name="offset"/> (RN-042).</summary>
    public RotationPosition On(LocalDate date, int offset) => Positions[PositionOn(date, offset)];

    /// <summary>
    /// The kind of <paramref name="date"/> without holidays for <paramref name="offset"/> (RN-041): a shift is a <see cref="DayKind.Workday"/>; of the rest
    /// days of its calendar week, the designated ones (<see cref="RestDays"/>) are <see cref="DayKind.RestDay"/> and the others
    /// <see cref="DayKind.NonWorkingDay"/>. The holidays come on top, as for a template (<see cref="EffectiveDays.Resolve"/>; part 3e).
    /// </summary>
    /// <param name="date">The day.</param>
    /// <param name="offset">The offset of the crew or of the worker.</param>
    /// <param name="weekStart">The first day of the week (<c>week_start_day</c>, RN-006).</param>
    /// <param name="restDaysPerWeek">The designated rest days a week needs (<c>weekly_rest_days_per_6_worked</c>).</param>
    public DayKind KindOf(LocalDate date, int offset, IsoDayOfWeek weekStart, int restDaysPerWeek)
    {
        WeeklyRest.CheckWeekStart(weekStart);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(restDaysPerWeek);
        return !On(date, offset).IsRest ? DayKind.Workday
            : RestDays(date, offset, weekStart, restDaysPerWeek).Contains(date) ? DayKind.RestDay
            : DayKind.NonWorkingDay;
    }

    /// <summary>
    /// The designated rest days of the calendar week that holds <paramref name="date"/> for <paramref name="offset"/> (RN-041, art. 69 and 71).
    /// <c>SUPUESTO:</c> in a rotation the week is the calendar week from <c>week_start_day</c> (RN-006), and its rest positions are designated as the free
    /// days of a weekly template (<see cref="WeeklyRest.Designate{T}"/>): Sunday first when it is rest, then the others in the order of the week, as many
    /// as <paramref name="restDaysPerWeek"/>; the other rest positions of the week are <see cref="DayKind.NonWorkingDay"/> (see the <c>PREGUNTA ABIERTA</c>
    /// of the note of the block on designating every rest position).
    /// </summary>
    /// <param name="date">A day of the week.</param>
    /// <param name="offset">The offset of the crew or of the worker.</param>
    /// <param name="weekStart">The first day of the week (<c>week_start_day</c>, RN-006).</param>
    /// <param name="restDaysPerWeek">The designated rest days a week needs (<c>weekly_rest_days_per_6_worked</c>).</param>
    public IReadOnlyList<LocalDate> RestDays(LocalDate date, int offset, IsoDayOfWeek weekStart, int restDaysPerWeek)
    {
        WeeklyRest.CheckWeekStart(weekStart);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(restDaysPerWeek);
        CheckOffset(offset);
        var first = date.With(DateAdjusters.PreviousOrSame(weekStart));
        var free = Enumerable.Range(0, DaysPerWeek).Select(first.PlusDays).Where(day => On(day, offset).IsRest).ToList();
        return WeeklyRest.Designate(free, static day => day.DayOfWeek, restDaysPerWeek);
    }

    /// <summary>
    /// The positions where seven days in a row of the cycle, from that position and across the end of the cycle, hold fewer than
    /// <paramref name="restDaysPerWeek"/> rest positions (RN-047, art. 69). Each one starts a run of such windows: the one before it holds enough rest, or
    /// it is position 0 when every window falls short. Empty when every seven days hold enough rest.
    /// </summary>
    /// <param name="restDaysPerWeek">The rest days that every seven days need (<c>weekly_rest_days_per_6_worked</c>).</param>
    public IReadOnlyList<(int Start, int RestDays)> WindowsShortOfRest(int restDaysPerWeek)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(restDaysPerWeek);
        var rest = Enumerable.Range(0, Length)
            .Select(start => Enumerable.Range(start, DaysPerWeek).Count(position => Positions[position % Length].IsRest))
            .ToArray();
        var shortOfRest = rest.Select(days => days < restDaysPerWeek).ToArray();
        if (shortOfRest.All(static isShort => isShort))
        {
            return [(0, rest[0])];
        }

        return [.. Enumerable.Range(0, Length)
            .Where(start => shortOfRest[start] && !shortOfRest[(start + Length - 1) % Length])
            .Select(start => (start, rest[start]))];
    }

    private void CheckOffset(int offset)
    {
        if (offset < 0 || offset >= Length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, $"An offset goes from 0 to {Length - 1}.");
        }
    }
}
