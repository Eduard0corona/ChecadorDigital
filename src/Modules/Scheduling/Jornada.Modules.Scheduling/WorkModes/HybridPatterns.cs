using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Auditing;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Scheduling.WorkModes.WorkModeVocabulary;

namespace Jornada.Modules.Scheduling.WorkModes;

/// <summary>A new hybrid calendar of a worker or a team (RF-MOD-002).</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="Draft">The calendar.</param>
internal sealed record CreateHybridPatternCommand(UserId Author, EmployeeScope Scope, HybridPatternDraft Draft) : ICommand<HybridPatternView>;

/// <summary>Replaces the pattern and the period of a calendar if it has not changed since the read of <paramref name="IfMatch"/>.</summary>
/// <param name="Author">Who changes it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="HybridPatternId">The calendar.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Edit">Its new pattern and period.</param>
internal sealed record UpdateHybridPatternCommand(UserId Author, EmployeeScope Scope, Guid HybridPatternId, string? IfMatch, HybridPatternEdit Edit)
    : ICommand<HybridPatternView>;

/// <summary>One calendar.</summary>
/// <param name="HybridPatternId">The calendar.</param>
internal sealed record GetHybridPatternQuery(Guid HybridPatternId) : IQuery<HybridPatternView>;

/// <summary>The calendars of the tenant by first day, by pages of a cursor.</summary>
/// <param name="OwnerType">Only those of workers or of teams.</param>
/// <param name="OwnerId">Only those of this worker or team.</param>
/// <param name="ActiveOn">Only those that cover this day (<c>yyyy-MM-dd</c>).</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListHybridPatternsQuery(string? OwnerType, Guid? OwnerId, string? ActiveOn, int? Limit, string? Cursor) : IQuery<HybridPatternPage>;

/// <summary>The shape of a calendar, its owner and its overlaps; never the values in the messages.</summary>
internal static class HybridPatternRules
{
    private const string DateFormat = "va en formato AAAA-MM-DD, entre 1900 y 9998";

    public static List<Error> Errors(HybridPatternDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta el patrón: de quién es, sus días y desde cuándo.")];
        }

        List<Error> errors = [];
        if (draft.OwnerType is null || !OwnerTypes.Contains(draft.OwnerType, StringComparer.Ordinal))
        {
            errors.Add(Invalid("ownerType", "El patrón es de un trabajador (Employee) o de un equipo (Team)."));
        }

        if (draft.OwnerId is null || draft.OwnerId == Guid.Empty)
        {
            errors.Add(Invalid("ownerId", "Falta el trabajador o el equipo del patrón."));
        }

