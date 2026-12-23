using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Auditing;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Rotations;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Scheduling.Overrides;

/// <summary>A change of shift of a worker on one date (RF-TUR-003 CA2, RN-040 step 1).</summary>
/// <param name="Author">Who decides it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>ShiftOverride.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Draft">The change.</param>
internal sealed record CreateShiftOverrideCommand(UserId Author, EmployeeScope Scope, Guid EmployeeId, ShiftOverrideDraft Draft) : ICommand<ShiftOverrideView>;

/// <summary>The changes of shift of a worker by date, by pages of a cursor.</summary>
/// <param name="Scope">The organizational scope of the caller with <c>ShiftOverride.View</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="From">The first day (<c>yyyy-MM-dd</c>, included, 07 §1.5); none for no lower bound.</param>
/// <param name="To">The last day (<c>yyyy-MM-dd</c>, included); none for no upper bound.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListShiftOverridesQuery(EmployeeScope Scope, Guid EmployeeId, string? From, string? To, int? Limit, string? Cursor)
    : IQuery<ShiftOverridePage>;

/// <summary>The shape of a change of shift, its worker and what it names; never the values in the messages.</summary>
internal static class OverrideRules
{
    /// <summary>The longest reason (06 <c>Reason</c> nvc(200)).</summary>
    public const int ReasonMaxLength = 200;

    private const string DateFormat = "va en formato AAAA-MM-DD, entre 1900 y 9998";

    public static List<Error> Errors(ShiftOverrideDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta la sobrescritura: el día y lo que programa.")];
        }

        List<Error> errors = [];
        if (ScheduleRules.Date(draft.WorkdayDate) is null)
        {
            errors.Add(Invalid("workdayDate", $"La fecha {DateFormat}."));
        }

        RotationPosition? day = null;
        if (draft.Definition is not { } definition || definition.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            errors.Add(Invalid("definition", "Falta lo que programa el día: \"Rest\" o un turno con \"workScheduleVersionId\" y \"day\"."));
        }
        else
        {
            var reading = ShiftOverrideJson.Read(definition, "definition");
            day = reading.Day;
            errors.AddRange(reading.Errors.Select(static error => Invalid(error.Path, error.Message)));
        }

        if (draft.IsHolidayWorkDesignation == true && day is { IsRest: true })
        {
            errors.Add(Invalid("isHolidayWorkDesignation", "Solo un turno designa un festivo para laborarlo (art. 75): un descanso no lo designa."));
        }

        if (draft.Reason is { } reason && (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > ReasonMaxLength || reason.Any(char.IsControl)))
        {
            errors.Add(Invalid("reason", "El motivo tiene de 1 a 200 caracteres, sin saltos de línea; si no hay, se omite."));
        }

