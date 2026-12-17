using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Rotations;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Scheduling.Holidays.HolidayVocabulary;

namespace Jornada.Modules.Scheduling.Schedules;

/// <summary>
/// The effective schedule of a worker (RN-040, RN-041, RN-044, RN-048), read from the assignments, the templates, the holidays and the catalogue in the
/// tenant of the scope, and from where Organization places the worker each day. Internal to the module: <see cref="ISchedulingQueries.GetDayContextAsync"/>
/// gives it to the other modules with the work mode and the reference zone of the day.
/// </summary>
internal sealed class EffectiveSchedules(SchedulingDbContext context, IOrganizationQueries organization, IMinorWorkers minors, ILegalParameters legal)
{
    /// <summary>The most days one call resolves: a leap year.</summary>
    public const int MaxDays = 366;

    /// <summary>The effective day of <paramref name="employee"/> on <paramref name="date"/>, or null when they are not placed that day (<see cref="GetDaysAsync"/>).</summary>
    /// <param name="employee">The worker.</param>
    /// <param name="date">The day.</param>
    /// <param name="zone">The reference zone; null for the zone of the work site of the adscription in force on the day (RN-002 on site).</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public async Task<EffectiveDay?> GetDayAsync(EmployeeId employee, LocalDate date, DateTimeZone? zone, CancellationToken cancellationToken) =>
        (await GetDaysAsync(employee, date, date, zone, cancellationToken).ConfigureAwait(false)).SingleOrDefault();