        errors.AddRange(PatternErrors(draft.WeekPattern, draft.ValidFrom, draft.ValidTo));
        return errors;
    }

    public static List<Error> Errors(HybridPatternEdit? edit) =>
        edit is null ? [Invalid("body", "Falta el patrón: sus días y su periodo.")] : PatternErrors(edit.WeekPattern, edit.ValidFrom, edit.ValidTo);

    public static List<Error> Errors(ListHybridPatternsQuery query)
    {
        List<Error> errors = [];
        if (query.OwnerType is not null && !OwnerTypes.Contains(query.OwnerType, StringComparer.Ordinal))
        {
            errors.Add(Invalid("ownerType", "El dueño es Employee o Team."));
        }

        if (query.ActiveOn is not null && ScheduleRules.Date(query.ActiveOn) is null)
        {
            errors.Add(Invalid("activeOn", $"La fecha {DateFormat}."));
        }

        if (query.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (query.Cursor is not null && WorkModeRules.Cursor(query.Cursor, ListHybridPatternsHandler.Filters(query)) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }

    /// <summary>The pattern read by <see cref="WeekPatternJson"/> and stored in its canonical form; only after the validator let it through.</summary>
    public static (WeekPattern Pattern, string Json) Pattern(JsonElement? weekPattern)
    {
        var reading = WeekPatternJson.Parse(weekPattern!.Value.GetRawText());
        var pattern = reading.Pattern ?? throw new InvalidOperationException("The validator lets through only a pattern that WeekPatternJson reads.");
        return (pattern, WeekPatternJson.Canonical(pattern));
    }

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "El patrón híbrido no existe.");

    /// <summary>
    /// The 403 of a caller whose scope is smaller than the tenant. SUPUESTO: as with the templates and the assignments of schedule, only a scope over the
    /// whole tenant creates or changes a hybrid calendar (a calendar of a team reaches every member); a scoped human resources reads them.
    /// </summary>
    public static Error OutOfScope() =>
        Error.Forbidden(ErrorCodes.Forbidden, "Solo un alcance sobre toda la organización crea o cambia patrones híbridos: puedes consultarlos.");

    /// <summary>The 409 of a calendar that overlaps another one of the same worker or team (RN-140 reads one per owner and day).</summary>
    public static Error Overlap() => Error.Conflict(
        HybridPatternOverlap, "Ese trabajador o equipo ya tiene un patrón híbrido en esas fechas: ajusta el periodo del actual (PUT /hybrid-patterns/{id}) antes.");

    /// <summary>The 409 of a period that leaves out the first day of a hybrid mode that names the calendar (a mode names one in force on its first day).</summary>
    public static Error InUse() => Error.Conflict(
        ScheduleVocabulary.EffectiveDateConflict,
        "Una modalidad híbrida usa este patrón desde una fecha que el periodo nuevo ya no cubre: conserva ese día dentro del periodo.");

    public static Error Busy() =>
        Error.Conflict(WorkModesBusy, "Otro cambio de los patrones híbridos de ese trabajador o equipo está en curso: vuelve a consultarlos e intenta de nuevo.");

    public static Error Stale() =>
        Error.PreconditionFailed(ErrorCodes.ConcurrencyConflict, "El patrón cambió desde que lo consultaste: vuelve a leerlo y aplica el cambio sobre la versión nueva.");

    /// <summary>412 unless <paramref name="ifMatch"/> names the version of the calendar as it is now.</summary>
    public static Error? Expect(HybridPattern pattern, string? ifMatch)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var expected = EntityTags.Parse(ifMatch);
        return expected is null || !expected.AsSpan().SequenceEqual(pattern.RowVersion) ? Stale() : null;
    }

    /// <summary>Whether the worker or team that owns a calendar is one of the tenant: null when it is; otherwise 404 (07 §2.4).</summary>
    public static async Task<Error?> OwnerErrorAsync(IOrganizationQueries organization, string ownerType, Guid ownerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        // The empty UUID names no worker, and EmployeeId.From refuses it: the same 404, never a 500.
        var exists = ownerType == EmployeeOwner
            ? ownerId != Guid.Empty && await organization.EmployeeExistsAsync(EmployeeId.From(ownerId), cancellationToken).ConfigureAwait(false)
            : await organization.TeamExistsAsync(ownerId, cancellationToken).ConfigureAwait(false);
        return exists ? null : Error.NotFound(ErrorCodes.NotFound, ownerType == EmployeeOwner ? "El trabajador no existe." : "El equipo no existe.");
    }

    /// <summary>For a filter by id without its kind: null when a worker or a team of the tenant has that id; otherwise 404.</summary>
    public static async Task<Error?> AnyOwnerErrorAsync(IOrganizationQueries organization, Guid ownerId, CancellationToken cancellationToken) =>
        await OwnerErrorAsync(organization, EmployeeOwner, ownerId, cancellationToken).ConfigureAwait(false) is null
        || await OwnerErrorAsync(organization, TeamOwner, ownerId, cancellationToken).ConfigureAwait(false) is null
            ? null
            : Error.NotFound(ErrorCodes.NotFound, "El dueño del patrón no existe.");

    /// <summary>
    /// Takes the lock of the calendars of one owner until the end of the transaction: two overlapping calendars of the same owner could otherwise both see
    /// no other. Null with the lock held, or <c>WorkModesBusy</c> (409).
    /// </summary>
    public static async Task<Error?> LockAsync(
        SchedulingDbContext context, ITenantContext tenantContext, string ownerType, Guid ownerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The hybrid calendars are of one tenant: a command runs with its tenant in scope.");
        return await SchedulingLocks.AcquireAsync(context, Resource(tenant, ownerType, ownerId), cancellationToken).ConfigureAwait(false) ? null : Busy();
    }

    /// <summary>The name of the lock of the calendars of an owner: the tenant, the kind of owner and its id.</summary>
    public static string Resource(TenantId tenant, string ownerType, Guid ownerId) => $"sched.HybridPattern/{tenant.Value:N}/{ownerType}/{ownerId:N}";

    /// <summary>Whether another calendar of the owner (not <paramref name="except"/>) covers a day of the half-open period.</summary>
    public static Task<bool> OverlapsAsync(
        SchedulingDbContext context, string ownerType, Guid ownerId, DateOnly validFrom, DateOnly? validTo, Guid? except, CancellationToken cancellationToken) =>
        context.HybridPatterns.AnyAsync(
            row => row.OwnerType == ownerType && row.OwnerId == ownerId && row.Id != except
                && (validTo == null || row.ValidFrom < validTo)
                && (row.ValidTo == null || row.ValidTo > validFrom),
            cancellationToken);

    public static HybridPatternView View(HybridPattern pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        using var document = JsonDocument.Parse(pattern.WeekPatternJson);
        return new HybridPatternView(
            pattern.Id,
            pattern.OwnerType,
            pattern.OwnerId,
            document.RootElement.Clone(),
            ScheduleRules.Text(LocalDate.FromDateOnly(pattern.ValidFrom)),
            pattern.ValidTo is { } validTo ? ScheduleRules.Text(LocalDate.FromDateOnly(validTo)) : null,
            EntityTags.Format(pattern.RowVersion));
    }

    private static List<Error> PatternErrors(JsonElement? weekPattern, string? validFrom, string? validTo)
    {
        List<Error> errors = [];
        if (weekPattern is not { ValueKind: not JsonValueKind.Null })
        {
            errors.Add(Invalid("weekPattern", "Faltan los días del patrón: {\"Mon\":\"Remote\",…} o {\"weeks\":[{…},{…}]}."));
        }
        else
        {
            var reading = WeekPatternJson.Parse(weekPattern.Value.GetRawText());
            errors.AddRange(reading.Errors.Select(static error => Invalid(error.Path.Length == 0 ? "weekPattern" : "weekPattern." + error.Path, error.Message)));
        }

        var from = ScheduleRules.Date(validFrom);
        if (from is null)
        {
            errors.Add(Invalid("validFrom", $"La fecha de inicio {DateFormat}."));
        }

        if (validTo is not null)
        {
            if (ScheduleRules.Date(validTo) is not { } to)
            {
                errors.Add(Invalid("validTo", $"La fecha de fin {DateFormat}."));
            }
            else if (from is not null && to <= from)
            {
                errors.Add(Invalid("validTo", "La fecha de fin es posterior a la de inicio: es el primer día que el patrón ya no cubre."));
            }
        }

        return errors;
    }
}

