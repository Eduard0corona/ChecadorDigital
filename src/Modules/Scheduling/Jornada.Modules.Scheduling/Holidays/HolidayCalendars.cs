using System.Globalization;
using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Auditing;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;
using static Jornada.Modules.Scheduling.Holidays.HolidayVocabulary;

namespace Jornada.Modules.Scheduling.Holidays;

/// <summary>A new calendar of holidays, with its days (RF-TUR-009).</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="Draft">Its data.</param>
internal sealed record CreateHolidayCalendarCommand(UserId Author, EmployeeScope Scope, HolidayCalendarDraft Draft) : ICommand<HolidayCalendarView>;

/// <summary>Replaces the data of a calendar if it has not changed since the read of <paramref name="IfMatch"/>.</summary>
/// <param name="Author">Who changes it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="HolidayCalendarId">The calendar.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Edit">Its new data.</param>
internal sealed record UpdateHolidayCalendarCommand(UserId Author, EmployeeScope Scope, Guid HolidayCalendarId, string? IfMatch, HolidayCalendarEdit Edit)
    : ICommand<HolidayCalendarView>;

/// <summary>Replaces the days of a calendar if it has not changed since the read of <paramref name="IfMatch"/>.</summary>
/// <param name="Author">Who changes them.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="HolidayCalendarId">The calendar.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Draft">Every day it will have.</param>
internal sealed record ReplaceHolidayEntriesCommand(UserId Author, EmployeeScope Scope, Guid HolidayCalendarId, string? IfMatch, HolidayEntriesDraft Draft)
    : ICommand<HolidayCalendarView>;

/// <summary>One calendar with its days.</summary>
/// <param name="HolidayCalendarId">The calendar.</param>
internal sealed record GetHolidayCalendarQuery(Guid HolidayCalendarId) : IQuery<HolidayCalendarView>;

/// <summary>The calendars of the tenant by name, by pages of a cursor.</summary>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListHolidayCalendarsQuery(int? Limit, string? Cursor) : IQuery<HolidayCalendarPage>;

/// <summary>The shape of a calendar and of its days; never the values in the messages.</summary>
internal static partial class HolidayRules
{
    /// <summary>The longest name of a calendar (06: <c>nvc(200)</c>).</summary>
    public const int NameMaxLength = 200;

    /// <summary>The longest name of a day (06: <c>nvc(100)</c>).</summary>
    public const int EntryNameMaxLength = 100;

    /// <summary>The longest legal basis of a day (06: <c>nvc(200)</c>).</summary>
    public const int LegalBasisMaxLength = 200;

    /// <summary>The most days of a calendar. SUPUESTO: a calendar of several years of a company stays far below.</summary>
    public const int MaxEntries = 500;

    /// <summary>The first and the last year of a day, as the catalog of the platform reads them.</summary>
    public const int MinYear = 1970;

    /// <summary>The last year of a day.</summary>
    public const int MaxYear = 9998;

    private static readonly LocalDatePattern DateText = LocalDatePattern.Iso;

    public static List<Error> Errors(HolidayCalendarDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta el calendario de festivos.")];
        }

        List<Error> errors = [];
        CalendarErrors(errors, draft.Name, draft.ScopeType, draft.ScopeId, draft.IncludeStateElectionsFor);
        if (draft.Entries is not null)
        {
            EntryErrors(errors, draft.Entries);
        }