    /// <summary>
    /// The effective days of <paramref name="employee"/> from <paramref name="first"/> to <paramref name="last"/>, both included, on which they are placed: a
    /// labour relation and an adscription in force. The days before the hire date, after the termination date or of a worker of another tenant are left
    /// out (an id of another tenant is not a worker here: row-level security).
    /// <list type="number">
    /// <item>RN-040 step 1: the change of shift of the day (06 ENT-ShiftOverride; BLK-F2-003 part 3f) wins over the assignments, rotations included
    /// (RN-042: "las sobrescrituras por fecha prevalecen"), on top of the day that steps 2 and 3 give (<see cref="EffectiveDays.Override"/>).</item>
    /// <item>Step 2: the assignment of <see cref="AssignmentPrecedence.Choose"/> among those of the worker, their groups of policies, their teams, their
    /// work site and their employer in force on each day, and of the whole tenant; then the version of its template in force on the day or, for an
    /// assignment of a rotation (BLK-F2-003 part 3e), the shift or the rest of the position of the day for the offset of its crew (RN-042).</item>
    /// <item>Step 3: without one, "sin horario" (RN-044).</item>
    /// </list>
    /// The holidays of a day (RN-048) are the national ones of art. 74 and those of the active calendars of the whole tenant, of the employer of the labour
    /// relation and of the work site of the adscription in force that day, with the local elections their calendars include.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day; at most <see cref="MaxDays"/> days in all.</param>
    /// <param name="zone">The reference zone of every day; null for the zone of the work site of the adscription in force on each day (RN-002 on site).</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <exception cref="InvalidOperationException">The catalogue lacks a value a scheduled day needs, or the stored data breaks a rule of the module.</exception>
    public async Task<IReadOnlyList<EffectiveDay>> GetDaysAsync(
        EmployeeId employee, LocalDate first, LocalDate last, DateTimeZone? zone, CancellationToken cancellationToken)
    {
        CheckRange(first, last);
        var placements = await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false);
        return placements is null ? [] : await GetDaysAsync(employee, placements, first, last, zone, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <see cref="GetDaysAsync(EmployeeId, LocalDate, LocalDate, DateTimeZone?, CancellationToken)"/> with the placements of the worker already read from
    /// Organization, so that <see cref="SchedulingQueries"/> reads them once for the mode and the schedule of a day.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="placements">Their placements (<c>IOrganizationQueries.GetEmployeePlacementsAsync</c>).</param>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day; at most <see cref="MaxDays"/> days in all.</param>
    /// <param name="zone">The reference zone of every day; null for the zone of the work site of the adscription in force on each day.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public async Task<IReadOnlyList<EffectiveDay>> GetDaysAsync(
        EmployeeId employee, EmployeePlacements placements, LocalDate first, LocalDate last, DateTimeZone? zone, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(placements);
        CheckRange(first, last);
        var days = Days(first, last)
            .Select(date => (Date: date, Employment: placements.EmploymentOn(date), Adscription: placements.AdscriptionOn(date)))
            .Where(static day => day.Employment is not null && day.Adscription is not null)
            .Select(day => (day.Date, Worker: new WorkerOnDate(
                employee.Value,
                [.. placements.TeamsOn(day.Date).Select(static team => team.TeamId)],
                day.Adscription!.WorkSiteId,
                day.Employment!.EmployerId,
                [.. placements.PolicyGroupsOn(day.Date).Select(static group => new PolicyGroupOnDate(group.PolicyGroupId, group.Priority))]),
                Zone: zone ?? JornadaTzdb.Provider[day.Adscription.TimeZone]))
            .ToList();
        if (days.Count == 0)
        {
            return [];
        }

        var candidates = await CandidatesAsync(days.Select(static day => day.Worker).ToList(), first, last, cancellationToken).ConfigureAwait(false);
        var chosen = days.ToDictionary(static day => day.Date, day => AssignmentPrecedence.Choose(candidates, day.Worker, day.Date));
        var templates = await TemplatesAsync(
                chosen.Values.OfType<ChosenAssignment>().Select(static choice => choice.Assignment.WorkScheduleId).OfType<Guid>(), cancellationToken)
            .ConfigureAwait(false);
        var rotations = await RotationsAsync(
                chosen.Values.OfType<ChosenAssignment>().Select(static choice => choice.Assignment.ShiftRotationId).OfType<Guid>(), cancellationToken)
            .ConfigureAwait(false);
        var holidays = new HolidayIndex(await CalendarDaysAsync(days.Select(static day => day.Worker).ToList(), first, last, cancellationToken).ConfigureAwait(false));

        List<EffectiveDay> result = [];
        Minor? minor = null;
        foreach (var (date, worker, dayZone) in days)
        {
            var dayHolidays = await holidays.OnAsync(legal, date, worker, cancellationToken).ConfigureAwait(false);
            if (chosen[date] is { Assignment.ShiftRotationId: { } rotationId } rotationChoice)
            {
                result.Add(await RotationDayAsync(date, dayZone, rotationChoice, rotations[rotationId], dayHolidays, cancellationToken).ConfigureAwait(false));
                continue;
            }

            DaySchedule? schedule = null;
            ScheduleDefinition? definition = null;
            FlexibleSchedule? flexible = null;
            if (chosen[date] is { } choice)
            {
                var template = templates[choice.Assignment.WorkScheduleId!.Value];
                var version = template.Versions.SingleOrDefault(version => version.Covers(date))
                    ?? throw new InvalidOperationException(
                        $"The template {template.Id} has no version in force on {date:yyyy-MM-dd}: an assignment never starts before its first version (part 4d-1).");
                schedule = new DaySchedule(
                    choice.Assignment.Id,
                    choice.Assignment.Level,
                    choice.Assignment.TargetId,
                    choice.Ambiguous,
                    template.Id,
                    version.Id,
                    version.Number,
                    template.Unscheduled,
                    template.Kind);
                definition = version.Definition;
                flexible = version.Flexible;
            }

            if (flexible is not null)
            {
                // BLK-F2-003 part 3g: a flexible day also needs the daily maxima and the values that classify it (SUPUESTO 42).
                var limits = await ScheduleRules.LimitsAsync(legal, date, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"The catalogue lacks a value of a flexible schedule in force on {date:yyyy-MM-dd}: the scheduled day cannot be resolved.");

                // Part 3i: S_d of a weekly target is at most minors_u16_daily_max_hours while the worker is under 16 (RN-043, RN-046), read once per call.
                minor ??= new Minor((await minors.ListAsync(WorkerReach.Employee, employee.Value, new DateInterval(first, last), cancellationToken).ConfigureAwait(false))
                    .SingleOrDefault());
                var cap = minor.Worker?.IsUnder16(date) == true ? await Under16DailyMaxAsync(date, cancellationToken).ConfigureAwait(false) : (Duration?)null;
                result.Add(EffectiveDays.Resolve(
                    date, dayZone, schedule!, flexible, dayHolidays, await RulesAsync(date, cancellationToken).ConfigureAwait(false), limits, cap));
                continue;
            }

            var rules = definition is null ? null : await RulesAsync(date, cancellationToken).ConfigureAwait(false);
            result.Add(EffectiveDays.Resolve(date, dayZone, schedule, definition, dayHolidays, rules));
        }

        // RN-040 step 1, on top of steps 2 and 3 of each day that has a change of shift.
        var overrides = await OverridesAsync(employee, first, last, cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < result.Count; index++)
        {
            if (overrides.TryGetValue(result[index].Date, out var change))
            {
                result[index] = await OverrideAsync(result[index], change.Override, change.Shift, cancellationToken).ConfigureAwait(false);
            }
        }

        return result;
    }