internal sealed class CreateHybridPatternValidator : IValidator<CreateHybridPatternCommand>
{
    public IReadOnlyList<Error> Validate(CreateHybridPatternCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return HybridPatternRules.Errors(instance.Draft);
    }
}

internal sealed class UpdateHybridPatternValidator : IValidator<UpdateHybridPatternCommand>
{
    public IReadOnlyList<Error> Validate(UpdateHybridPatternCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return HybridPatternRules.Errors(instance.Edit);
    }
}

internal sealed class ListHybridPatternsValidator : IValidator<ListHybridPatternsQuery>
{
    public IReadOnlyList<Error> Validate(ListHybridPatternsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return HybridPatternRules.Errors(instance);
    }
}

/// <summary>
/// Writes a calendar after checking its owner, and that no other calendar of the same owner overlaps it (under the lock of that owner); stores its
/// pattern in canonical form and audits it. SUPUESTO: week A of a cycle is the ISO week of its first day (<see cref="WeekPattern"/>).
/// </summary>
internal sealed class CreateHybridPatternHandler(
    SchedulingDbContext context, IOrganizationQueries organization, ITenantContext tenantContext, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<CreateHybridPatternCommand, HybridPatternView>
{
    public async Task<Result<HybridPatternView>> Handle(CreateHybridPatternCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return HybridPatternRules.OutOfScope();
        }

        var draft = command.Draft;
        var ownerType = draft.OwnerType!;
        var ownerId = draft.OwnerId!.Value;
        if (await HybridPatternRules.OwnerErrorAsync(organization, ownerType, ownerId, cancellationToken).ConfigureAwait(false) is { } missing)
        {
            return missing;
        }

        var (_, json) = HybridPatternRules.Pattern(draft.WeekPattern);
        var validFrom = ScheduleRules.Date(draft.ValidFrom)!.Value.ToDateOnly();
        DateOnly? validTo = draft.ValidTo is null ? null : ScheduleRules.Date(draft.ValidTo)!.Value.ToDateOnly();
        if (await HybridPatternRules.LockAsync(context, tenantContext, ownerType, ownerId, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        if (await HybridPatternRules.OverlapsAsync(context, ownerType, ownerId, validFrom, validTo, except: null, cancellationToken).ConfigureAwait(false))
        {
            return HybridPatternRules.Overlap();
        }

        var now = timeProvider.GetUtcNow();
        var pattern = new HybridPattern
        {
            Id = Guid.CreateVersion7(now),
            OwnerType = ownerType,
            OwnerId = ownerId,
            WeekPatternJson = json,
            ValidFrom = validFrom,
            ValidTo = validTo,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.HybridPatterns.Add(pattern);
        var changes = SchedulingAudit.HybridPattern.Changes(context.Entry(pattern));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(SchedulingAudit.Actions.HybridPatternCreated, SchedulingAudit.Entities.HybridPattern, pattern.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return HybridPatternRules.View(pattern);
    }
}

/// <summary>
/// Replaces the pattern and the period of a calendar; its owner never changes (a calendar of another owner is a new one). The new period may not overlap
/// another calendar of the owner, nor leave out the first day of a hybrid mode that names it. A PUT that repeats them writes nothing.
/// </summary>
internal sealed class UpdateHybridPatternHandler(SchedulingDbContext context, ITenantContext tenantContext, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<UpdateHybridPatternCommand, HybridPatternView>
{
    public async Task<Result<HybridPatternView>> Handle(UpdateHybridPatternCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return HybridPatternRules.OutOfScope();
        }

        var pattern = await context.HybridPatterns.SingleOrDefaultAsync(row => row.Id == command.HybridPatternId, cancellationToken).ConfigureAwait(false);
        if (pattern is null)
        {
            return HybridPatternRules.NotFound();
        }

        if (HybridPatternRules.Expect(pattern, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var edit = command.Edit;
        var (_, json) = HybridPatternRules.Pattern(edit.WeekPattern);
        var validFrom = ScheduleRules.Date(edit.ValidFrom)!.Value.ToDateOnly();
        DateOnly? validTo = edit.ValidTo is null ? null : ScheduleRules.Date(edit.ValidTo)!.Value.ToDateOnly();
        if (validFrom != pattern.ValidFrom || validTo != pattern.ValidTo)
        {
            if (await HybridPatternRules.LockAsync(context, tenantContext, pattern.OwnerType, pattern.OwnerId, cancellationToken).ConfigureAwait(false) is { } busy)
            {
                return busy;
            }

            if (await HybridPatternRules.OverlapsAsync(context, pattern.OwnerType, pattern.OwnerId, validFrom, validTo, pattern.Id, cancellationToken)
                .ConfigureAwait(false))
            {
                return HybridPatternRules.Overlap();
            }

            var leftOut = await context.WorkModeAssignments.AnyAsync(
                    row => row.HybridPatternId == pattern.Id && (row.ValidFrom < validFrom || (validTo != null && row.ValidFrom >= validTo)),
                    cancellationToken)
                .ConfigureAwait(false);
            if (leftOut)
            {
                return HybridPatternRules.InUse();
            }
        }

        pattern.WeekPatternJson = json;
        pattern.ValidFrom = validFrom;
        pattern.ValidTo = validTo;
        var changes = SchedulingAudit.HybridPattern.Changes(context.Entry(pattern));
        if (context.ChangeTracker.HasChanges())
        {
            pattern.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
            pattern.UpdatedByUserId = command.Author;
            try
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                return HybridPatternRules.Stale();
            }
        }

        await audit.RecordAsync(SchedulingAudit.Actions.HybridPatternUpdated, SchedulingAudit.Entities.HybridPattern, pattern.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return HybridPatternRules.View(pattern);
    }
}

internal sealed class GetHybridPatternHandler(SchedulingDbContext context) : IQueryHandler<GetHybridPatternQuery, HybridPatternView>
{
    public async Task<Result<HybridPatternView>> Handle(GetHybridPatternQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var pattern = await context.HybridPatterns.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.HybridPatternId, cancellationToken).ConfigureAwait(false);
        return pattern is null ? HybridPatternRules.NotFound() : HybridPatternRules.View(pattern);
    }
}

/// <summary>
/// The calendars by first day and id. A filter by an owner of another tenant answers 404 (07 §2.4). SUPUESTO: whoever has <c>Policy.View</c> reads them
/// all, as the assignments of schedule: a calendar carries an id and the days of the week only.
/// </summary>
internal sealed class ListHybridPatternsHandler(SchedulingDbContext context, IOrganizationQueries organization) : IQueryHandler<ListHybridPatternsQuery, HybridPatternPage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListHybridPatternsQuery query) => string.Join(
        '&',
        new (string Name, string? Value)[]
            {
                ("ownerType", query.OwnerType),
                ("ownerId", query.OwnerId?.ToString("N")),
                ("activeOn", query.ActiveOn),
            }
            .Where(static filter => filter.Value is not null)
            .Select(static filter => filter.Name + "=" + filter.Value));

    public async Task<Result<HybridPatternPage>> Handle(ListHybridPatternsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = context.HybridPatterns.AsNoTracking();
        if (query.OwnerId is { } ownerId)
        {
            var missing = query.OwnerType is { } kind
                ? await HybridPatternRules.OwnerErrorAsync(organization, kind, ownerId, cancellationToken).ConfigureAwait(false)
                : await HybridPatternRules.AnyOwnerErrorAsync(organization, ownerId, cancellationToken).ConfigureAwait(false);
            if (missing is not null)
            {
                return missing;
            }

            rows = rows.Where(row => row.OwnerId == ownerId);
        }

        if (query.OwnerType is { } ownerType)
        {
            rows = rows.Where(row => row.OwnerType == ownerType);
        }

        if (query.ActiveOn is not null)
        {
            var day = ScheduleRules.Date(query.ActiveOn)!.Value.ToDateOnly();
            rows = rows.Where(row => row.ValidFrom <= day && (row.ValidTo == null || row.ValidTo > day));
        }

        var filters = Filters(query);
        if (WorkModeRules.Cursor(query.Cursor, filters) is { } after)
        {
            var (afterFrom, afterId) = after;
            rows = rows.Where(row => row.ValidFrom > afterFrom || (row.ValidFrom == afterFrom && row.Id > afterId));
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var page = await rows.OrderBy(static row => row.ValidFrom).ThenBy(static row => row.Id).Take(limit + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit
            ? new NameCursor(ScheduleRules.Text(LocalDate.FromDateOnly(items[^1].ValidFrom)), items[^1].Id).Encode(filters)
            : null;
        return new HybridPatternPage([.. items.Select(HybridPatternRules.View)], next);
    }
}