        return errors;
    }

    public static List<Error> Errors(ListShiftOverridesQuery query)
    {
        List<Error> errors = [];
        var from = query.From is null ? null : ScheduleRules.Date(query.From);
        var to = query.To is null ? null : ScheduleRules.Date(query.To);
        if (query.From is not null && from is null)
        {
            errors.Add(Invalid("from", $"La fecha {DateFormat}."));
        }

        if (query.To is not null && to is null)
        {
            errors.Add(Invalid("to", $"La fecha {DateFormat}."));
        }
        else if (from is { } first && to is { } last && last < first)
        {
            errors.Add(Invalid("to", "El último día del rango es el primero o uno posterior (07 §1.5: from y to incluyentes)."));
        }

        if (query.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (query.Cursor is not null && Cursor(query.Cursor, ListShiftOverridesHandler.Filters(query)) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }

    /// <summary>The day and the id of the last row of the previous page, or null when the cursor is not one of this list.</summary>
    public static (DateOnly WorkdayDate, Guid Id)? Cursor(string? cursor, string filters) =>
        NameCursor.Decode(cursor, filters) is { } after && ScheduleRules.Date(after.Name) is { } date ? (date.ToDateOnly(), after.Id) : null;

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    /// <summary>
    /// The 404 of a worker that does not exist in the tenant or is outside the scope of the caller: 07 §1.3 and §2.2 ("acceso a un recurso fuera del
    /// alcance → 404"), so a manager does not learn whether a worker of another team exists.
    /// </summary>
    public static Error EmployeeNotFound() => Error.NotFound(ErrorCodes.NotFound, "El trabajador no existe.");

    /// <summary>The 404 of a version of a template that does not exist in the tenant (07 §2.4: one of another tenant does not exist here).</summary>
    public static Error VersionNotFound() => Error.NotFound(ErrorCodes.NotFound, "La versión de plantilla del turno no existe.");

    /// <summary>The 409 of a second change of the same worker and day (<c>PA-F2-003-5</c>, conservative choice).</summary>
    public static Error Exists() => Error.Conflict(
        OverrideVocabulary.DuplicateShiftOverride,
        "El trabajador ya tiene una sobrescritura de turno ese día: una sobrescritura no se reemplaza ni se deshace; consulta GET /employees/{employeeId}/shift-overrides.");

    /// <summary>The worker exists in the tenant and is within the scope of the caller; 404 otherwise, in both cases.</summary>
    public static async Task<Error?> EmployeeErrorAsync(
        IOrganizationQueries organization, IEmployeeScopeFilter scopeFilter, EmployeeScope scope, Guid employeeId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(scope);
        if (employeeId == Guid.Empty)
        {
            // The empty UUID names no worker, and EmployeeId.From refuses it: the same 404, never a 500.
            return EmployeeNotFound();
        }

        var employee = EmployeeId.From(employeeId);
        return await organization.EmployeeExistsAsync(employee, cancellationToken).ConfigureAwait(false)
            && await scope.IncludesAsync(employee, scopeFilter, cancellationToken).ConfigureAwait(false)
                ? null
                : EmployeeNotFound();
    }

    /// <summary>
    /// The version a shift names, read in the tenant of the request (<see cref="RotationRules.VersionsAsync"/>), and the day of it: 404 when the version
    /// does not exist in the tenant; 400 on <c>definition.workScheduleVersionId</c> when its template is not of fixed or weekly hours or is inactive, and on
    /// <c>definition.day</c> when the version does not work that day. <c>SUPUESTO</c> of part 3f: the same rule as a shift of a rotation (part 3e); the
    /// version may be closed, because the change names the version, not the template.
    /// </summary>
    public static async Task<Result<(ShiftVersion Version, DayDefinition Day)>> ShiftAsync(
        SchedulingDbContext context, RotationShift shift, CancellationToken cancellationToken)
    {
        var versions = await RotationRules.VersionsAsync(context, [RotationPosition.Of(shift.WorkScheduleVersionId, shift.Day)], cancellationToken)
            .ConfigureAwait(false);
        if (!versions.TryGetValue(shift.WorkScheduleVersionId, out var version))
        {
            return VersionNotFound();
        }

        if (version.Kind is not (ScheduleVocabulary.Fixed or ScheduleVocabulary.WeeklyVariable))
        {
            return Invalid("definition.workScheduleVersionId", "El turno es un día de una plantilla fija (Fixed) o semanal variable (WeeklyVariable).");
        }

        if (version.Status != ScheduleVocabulary.Active)
        {
            return Invalid("definition.workScheduleVersionId", "La plantilla de esa versión está inactiva: usa una activa.");
        }

        return RotationRules.Definitions(versions)[version.Id].Days.TryGetValue(shift.Day, out var day)
            ? (version, day)
            : Invalid("definition.day", "Esa versión no trabaja ese día: elige un día con tramos en la versión.");
    }

    public static ShiftOverrideView View(ShiftOverride change, IReadOnlyList<ScheduleWarning>? warnings)
    {
        ArgumentNullException.ThrowIfNull(change);
        using var document = JsonDocument.Parse(change.DefinitionJson);
        return new ShiftOverrideView(
            change.Id,
            change.EmployeeId,
            ScheduleRules.Text(LocalDate.FromDateOnly(change.WorkdayDate)),
            document.RootElement.Clone(),
            change.IsHolidayWorkDesignation,
            change.Reason,
            warnings is null ? null : [.. warnings.Select(ScheduleRules.View)]);
    }
}

internal sealed class CreateShiftOverrideValidator : IValidator<CreateShiftOverrideCommand>
{
    public IReadOnlyList<Error> Validate(CreateShiftOverrideCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return OverrideRules.Errors(instance.Draft);
    }
}

internal sealed class ListShiftOverridesValidator : IValidator<ListShiftOverridesQuery>
{
    public IReadOnlyList<Error> Validate(ListShiftOverridesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return OverrideRules.Errors(instance);
    }
}

/// <summary>
/// Writes a change of shift of a worker of the scope on one date (RF-TUR-003 CA2: it applies only that day and is audited), after checking the version it
/// names, the holiday it designates and RN-047, and audits it with that validation.
/// <list type="bullet">
/// <item>The day is one on which the worker is placed (a labour relation and an adscription in force): RN-040 has no day for them otherwise. <c>SUPUESTO</c>
/// of part 3f: it may be in the past, as an assignment (RN-223 recalculates from a change of schedule); the closed periods of RF-TUR-010 CA2 and RN-224
/// come with the pay periods.</item>
/// <item>Art. 75: <c>isHolidayWorkDesignation</c> goes only on a day of mandatory rest of the worker (RN-048, the holidays of the effective day), and a shift
/// on such a day needs it (400 otherwise): a shift on a holiday without the designation would schedule nothing (RN-041).</item>
/// <item>RN-047 (<see cref="ScheduleWarnings.OfOverride"/>) with the legal values in force on the day, decided as an assignment of a rotation without the
/// levels it reaches (<see cref="ScheduleActions.Decide"/> with none): every finding warns and is saved only with <c>acceptWarnings</c> (D14). The policy
/// of the worker (<c>P.Attendance.schedule_excess_action</c>) is not read yet (a gap of the note).</item>
/// <item>The rules of minors (part 3i, <see cref="MinorChecks.OverrideAsync"/>): a change that programs for a worker under 18 what art. 177 and 178 forbid
/// is refused (422 <c>ScheduleViolatesLaw</c>), with or without <c>acceptWarnings</c>.</item>
/// <item>A second change of the same day is a 409 (<c>PA-F2-003-5</c>): checked first, and by the unique key when two arrive at once.</item>
/// </list>
/// No integration event: 07 §5.2 has none for a change of shift and nothing consumes the one of the assignments yet (ADR-IMP-008); a gap of the note.
/// </summary>
internal sealed class CreateShiftOverrideHandler(
    SchedulingDbContext context,
    IOrganizationQueries organization,
    IEmployeeScopeFilter scopeFilter,
    EffectiveSchedules schedules,
    MinorChecks minorChecks,
    ILegalParameters legal,
    IAuditTrail audit,
    TimeProvider timeProvider) : ICommandHandler<CreateShiftOverrideCommand, ShiftOverrideView>
{
    public async Task<Result<ShiftOverrideView>> Handle(CreateShiftOverrideCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await OverrideRules.EmployeeErrorAsync(organization, scopeFilter, command.Scope, command.EmployeeId, cancellationToken).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        var draft = command.Draft;
        var date = ScheduleRules.Date(draft.WorkdayDate)!.Value;
        var day = ShiftOverrideJson.Read(draft.Definition!.Value, "definition").Day!.Value;
        var designation = draft.IsHolidayWorkDesignation == true;
        ShiftVersion? version = null;
        DayDefinition? shift = null;
        if (day.Shift is { } named)
        {
            var checkedShift = await OverrideRules.ShiftAsync(context, named, cancellationToken).ConfigureAwait(false);
            if (checkedShift.IsFailure)
            {
                return checkedShift.Error!;
            }

            (version, shift) = checkedShift.Value;
        }

        var employeeId = command.EmployeeId;
        var workdayDate = date.ToDateOnly();
        if (await context.ShiftOverrides.AnyAsync(row => row.EmployeeId == employeeId && row.WorkdayDate == workdayDate, cancellationToken).ConfigureAwait(false))
        {
            return OverrideRules.Exists();
        }

        // The six days on each side hold the calendar week of the day and any run of seven days through it (RN-047, art. 59 and 69).
        var (first, last) = (date.PlusDays(-6), date.PlusDays(6));
        if (await ScheduleRules.PeriodsAsync(legal, first, last, cancellationToken).ConfigureAwait(false) is not { } periods)
        {
            return ScheduleRules.CatalogueGap("workdayDate");
        }

        var days = await schedules.GetDaysAsync(EmployeeId.From(employeeId), first, last, null, cancellationToken).ConfigureAwait(false);
        if (days.SingleOrDefault(effective => effective.Date == date) is not { } unchanged)
        {
            return OverrideRules.Invalid("workdayDate", "El trabajador no tiene relación laboral y adscripción vigentes ese día: elige un día en que las tenga.");
        }

        if (designation && !unchanged.IsHoliday)
        {
            return OverrideRules.Invalid("isHolidayWorkDesignation", "Ese día no es de descanso obligatorio para el trabajador: no hay festivo que designar (art. 75).");
        }

        if (shift is not null && unchanged.IsHoliday && !designation)
        {
            return OverrideRules.Invalid(
                "isHolidayWorkDesignation",
                "Ese día es de descanso obligatorio para el trabajador: un turno en él lo designa para laborarlo (art. 75). Envía isHolidayWorkDesignation en true o programa descanso.");
        }

        var now = timeProvider.GetUtcNow();
        var id = Guid.CreateVersion7(now);
        var rules = await schedules.RulesAsync(date, cancellationToken).ConfigureAwait(false);
        var changed = EffectiveDays.Override(
            unchanged, new DayOverride(id, version?.WorkScheduleId, version?.Id, version?.VersionNumber, version?.Kind, designation), shift, rules);
        // Part 3i: what the change programs for a minor that art. 177 and 178 forbid is refused before any warning, whatever acceptWarnings says.
        if (await minorChecks.OverrideAsync(EmployeeId.From(employeeId), first, last, days, changed, cancellationToken).ConfigureAwait(false) is { } forbidden)
        {
            return forbidden;
        }

        var limits = periods.Last(limits => limits.From <= date);
        var decision = ScheduleActions.Decide(ScheduleWarnings.OfOverride(changed, days, shift, rules.WeekStart, limits), []);
        if (decision.IsBlocked)
        {
            throw new InvalidOperationException("The warnings of a change of shift are decided without levels reached, so they never block (part 3b).");
        }

        if (decision.Warnings.Count > 0 && draft.AcceptWarnings != true)
        {
            return ScheduleRules.WarningsNotAccepted(decision.Warnings);
        }

        var change = new ShiftOverride
        {
            Id = id,
            EmployeeId = employeeId,
            WorkdayDate = workdayDate,
            DefinitionJson = ShiftOverrideJson.Canonical(day),
            IsHolidayWorkDesignation = designation,
            Reason = draft.Reason?.Trim(),
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.ShiftOverrides.Add(change);
        var changes = SchedulingAudit.ShiftOverride.Changes(context.Entry(change));
        changes.AddRange(SchedulingAudit.Validation(date, date, decision.Warnings, command.Author));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (ScheduleRules.IsDuplicateKey(exception))
        {
            return OverrideRules.Exists();
        }

        await audit.RecordAsync(SchedulingAudit.Actions.ShiftOverrideCreated, SchedulingAudit.Entities.ShiftOverride, change.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return OverrideRules.View(change, decision.Warnings);
    }
}

/// <summary>The changes of shift of a worker of the scope by day and id, within the days asked for (07 §1.5: <c>from</c> and <c>to</c> included).</summary>
internal sealed class ListShiftOverridesHandler(SchedulingDbContext context, IOrganizationQueries organization, IEmployeeScopeFilter scopeFilter)
    : IQueryHandler<ListShiftOverridesQuery, ShiftOverridePage>
{
    /// <summary>The filters of the list, as its cursor keeps them: the worker is one of them, so a cursor of another worker is refused.</summary>
    public static string Filters(ListShiftOverridesQuery query) =>
        "employeeId=" + query.EmployeeId.ToString("N") + (query.From is { } from ? "&from=" + from : "") + (query.To is { } to ? "&to=" + to : "");

    public async Task<Result<ShiftOverridePage>> Handle(ListShiftOverridesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await OverrideRules.EmployeeErrorAsync(organization, scopeFilter, query.Scope, query.EmployeeId, cancellationToken).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        var rows = context.ShiftOverrides.AsNoTracking().Where(row => row.EmployeeId == query.EmployeeId);
        if (query.From is not null)
        {
            var from = ScheduleRules.Date(query.From)!.Value.ToDateOnly();
            rows = rows.Where(row => row.WorkdayDate >= from);
        }

        if (query.To is not null)
        {
            var to = ScheduleRules.Date(query.To)!.Value.ToDateOnly();
            rows = rows.Where(row => row.WorkdayDate <= to);
        }

        var filters = Filters(query);
        if (OverrideRules.Cursor(query.Cursor, filters) is { } after)
        {
            var (afterDate, afterId) = after;
            rows = rows.Where(row => row.WorkdayDate > afterDate || (row.WorkdayDate == afterDate && row.Id > afterId));
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var page = await rows.OrderBy(static row => row.WorkdayDate).ThenBy(static row => row.Id).Take(limit + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit
            ? new NameCursor(ScheduleRules.Text(LocalDate.FromDateOnly(items[^1].WorkdayDate)), items[^1].Id).Encode(filters)
            : null;
        return new ShiftOverridePage([.. items.Select(static change => OverrideRules.View(change, null))], next);
    }
}