        return errors;
    }

    public static List<Error> Errors(HolidayCalendarEdit? edit)
    {
        if (edit is null)
        {
            return [Invalid("body", "Faltan los datos del calendario de festivos.")];
        }

        List<Error> errors = [];
        CalendarErrors(errors, edit.Name, edit.ScopeType, edit.ScopeId, edit.IncludeStateElectionsFor);
        if (edit.Status is null || !Statuses.Contains(edit.Status, StringComparer.Ordinal))
        {
            errors.Add(Invalid("status", "El estado es Active o Inactive."));
        }

        return errors;
    }

    public static List<Error> Errors(HolidayEntriesDraft? draft)
    {
        if (draft?.Entries is null)
        {
            return [Invalid("entries", "Faltan los días del calendario (una lista vacía los quita todos).")];
        }

        List<Error> errors = [];
        EntryErrors(errors, draft.Entries);
        return errors;
    }

    public static LocalDate? Date(string? text) =>
        text is not null && DateText.Parse(text) is { Success: true } parsed && parsed.Value.Year is >= MinYear and <= MaxYear ? parsed.Value : null;

    public static string Text(LocalDate date) => DateText.Format(date);

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "El calendario de festivos no existe.");

    /// <summary>
    /// The 403 of a caller whose scope is smaller than the tenant. SUPUESTO: as with the templates of schedule (part 4b), only a scope over the whole
    /// tenant creates or changes a calendar; a scoped human resources reads them.
    /// </summary>
    public static Error OutOfScope() =>
        Error.Forbidden(ErrorCodes.Forbidden, "Solo un alcance sobre toda la organización crea o cambia calendarios de festivos: puedes consultarlos.");

    /// <summary>The 412 of 07 §1.6: the calendar changed since the read whose ETag came in If-Match.</summary>
    public static Error Stale() =>
        Error.PreconditionFailed(ErrorCodes.ConcurrencyConflict, "El calendario cambió desde que lo consultaste: vuelve a leerlo y aplica el cambio sobre la versión nueva.");

    /// <summary>Compares the version of <paramref name="ifMatch"/> with the one read; null when they match (the save compares it once more).</summary>
    public static Error? Expect(HolidayCalendar calendar, string? ifMatch)
    {
        var expected = EntityTags.Parse(ifMatch);
        return expected is null || !expected.AsSpan().SequenceEqual(calendar.RowVersion) ? Stale() : null;
    }

    /// <summary>
    /// Whether the employer or the work site of a scope is one of the tenant: null when it is, or when the scope names none; otherwise 404 (07 §2.4: the
    /// id of another tenant does not exist here, through the row-level security of <c>org</c>).
    /// </summary>
    public static async Task<Error?> ScopeErrorAsync(IOrganizationQueries organization, string scopeType, Guid? scopeId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        if (scopeType == EmployerScope && !await organization.EmployerExistsAsync(scopeId!.Value, cancellationToken).ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "La razón social no existe.");
        }

        if (scopeType == WorkSiteScope && await organization.GetWorkSiteEmployersAsync(scopeId!.Value, cancellationToken).ConfigureAwait(false) is null)
        {
            return Error.NotFound(ErrorCodes.NotFound, "El centro de trabajo no existe.");
        }

        return null;
    }

    /// <summary>The rows of the days of a draft, for a calendar.</summary>
    public static HolidayCalendarEntry Entry(Guid id, Guid calendarId, HolidayEntryDraft draft) => new()
    {
        Id = id,
        HolidayCalendarId = calendarId,
        HolidayDate = Date(draft.Date)!.Value.ToDateOnly(),
        Kind = draft.Kind!,
        Name = draft.Name!,
        LegalBasis = draft.LegalBasis,
    };

    public static HolidayCalendarView View(HolidayCalendar calendar, IEnumerable<HolidayCalendarEntry> entries) => new(
        calendar.Id,
        calendar.Name,
        calendar.ScopeType,
        calendar.ScopeId,
        calendar.IncludeStateElectionsFor,
        calendar.Status,
        [.. entries.OrderBy(static entry => entry.HolidayDate).Select(static entry =>
            new HolidayEntryView(Text(LocalDate.FromDateOnly(entry.HolidayDate)), entry.Kind, entry.Name, entry.LegalBasis))],
        EntityTags.Format(calendar.RowVersion));

    private static void CalendarErrors(List<Error> errors, string? name, string? scopeType, Guid? scopeId, string? state)
    {
        if (!Fits(name, NameMaxLength))
        {
            errors.Add(Invalid("name", $"El nombre lleva de 1 a {NameMaxLength} caracteres, sin espacios al inicio ni al final."));
        }

        if (scopeType is null || !ScopeTypes.Contains(scopeType, StringComparer.Ordinal))
        {
            errors.Add(Invalid("scopeType", "El alcance es Tenant, Employer o WorkSite."));
        }
        else if (scopeType == TenantScope && scopeId is not null)
        {
            errors.Add(Invalid("scopeId", "Un calendario de toda la organización no lleva razón social ni centro."));
        }
        else if (scopeType != TenantScope && (scopeId is null || scopeId == Guid.Empty))
        {
            errors.Add(Invalid("scopeId", scopeType == EmployerScope ? "Falta la razón social del calendario." : "Falta el centro de trabajo del calendario."));
        }

        if (state is not null && !StateCode().IsMatch(state))
        {
            errors.Add(Invalid("includeStateElectionsFor", "La entidad es su clave del INEGI, de 01 a 32."));
        }
    }

    private static void EntryErrors(List<Error> errors, IReadOnlyList<HolidayEntryDraft?> entries)
    {
        if (entries.Count > MaxEntries)
        {
            errors.Add(Invalid("entries", $"Un calendario lleva a lo más {MaxEntries.ToString(CultureInfo.InvariantCulture)} días."));
            return;
        }

        HashSet<LocalDate> dates = [];
        for (var index = 0; index < entries.Count; index++)
        {
            var path = $"entries[{index.ToString(CultureInfo.InvariantCulture)}]";
            if (entries[index] is not { } entry)
            {
                errors.Add(Invalid(path, "Falta el día."));
                continue;
            }

            if (Date(entry.Date) is not { } date)
            {
                errors.Add(Invalid(path + ".date", $"La fecha va como yyyy-MM-dd, de {MinYear.ToString(CultureInfo.InvariantCulture)} a {MaxYear.ToString(CultureInfo.InvariantCulture)}."));
            }
            else if (!dates.Add(date))
            {
                errors.Add(Invalid(path + ".date", "La fecha ya está en otro día del calendario."));
            }

            if (entry.Kind is null || !EntryKinds.Contains(entry.Kind, StringComparer.Ordinal))
            {
                errors.Add(Invalid(path + ".kind", "El tipo es Company, Cct o ElectionLocal."));
            }

            if (!Fits(entry.Name, EntryNameMaxLength))
            {
                errors.Add(Invalid(path + ".name", $"El nombre lleva de 1 a {EntryNameMaxLength.ToString(CultureInfo.InvariantCulture)} caracteres, sin espacios al inicio ni al final."));
            }

            if (entry.LegalBasis is not null && !Fits(entry.LegalBasis, LegalBasisMaxLength))
            {
                errors.Add(Invalid(path + ".legalBasis", $"El fundamento lleva de 1 a {LegalBasisMaxLength.ToString(CultureInfo.InvariantCulture)} caracteres, sin espacios al inicio ni al final."));
            }
        }
    }

    private static bool Fits(string? text, int maxLength) => !string.IsNullOrWhiteSpace(text) && text.Length <= maxLength && text.Trim() == text;

    [GeneratedRegex(@"^(0[1-9]|[12][0-9]|3[0-2])\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex StateCode();
}

internal sealed class CreateHolidayCalendarValidator : IValidator<CreateHolidayCalendarCommand>
{
    public IReadOnlyList<Error> Validate(CreateHolidayCalendarCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return HolidayRules.Errors(instance.Draft);
    }
}

internal sealed class UpdateHolidayCalendarValidator : IValidator<UpdateHolidayCalendarCommand>
{
    public IReadOnlyList<Error> Validate(UpdateHolidayCalendarCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return HolidayRules.Errors(instance.Edit);
    }
}

internal sealed class ReplaceHolidayEntriesValidator : IValidator<ReplaceHolidayEntriesCommand>
{
    public IReadOnlyList<Error> Validate(ReplaceHolidayEntriesCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return HolidayRules.Errors(instance.Draft);
    }
}

internal sealed class ListHolidayCalendarsValidator : IValidator<ListHolidayCalendarsQuery>
{
    public IReadOnlyList<Error> Validate(ListHolidayCalendarsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(HolidayRules.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && NameCursor.Decode(instance.Cursor, "") is null)
        {
            errors.Add(HolidayRules.Invalid("cursor", "El cursor no es válido."));
        }

        return errors;
    }
}

/// <summary>Writes the calendar and its days, after checking that its employer or work site is one of the tenant, and audits it.</summary>
internal sealed class CreateHolidayCalendarHandler(SchedulingDbContext context, IOrganizationQueries organization, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<CreateHolidayCalendarCommand, HolidayCalendarView>
{
    public async Task<Result<HolidayCalendarView>> Handle(CreateHolidayCalendarCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return HolidayRules.OutOfScope();
        }

        var draft = command.Draft;
        if (await HolidayRules.ScopeErrorAsync(organization, draft.ScopeType!, draft.ScopeId, cancellationToken).ConfigureAwait(false) is { } scopeError)
        {
            return scopeError;
        }

        var now = timeProvider.GetUtcNow();
        var calendar = new HolidayCalendar
        {
            Id = Guid.CreateVersion7(now),
            Name = draft.Name!,
            ScopeType = draft.ScopeType!,
            ScopeId = draft.ScopeId,
            IncludeStateElectionsFor = draft.IncludeStateElectionsFor,
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        var entries = (draft.Entries ?? []).Select(entry => HolidayRules.Entry(Guid.CreateVersion7(now), calendar.Id, entry)).ToList();
        context.HolidayCalendars.Add(calendar);
        context.HolidayCalendarEntries.AddRange(entries);
        var changes = SchedulingAudit.HolidayCalendar.Changes(context.Entry(calendar));
        changes.AddRange(entries.SelectMany(entry => SchedulingAudit.Entry(context.Entry(entry))));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(SchedulingAudit.Actions.HolidayCalendarCreated, SchedulingAudit.Entities.HolidayCalendar, calendar.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return HolidayRules.View(calendar, entries);
    }
}

/// <summary>Replaces the name, the scope, the state of the elections and the status of a calendar; a PUT that repeats them writes nothing.</summary>
internal sealed class UpdateHolidayCalendarHandler(SchedulingDbContext context, IOrganizationQueries organization, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<UpdateHolidayCalendarCommand, HolidayCalendarView>
{
    public async Task<Result<HolidayCalendarView>> Handle(UpdateHolidayCalendarCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return HolidayRules.OutOfScope();
        }

        var calendar = await context.HolidayCalendars.SingleOrDefaultAsync(row => row.Id == command.HolidayCalendarId, cancellationToken).ConfigureAwait(false);
        if (calendar is null)
        {
            return HolidayRules.NotFound();
        }

        if (HolidayRules.Expect(calendar, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var edit = command.Edit;
        if ((edit.ScopeType != calendar.ScopeType || edit.ScopeId != calendar.ScopeId)
            && await HolidayRules.ScopeErrorAsync(organization, edit.ScopeType!, edit.ScopeId, cancellationToken).ConfigureAwait(false) is { } scopeError)
        {
            return scopeError;
        }

        calendar.Name = edit.Name!;
        calendar.ScopeType = edit.ScopeType!;
        calendar.ScopeId = edit.ScopeId;
        calendar.IncludeStateElectionsFor = edit.IncludeStateElectionsFor;
        calendar.Status = edit.Status!;
        var changes = SchedulingAudit.HolidayCalendar.Changes(context.Entry(calendar));
        if (context.ChangeTracker.HasChanges())
        {
            calendar.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
            calendar.UpdatedByUserId = command.Author;
            try
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                return HolidayRules.Stale();
            }
        }

        await audit.RecordAsync(SchedulingAudit.Actions.HolidayCalendarUpdated, SchedulingAudit.Entities.HolidayCalendar, calendar.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        var entries = await context.HolidayCalendarEntries.AsNoTracking().Where(entry => entry.HolidayCalendarId == calendar.Id).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return HolidayRules.View(calendar, entries);
    }
}

/// <summary>
/// Replaces the days of a calendar: a date that stays keeps its row (its kind, name and basis change in place), a new date adds one and a date that goes
/// deletes its row. The calendar is stamped with the change, so its ETag moves with its days and two changes at once do not both save.
/// </summary>
internal sealed class ReplaceHolidayEntriesHandler(SchedulingDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<ReplaceHolidayEntriesCommand, HolidayCalendarView>
{
    public async Task<Result<HolidayCalendarView>> Handle(ReplaceHolidayEntriesCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return HolidayRules.OutOfScope();
        }

        var calendar = await context.HolidayCalendars.SingleOrDefaultAsync(row => row.Id == command.HolidayCalendarId, cancellationToken).ConfigureAwait(false);
        if (calendar is null)
        {
            return HolidayRules.NotFound();
        }

        if (HolidayRules.Expect(calendar, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var current = await context.HolidayCalendarEntries.Where(entry => entry.HolidayCalendarId == calendar.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var wanted = command.Draft.Entries!.ToDictionary(static entry => HolidayRules.Date(entry.Date)!.Value.ToDateOnly());
        var now = timeProvider.GetUtcNow();
        foreach (var entry in current)
        {
            if (wanted.Remove(entry.HolidayDate, out var draft))
            {
                entry.Kind = draft.Kind!;
                entry.Name = draft.Name!;
                entry.LegalBasis = draft.LegalBasis;
            }
            else
            {
                context.HolidayCalendarEntries.Remove(entry);
            }
        }

        var added = wanted.Values.Select(draft => HolidayRules.Entry(Guid.CreateVersion7(now), calendar.Id, draft)).ToList();
        context.HolidayCalendarEntries.AddRange(added);
        var changes = context.ChangeTracker.Entries<HolidayCalendarEntry>()
            .Where(static entry => entry.State != EntityState.Unchanged)
            .OrderBy(static entry => entry.Entity.HolidayDate)
            .SelectMany(static entry => SchedulingAudit.Entry(entry))
            .ToList();
        if (changes.Count > 0)
        {
            calendar.UpdatedAtUtc = now.UtcDateTime;
            calendar.UpdatedByUserId = command.Author;
            context.Entry(calendar).State = EntityState.Modified;
            try
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                return HolidayRules.Stale();
            }
            catch (DbUpdateException exception) when (ScheduleRules.IsDuplicateKey(exception))
            {
                // Another change added the same date between the read and the save, and its insert landed before the update of the calendar.
                return HolidayRules.Stale();
            }
        }

        await audit.RecordAsync(SchedulingAudit.Actions.HolidayCalendarEntriesReplaced, SchedulingAudit.Entities.HolidayCalendar, calendar.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        var entries = await context.HolidayCalendarEntries.AsNoTracking().Where(entry => entry.HolidayCalendarId == calendar.Id).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return HolidayRules.View(calendar, entries);
    }
}

internal sealed class GetHolidayCalendarHandler(SchedulingDbContext context) : IQueryHandler<GetHolidayCalendarQuery, HolidayCalendarView>
{
    public async Task<Result<HolidayCalendarView>> Handle(GetHolidayCalendarQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var calendar = await context.HolidayCalendars.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.HolidayCalendarId, cancellationToken)
            .ConfigureAwait(false);
        if (calendar is null)
        {
            return HolidayRules.NotFound();
        }

        var entries = await context.HolidayCalendarEntries.AsNoTracking().Where(entry => entry.HolidayCalendarId == calendar.Id).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return HolidayRules.View(calendar, entries);
    }
}

/// <summary>The calendars by name and id, with how many days each has. A calendar holds no data of workers: whoever has <c>Policy.View</c> reads them all.</summary>
internal sealed class ListHolidayCalendarsHandler(SchedulingDbContext context) : IQueryHandler<ListHolidayCalendarsQuery, HolidayCalendarPage>
{
    public async Task<Result<HolidayCalendarPage>> Handle(ListHolidayCalendarsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var calendars = context.HolidayCalendars.AsNoTracking();
        if (NameCursor.Decode(query.Cursor, "") is { } after)
        {
            calendars = calendars.Where(calendar => calendar.Name.CompareTo(after.Name) > 0 || (calendar.Name == after.Name && calendar.Id > after.Id));
        }

        var page = await calendars.OrderBy(static calendar => calendar.Name).ThenBy(static calendar => calendar.Id).Take(limit + 1)
            .Select(calendar => new
            {
                Calendar = calendar,
                Count = context.HolidayCalendarEntries.Count(entry => entry.HolidayCalendarId == calendar.Id),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].Calendar.Name, items[^1].Calendar.Id).Encode("") : null;
        return new HolidayCalendarPage(
            [.. items.Select(static item => new HolidayCalendarSummary(
                item.Calendar.Id, item.Calendar.Name, item.Calendar.ScopeType, item.Calendar.ScopeId, item.Calendar.IncludeStateElectionsFor, item.Calendar.Status, item.Count))],
            next);
    }
}