    /// <summary>RN-040 step 1 on a day (<see cref="EffectiveDays.Override"/>), with the legal values of its date.</summary>
    private async Task<EffectiveDay> OverrideAsync(EffectiveDay day, DayOverride change, DayDefinition? shift, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(day);
        var rules = shift is null ? null : await RulesAsync(day.Date, cancellationToken).ConfigureAwait(false);
        return EffectiveDays.Override(day, change, shift, rules);
    }

    /// <summary>
    /// The changes of shift of the worker in the range (06 ENT-ShiftOverride, read in the tenant of the request), each with the version and the day of its
    /// shift: a version never changes and was checked when the change was saved (part 3f).
    /// </summary>
    private async Task<Dictionary<LocalDate, (DayOverride Override, DayDefinition? Shift)>> OverridesAsync(
        EmployeeId employee, LocalDate first, LocalDate last, CancellationToken cancellationToken)
    {
        var from = first.ToDateOnly();
        var to = last.ToDateOnly();
        var rows = await context.ShiftOverrides.AsNoTracking()
            .Where(row => row.EmployeeId == employee.Value && row.WorkdayDate >= from && row.WorkdayDate <= to)
            .Select(static row => new { row.Id, row.WorkdayDate, row.DefinitionJson, row.IsHolidayWorkDesignation })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return [];
        }

        var changes = rows.Select(static row => (Row: row, Day: ShiftOverrideJson.Parse(row.DefinitionJson))).ToList();
        var versions = await RotationRules.VersionsAsync(context, changes.Select(static change => change.Day), cancellationToken).ConfigureAwait(false);
        var definitions = RotationRules.Definitions(versions);
        return changes.ToDictionary(
            static change => LocalDate.FromDateOnly(change.Row.WorkdayDate),
            change =>
            {
                if (change.Day.Shift is not { } shift)
                {
                    return (new DayOverride(change.Row.Id, null, null, null, null, change.Row.IsHolidayWorkDesignation), (DayDefinition?)null);
                }

                if (!versions.TryGetValue(shift.WorkScheduleVersionId, out var version) || !definitions[version.Id].Days.TryGetValue(shift.Day, out var day))
                {
                    throw new InvalidOperationException(
                        $"The change of shift {change.Row.Id} names a version that is not in the tenant or a day it does not work: it was checked when saved (part 3f).");
                }

                return (
                    new DayOverride(change.Row.Id, version.WorkScheduleId, version.Id, version.VersionNumber, version.Kind, change.Row.IsHolidayWorkDesignation),
                    (DayDefinition?)day);
            });
    }

    /// <summary>
    /// The effective day of a worker whose chosen assignment is of a rotation (part 3e): the position of the day for the offset of the crew (RN-042) and
    /// the kind and the shift of <see cref="EffectiveDays.Resolve(LocalDate, DateTimeZone, DaySchedule, ShiftRotationCycle, int, IReadOnlyDictionary{Guid, ScheduleDefinition}, IReadOnlyList{DayHoliday}, DayRules)"/>.
    /// </summary>
    private async Task<EffectiveDay> RotationDayAsync(
        LocalDate date, DateTimeZone zone, ChosenAssignment choice, Rotation rotation, IReadOnlyList<DayHoliday> holidays, CancellationToken cancellationToken)
    {
        var crew = choice.Assignment.CrewCode
            ?? throw new InvalidOperationException($"The assignment {choice.Assignment.Id} of a rotation has no crew: it is required when assigned (part 3e).");
        var offset = rotation.Offsets.TryGetValue(crew, out var value)
            ? value
            : throw new InvalidOperationException($"The rotation {rotation.Id} has no crew of the assignment {choice.Assignment.Id}: a crew is never removed (part 3e).");
        var position = rotation.Cycle.PositionOn(date, offset);
        var version = rotation.Cycle.Positions[position].Shift is { } shift ? rotation.Versions[shift.WorkScheduleVersionId] : null;
        var schedule = new DaySchedule(
            choice.Assignment.Id,
            choice.Assignment.Level,
            choice.Assignment.TargetId,
            choice.Ambiguous,
            version?.WorkScheduleId,
            version?.Id,
            version?.VersionNumber,
            false,
            version?.Kind)
        {
            ShiftRotationId = rotation.Id,
            CrewCode = crew,
            RotationPosition = position,
        };
        var rules = await RulesAsync(date, cancellationToken).ConfigureAwait(false);
        return EffectiveDays.Resolve(date, zone, schedule, rotation.Cycle, offset, rotation.Definitions, holidays, rules);
    }

    private static void CheckRange(LocalDate first, LocalDate last)
    {
        if (last < first || Period.DaysBetween(first, last) + 1 > MaxDays)
        {
            throw new ArgumentOutOfRangeException(nameof(last), last, $"The range goes from the first day to a later one, {MaxDays} days at most.");
        }
    }

    private static IEnumerable<LocalDate> Days(LocalDate first, LocalDate last)
    {
        for (var date = first; date <= last; date = date.PlusDays(1))
        {
            yield return date;
        }
    }

    /// <summary>
    /// The assignments of templates and of rotations that overlap the range and name the worker, one of their groups of policies, teams, work sites or
    /// employers, or the tenant.
    /// </summary>
    private async Task<List<AssignmentCandidate>> CandidatesAsync(List<WorkerOnDate> workers, LocalDate first, LocalDate last, CancellationToken cancellationToken)
    {
        var employee = workers[0].EmployeeId;
        List<Guid?> groups = [.. workers.SelectMany(static worker => worker.PolicyGroups).Select(static group => (Guid?)group.GroupId).Distinct()];
        List<Guid?> teams = [.. workers.SelectMany(static worker => worker.TeamIds).Distinct().Select(static id => (Guid?)id)];
        List<Guid?> sites = [.. workers.Select(static worker => (Guid?)worker.WorkSiteId).Distinct()];
        List<Guid?> employers = [.. workers.Select(static worker => (Guid?)worker.EmployerId).Distinct()];
        var from = first.ToDateOnly();
        var to = last.ToDateOnly();
        var rows = await context.ScheduleAssignments.AsNoTracking()
            .Where(row => row.ValidFrom <= to && (row.ValidTo == null || row.ValidTo > from)
                && ((row.TargetType == nameof(ScheduleAssignmentTarget.Employee) && row.TargetId == employee)
                    || (row.TargetType == nameof(ScheduleAssignmentTarget.PolicyGroup) && groups.Contains(row.TargetId))
                    || (row.TargetType == nameof(ScheduleAssignmentTarget.Team) && teams.Contains(row.TargetId))
                    || (row.TargetType == nameof(ScheduleAssignmentTarget.WorkSite) && sites.Contains(row.TargetId))
                    || (row.TargetType == nameof(ScheduleAssignmentTarget.Employer) && employers.Contains(row.TargetId))
                    || row.TargetType == nameof(ScheduleAssignmentTarget.Tenant)))
            .Select(static row => new { row.Id, row.TargetType, row.TargetId, row.WorkScheduleId, row.ShiftRotationId, row.CrewCode, row.ValidFrom, row.ValidTo })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return
        [
            .. rows.Select(static row => new AssignmentCandidate(
                row.Id,
                Enum.Parse<ScheduleAssignmentTarget>(row.TargetType),
                row.TargetId,
                row.WorkScheduleId,
                LocalDate.FromDateOnly(row.ValidFrom),
                row.ValidTo is { } end ? LocalDate.FromDateOnly(end) : null,
                row.ShiftRotationId,
                row.CrewCode)),
        ];
    }

    /// <summary>
    /// The templates chosen on some day, with all their versions and each definition read once: by <see cref="ScheduleDefinitionJson"/>, or by
    /// <see cref="FlexibleScheduleJson"/> for a <c>Flexible</c> template (part 3g); none for an <c>Unscheduled</c> one.
    /// </summary>
    private async Task<Dictionary<Guid, Template>> TemplatesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        var kinds = await context.WorkSchedules.AsNoTracking()
            .Where(row => wanted.Contains(row.Id))
            .ToDictionaryAsync(static row => row.Id, static row => row.Kind, cancellationToken)
            .ConfigureAwait(false);
        var versions = (await context.WorkScheduleVersions.AsNoTracking()
                .Where(row => wanted.Contains(row.WorkScheduleId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToLookup(static row => row.WorkScheduleId);
        return wanted.ToDictionary(static id => id, id =>
        {
            var kind = kinds[id];
            return new Template(id, kind, [.. versions[id].Select(row => new TemplateVersion(
                row.Id,
                row.VersionNumber,
                LocalDate.FromDateOnly(row.ValidFrom),
                row.ValidTo is { } end ? LocalDate.FromDateOnly(end) : null,
                kind is ScheduleVocabulary.Unscheduled or ScheduleVocabulary.Flexible ? null : Definition(id, row.DefinitionJson),
                kind == ScheduleVocabulary.Flexible ? Flexible(id, row.DefinitionJson) : null))]);
        });
    }

    /// <summary>
    /// The rotations chosen on some day, each with its cycle, the offset of each crew and the definition of each version its shifts name, read in the tenant
    /// of the request (row-level security and the filter of EF).
    /// </summary>
    private async Task<Dictionary<Guid, Rotation>> RotationsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        var rows = await context.ShiftRotations.AsNoTracking()
            .Where(row => wanted.Contains(row.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var crews = (await context.ShiftRotationCrews.AsNoTracking()
                .Where(row => wanted.Contains(row.ShiftRotationId))
                .Select(static row => new { row.ShiftRotationId, row.CrewCode, row.OffsetDays })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToLookup(static row => row.ShiftRotationId);
        var cycles = rows.ToDictionary(static row => row.Id, RotationRules.Cycle);
        var versions = await RotationRules.VersionsAsync(context, cycles.Values.SelectMany(static cycle => cycle.Positions), cancellationToken).ConfigureAwait(false);
        var definitions = RotationRules.Definitions(versions);
        return wanted.ToDictionary(static id => id, id => new Rotation(
            id,
            cycles.TryGetValue(id, out var cycle)
                ? cycle
                : throw new InvalidOperationException($"The rotation {id} of an assignment is not in the tenant: an assignment names one of its own tenant (part 3e)."),
            crews[id].ToDictionary(static crew => crew.CrewCode, static crew => (int)crew.OffsetDays, StringComparer.Ordinal),
            versions,
            definitions));
    }

    private static ScheduleDefinition Definition(Guid template, string json) =>
        ScheduleDefinitionJson.Parse(json).Definition
        ?? throw new InvalidOperationException($"A version of the template {template} has a definition the module does not read: it was validated when saved (part 4b).");

    private static FlexibleSchedule Flexible(Guid template, string json) =>
        FlexibleScheduleJson.Parse(json).Schedule
        ?? throw new InvalidOperationException($"A version of the template {template} has a flexible definition the module does not read: it was validated when saved (part 3g).");

    /// <summary>The active calendars that can apply to the worker in the range (of the tenant, their employers and their work sites), with their days in it.</summary>
    private async Task<List<CalendarDays>> CalendarDaysAsync(List<WorkerOnDate> workers, LocalDate first, LocalDate last, CancellationToken cancellationToken)
    {
        List<Guid?> sites = [.. workers.Select(static worker => (Guid?)worker.WorkSiteId).Distinct()];
        List<Guid?> employers = [.. workers.Select(static worker => (Guid?)worker.EmployerId).Distinct()];
        var calendars = await context.HolidayCalendars.AsNoTracking()
            .Where(calendar => calendar.Status == Active
                && (calendar.ScopeType == TenantScope
                    || (calendar.ScopeType == WorkSiteScope && sites.Contains(calendar.ScopeId))
                    || (calendar.ScopeType == EmployerScope && employers.Contains(calendar.ScopeId))))
            .OrderBy(static calendar => calendar.Name)
            .ThenBy(static calendar => calendar.Id)
            .Select(static calendar => new { calendar.Id, calendar.ScopeType, calendar.ScopeId, calendar.IncludeStateElectionsFor })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var ids = calendars.Select(static calendar => calendar.Id).ToList();
        var from = first.ToDateOnly();
        var to = last.ToDateOnly();
        var entries = (await context.HolidayCalendarEntries.AsNoTracking()
                .Where(entry => ids.Contains(entry.HolidayCalendarId) && entry.HolidayDate >= from && entry.HolidayDate <= to)
                .Select(static entry => new { entry.HolidayCalendarId, entry.HolidayDate, entry.Kind })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToLookup(static entry => entry.HolidayCalendarId);
        return
        [
            .. calendars.Select(calendar => new CalendarDays(
                calendar.Id,
                calendar.ScopeType,
                calendar.ScopeId,
                calendar.IncludeStateElectionsFor,
                entries[calendar.Id].ToDictionary(static entry => LocalDate.FromDateOnly(entry.HolidayDate), static entry => entry.Kind))),
        ];
    }

    /// <summary>The values a scheduled day is resolved with, in force on its date.</summary>
    /// <exception cref="InvalidOperationException">The catalogue lacks one of them on that date.</exception>
    public async Task<DayRules> RulesAsync(LocalDate date, CancellationToken cancellationToken)
    {
        async Task<LegalParameterValue> Value(string key) =>
            await legal.GetAsync(key, date, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The catalogue has no {key} in force on {date:yyyy-MM-dd}: the scheduled day cannot be resolved.");

        return new DayRules(
            LegalValues.DayOfWeek(await Value(LegalParameterKeys.WeekStartDay).ConfigureAwait(false)),
            (int)LegalValues.Number(await Value(LegalParameterKeys.WeeklyRestDaysPer6Worked).ConfigureAwait(false)),
            NightWindow.FromParameter((await Value(LegalParameterKeys.ShiftWindowNight).ConfigureAwait(false)).Value),
            LegalValues.Hours(await Value(LegalParameterKeys.MixedNightThresholdHours).ConfigureAwait(false)));
    }

    /// <summary><c>minors_u16_daily_max_hours</c> in force on <paramref name="date"/> (RN-046; AI-01 §4, invariant 7).</summary>
    /// <exception cref="InvalidOperationException">The catalogue lacks it on that date.</exception>
    private async Task<Duration> Under16DailyMaxAsync(LocalDate date, CancellationToken cancellationToken) =>
        LegalValues.Hours(await legal.GetAsync(LegalParameterKeys.MinorsUnder16DailyMaxHours, date, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The catalogue has no {LegalParameterKeys.MinorsUnder16DailyMaxHours} in force on {date:yyyy-MM-dd}: the day of a worker under 16 cannot be resolved."));

    /// <summary>Whether the worker of a call is under 18 on some day of it, read once (<see cref="IMinorWorkers"/>): null when they are not.</summary>
    private sealed record Minor(MinorWorker? Worker);

    private sealed record Template(Guid Id, string Kind, IReadOnlyList<TemplateVersion> Versions)
    {
        public bool Unscheduled => Kind == ScheduleVocabulary.Unscheduled;
    }

    private sealed record TemplateVersion(Guid Id, int Number, LocalDate ValidFrom, LocalDate? ValidTo, ScheduleDefinition? Definition, FlexibleSchedule? Flexible)
    {
        public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
    }

    /// <summary>A rotation as the effective schedule reads it: its cycle, the offset of each crew, and the versions its shifts name with their definitions.</summary>
    private sealed record Rotation(
        Guid Id,
        ShiftRotationCycle Cycle,
        IReadOnlyDictionary<string, int> Offsets,
        IReadOnlyDictionary<Guid, ShiftVersion> Versions,
        IReadOnlyDictionary<Guid, ScheduleDefinition> Definitions);

    private sealed record CalendarDays(Guid Id, string ScopeType, Guid? ScopeId, string? IncludeStateElectionsFor, Dictionary<LocalDate, string> Entries);

    /// <summary>The holidays of each day of a worker, with the national days of art. 74 read once per year.</summary>
    private sealed class HolidayIndex(List<CalendarDays> calendars)
    {
        private readonly Dictionary<int, IReadOnlyList<StatutoryHoliday>> _statutory = [];

        public async Task<IReadOnlyList<DayHoliday>> OnAsync(ILegalParameters legal, LocalDate date, WorkerOnDate worker, CancellationToken cancellationToken)
        {
            if (!_statutory.TryGetValue(date.Year, out var year))
            {
                year = await legal.GetHolidaysAsync(date.Year, cancellationToken).ConfigureAwait(false);
                _statutory[date.Year] = year;
            }

            var statutory = year.Where(day => day.Date == date).ToList();
            List<DayHoliday> holidays =
            [
                .. statutory.Where(static day => day.StateCode is null)
                    .Select(static day => new DayHoliday(NationalSource, day.IsElection ? Election : Statutory, day.Key, null)),
            ];
            foreach (var calendar in calendars.Where(calendar => Applies(calendar, worker)))
            {
                if (calendar.Entries.TryGetValue(date, out var kind))
                {
                    holidays.Add(new DayHoliday(CalendarSource, kind, null, calendar.Id));
                }

                if (calendar.IncludeStateElectionsFor is { } state)
                {
                    holidays.AddRange(statutory
                        .Where(day => day.IsElection && day.StateCode == state)
                        .Select(day => new DayHoliday(CalendarSource, Election, day.Key, calendar.Id)));
                }
            }

            return holidays;
        }

        /// <summary>RN-048: a calendar of the tenant, or of the employer or the work site of the worker on that day.</summary>
        private static bool Applies(CalendarDays calendar, WorkerOnDate worker) => calendar.ScopeType switch
        {
            TenantScope => true,
            EmployerScope => calendar.ScopeId == worker.EmployerId,
            WorkSiteScope => calendar.ScopeId == worker.WorkSiteId,
            _ => false,
        };
    }
}
