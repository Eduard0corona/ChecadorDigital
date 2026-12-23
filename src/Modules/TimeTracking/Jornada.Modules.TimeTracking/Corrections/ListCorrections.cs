using System.Globalization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>A page of corrections (07 API-Corrections), the most recently proposed first.</summary>
/// <param name="Items">The corrections of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record CorrectionPage(IReadOnlyList<CorrectionSummary> Items, string? NextCursor);

/// <summary>
/// A correction in a list (UX-072: "trabajador, jornada, original → propuesto, autor, estado, fechas"; UX-023 for the worker). Its reason, its timeline
/// and the value in force of its punch are read in the detail (<c>GET /corrections/{correctionId}</c>).
/// </summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="Employee">Its worker, with the name the tenant shows of them.</param>
/// <param name="WorkdayDate">The workday it corrects.</param>
/// <param name="Kind">What it changes (06 <c>Kind</c>).</param>
/// <param name="Origin">Who started it (06 <c>Origin</c>).</param>
/// <param name="Status">Its status (RN-187).</param>
/// <param name="TargetPunchId">The punch it corrects; null for an <c>AddPunch</c>.</param>
/// <param name="Original">The punch it corrects as it was recorded (P-1); null for an <c>AddPunch</c>.</param>
/// <param name="Proposed">The proposed values.</param>
/// <param name="ProposedLocal">The proposed time in the reference zone of the workday; null without a proposed time or a zone to show it in.</param>
/// <param name="ProposedBy">The name the tenant shows of who proposed it; null for a person no longer in the tenant.</param>
/// <param name="ProposedAt">When it was proposed (07 <c>Instant</c>).</param>
/// <param name="StatusChangedAt">When its status last changed.</param>
/// <param name="ResponseDueAt">Until when the worker may answer (RN-163); null when no time counts.</param>
/// <param name="AppliedAt">When it changed the value in force (RN-162); null while it has not.</param>
internal sealed record CorrectionSummary(
    Guid CorrectionId,
    ReviewedEmployee Employee,
    string WorkdayDate,
    string Kind,
    string Origin,
    string Status,
    Guid? TargetPunchId,
    PunchValueView? Original,
    ProposedValues Proposed,
    ProposedLocalTime? ProposedLocal,
    string? ProposedBy,
    string ProposedAt,
    string StatusChangedAt,
    string? ResponseDueAt,
    string? AppliedAt);

/// <summary>
/// The corrections of the workers in reach (07 API-Corrections <c>GET /corrections?employeeId=&amp;status=&amp;from=&amp;to=&amp;origin=</c>, UX-072: the
/// tabs "Esperando al trabajador", "No aceptadas", "Sin respuesta" and "En disputa" are filters of <c>status</c>), by pages of a cursor. The scope of the
/// caller for <c>Correction.View</c> bounds the workers (05 §4.6); a worker named by the filters that the caller cannot see is not found (07 §2.3).
/// </summary>
/// <param name="Scope">The scope of the caller for <c>Correction.View</c>.</param>
/// <param name="EmployeeId">Only the corrections of this worker.</param>
/// <param name="Status">Only the corrections in one of these statuses (RN-187); all of them when empty.</param>
/// <param name="From">The first workday (07 §1.5: <c>YYYY-MM-DD</c>, inclusive), or null.</param>
/// <param name="To">The last workday (inclusive), or null.</param>
/// <param name="Origin">Only the corrections of one of these origins (06 <c>Origin</c>); all of them when empty.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListCorrectionsQuery(
    EmployeeScope Scope,
    Guid? EmployeeId,
    IReadOnlyList<string> Status,
    string? From,
    string? To,
    IReadOnlyList<string> Origin,
    int? Limit,
    string? Cursor)
    : IQuery<CorrectionPage>;

/// <summary>
/// The corrections of the person (07 API-Corrections <c>GET /me/corrections?status=PendingEmployee</c>, UX-023: "Correcciones por responder"), by pages of
/// a cursor: those of their employee record in the tenant of the token; a person without one has none.
/// </summary>
/// <param name="Person">The authenticated person; the worker is their employee record (<see cref="ITenantMembers.GetEmployeeAsync"/>).</param>
/// <param name="Status">Only the corrections in one of these statuses (RN-187); all of them when empty.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListMyCorrectionsQuery(UserId Person, IReadOnlyList<string> Status, int? Limit, string? Cursor) : IQuery<CorrectionPage>;

/// <summary>The shape of the list of the employer; never the values in the messages.</summary>
internal sealed class ListCorrectionsValidator : IValidator<ListCorrectionsQuery>
{
    public IReadOnlyList<Error> Validate(ListCorrectionsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        CorrectionLists.CheckStatus(instance.Status, errors);
        if (instance.Origin.Any(static origin => !CorrectionLists.Origins.Contains(origin)))
        {
            errors.Add(CorrectionProposals.Invalid("origin", "El origen debe ser Employee, Manager, Hr u Objection."));
        }

        LocalDate? from = null;
        LocalDate? to = null;
        if (instance.From is not null && !BusinessDates.TryParse(instance.From, out from))
        {
            errors.Add(CorrectionProposals.Invalid("from", "La fecha inicial debe ser una fecha AAAA-MM-DD."));
        }

        if (instance.To is not null && !BusinessDates.TryParse(instance.To, out to))
        {
            errors.Add(CorrectionProposals.Invalid("to", "La fecha final debe ser una fecha AAAA-MM-DD."));
        }

        if (from is { } start && to is { } end && end < start)
        {
            errors.Add(CorrectionProposals.Invalid("to", "La fecha final no puede ser anterior a la inicial."));
        }

        CorrectionLists.CheckPage(instance.Limit, instance.Cursor, ListCorrectionsHandler.Filters(instance), errors);
        return errors;
    }
}

/// <summary>The shape of the list of the person; never the values in the messages.</summary>
internal sealed class ListMyCorrectionsValidator : IValidator<ListMyCorrectionsQuery>
{
    public IReadOnlyList<Error> Validate(ListMyCorrectionsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        CorrectionLists.CheckStatus(instance.Status, errors);
        CorrectionLists.CheckPage(instance.Limit, instance.Cursor, ListCorrectionsHandler.Filters(instance), errors);
        return errors;
    }
}

/// <summary>
/// Reads one page of corrections, the most recently proposed first (by <c>ProposedAtUtc</c>, then by id), then, one query per kind, the punches they
/// correct, the names of their workers and of who proposed them, and the proposed time in the zone of each workday.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the order is the most recently proposed first, for both lists: the history of the employer (UX-072) and the corrections the worker
/// answers (UX-023), whose deadline follows the order of the proposals (RN-163). The tabs of UX-072 are filters of <c>status</c> (several at once:
/// <c>status=Rejected&amp;status=NoResponse</c>), and <c>from</c> and <c>to</c> bound the workday the correction corrects.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> <c>GET /me/corrections</c> takes <c>Correction.View</c>, which the matrix gives each worker over their own records (S), and lists those of
/// the employee record of the person; <c>GET /corrections</c> lists those of the scope of the caller, so a worker who calls it sees only their own.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a row shows the punch as it was recorded ("original → propuesto", UX-072), which never changes (P-1); its value in force, the reason and
/// the timeline are read in the detail, so a page reads no notes nor events.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the cursor keeps when the last row was proposed and its id, with the filters: a cursor of the other list or with other filters is
/// refused with 400, as in the review inbox.
/// </para>
/// </remarks>
internal sealed class ListCorrectionsHandler(
    TimeTrackingDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, ITenantMembers members)
    : IQueryHandler<ListCorrectionsQuery, CorrectionPage>, IQueryHandler<ListMyCorrectionsQuery, CorrectionPage>
{
    public async Task<Result<CorrectionPage>> Handle(ListCorrectionsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        IReadOnlyList<EmployeeId>? reached;
        if (query.EmployeeId is { } id)
        {
            if (id == Guid.Empty)
            {
                // The empty UUID names no worker, and EmployeeId.From refuses it: the same 404 as one that does not exist, never a 500.
                return Error.NotFound(ErrorCodes.NotFound, "No hay un trabajador con ese id a tu alcance.");
            }

            var employee = EmployeeId.From(id);
            if (!await query.Scope.IncludesAsync(employee, scopeFilter, cancellationToken).ConfigureAwait(false)
                || !await organization.EmployeeExistsAsync(employee, cancellationToken).ConfigureAwait(false))
            {
                // 07 §2.3: a worker outside the scope, of another tenant or that does not exist is the same answer.
                return Error.NotFound(ErrorCodes.NotFound, "No hay un trabajador con ese id a tu alcance.");
            }

            reached = [employee];
        }
        else
        {
            reached = await query.Scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);
        }

        if (reached is { Count: 0 })
        {
            return new CorrectionPage([], NextCursor: null);
        }

        var rows = context.PunchCorrections.AsNoTracking();
        if (reached is not null)
        {
            var workers = reached.ToList();
            rows = rows.Where(row => workers.Contains(row.EmployeeId));
        }

        var origins = query.Origin.Distinct(StringComparer.Ordinal).ToList();
        if (origins.Count > 0)
        {
            rows = rows.Where(row => origins.Contains(row.Origin));
        }

        if (query.From is not null && BusinessDates.TryParse(query.From, out var from) && from is { } start)
        {
            var first = start.ToDateOnly();
            rows = rows.Where(row => row.WorkdayDate >= first);
        }

        if (query.To is not null && BusinessDates.TryParse(query.To, out var to) && to is { } end)
        {
            var last = end.ToDateOnly();
            rows = rows.Where(row => row.WorkdayDate <= last);
        }

        return await PageAsync(rows, query.Status, query.Limit, query.Cursor, Filters(query), cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<CorrectionPage>> Handle(ListMyCorrectionsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return new CorrectionPage([], NextCursor: null);
        }

        var rows = context.PunchCorrections.AsNoTracking().Where(row => row.EmployeeId == employee);
        return await PageAsync(rows, query.Status, query.Limit, query.Cursor, Filters(query), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The filters of the list of the employer as its cursor keeps them, in their canonical form: a cursor of another list is refused.</summary>
    internal static string Filters(ListCorrectionsQuery query) =>
        string.Join(
            '&',
            "list=corrections",
            "employeeId=" + query.EmployeeId?.ToString("D", CultureInfo.InvariantCulture),
            "status=" + CorrectionLists.Canonical(query.Status),
            "from=" + query.From,
            "to=" + query.To,
            "origin=" + CorrectionLists.Canonical(query.Origin));

    /// <summary>The filters of the list of the person as its cursor keeps them.</summary>
    internal static string Filters(ListMyCorrectionsQuery query) => string.Join('&', "list=me", "status=" + CorrectionLists.Canonical(query.Status));

    private async Task<CorrectionPage> PageAsync(
        IQueryable<PunchCorrection> rows, IReadOnlyList<string> status, int? limit, string? cursor, string filters, CancellationToken cancellationToken)
    {
        var statuses = status.Distinct(StringComparer.Ordinal).ToList();
        if (statuses.Count > 0)
        {
            rows = rows.Where(row => statuses.Contains(row.Status));
        }

        if (CorrectionLists.After(cursor, filters) is { } after)
        {
            // Keyset: the corrections after the last one of the previous page in the same order. The ids are compared by SQL Server, as it sorts them.
            rows = rows.Where(row => row.ProposedAtUtc < after.ProposedAtUtc || (row.ProposedAtUtc == after.ProposedAtUtc && row.Id < after.Id));
        }

        var size = limit ?? NameCursor.DefaultLimit;
        var page = await rows
            .OrderByDescending(static row => row.ProposedAtUtc)
            .ThenByDescending(static row => row.Id)
            .Take(size + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var kept = page.Take(size).ToList();
        var next = page.Count > size ? CorrectionLists.Next(kept[^1], filters) : null;
        return new CorrectionPage(await ItemsAsync(kept, cancellationToken).ConfigureAwait(false), next);
    }

    /// <summary>
    /// The items of the page: the punches they correct, the zones of the punches the applied ones created, the names of the workers and the names of the
    /// proposers, one query per kind. Only an <c>AddPunch</c> not applied yet takes one read of its own, the work site of its worker at its time
    /// (<see cref="CorrectionReads.ProposedLocalAsync(IOrganizationQueries, PunchCorrection, DateTimeZone?, CancellationToken)"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The worker of a correction is not an employee of its tenant, or the punch it corrects is not a canonical punch with its view: the data of the tenant is
    /// inconsistent.
    /// </exception>
    private async Task<IReadOnlyList<CorrectionSummary>> ItemsAsync(List<PunchCorrection> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        Guid[] targets = [.. rows.Where(static row => row.TargetPunchId is not null).Select(static row => row.TargetPunchId!.Value).Distinct()];
        var punches = await (
                from canonical in context.Punches.AsNoTracking()
                join view in context.PunchViews.AsNoTracking() on canonical.Id equals view.PunchId
                where targets.Contains(canonical.Id)
                select new { canonical.Id, canonical.PunchType, canonical.ReferenceTimeZone, view.OriginalOccurredAtUtc })
            .ToDictionaryAsync(static row => row.Id, cancellationToken)
            .ConfigureAwait(false);
        var workers = await organization.GetEmployeeDisplayNamesAsync([.. rows.Select(static row => row.EmployeeId).Distinct()], cancellationToken)
            .ConfigureAwait(false);
        var proposers = await CorrectionReads.NamesAsync(members, rows.Select(static row => row.ProposedByUserId), cancellationToken).ConfigureAwait(false);
        Guid[] created = [.. rows.Where(static row => row.ProposedOccurredAtUtc is not null && row.CreatedPunchId is not null).Select(static row => row.CreatedPunchId!.Value)];
        var createdZones = await CorrectionReads.CreatedZonesAsync(context, created, cancellationToken).ConfigureAwait(false);
        var items = new List<CorrectionSummary>(rows.Count);
        foreach (var row in rows)
        {
            PunchValueView? original = null;
            DateTimeZone? zone = null;
            if (row.TargetPunchId is { } target)
            {
                if (!punches.TryGetValue(target, out var punch) || punch.ReferenceTimeZone is not { } zoneId)
                {
                    throw new InvalidOperationException("The punch of a correction is a canonical punch of the tenant, with its view.");
                }

                zone = JornadaTzdb.Provider[zoneId];
                var at = CorrectionReads.Utc(punch.OriginalOccurredAtUtc);
                original = new PunchValueView(punch.PunchType, PunchViews.InstantText.Format(at), CorrectionReads.Local(at, zone));
            }

            items.Add(new CorrectionSummary(
                row.Id,
                new ReviewedEmployee(
                    row.EmployeeId.Value,
                    workers.TryGetValue(row.EmployeeId, out var name) ? name : throw new InvalidOperationException("The worker of a correction is an employee of its tenant.")),
                CorrectionReads.Day(row.WorkdayDate),
                row.Kind,
                row.Origin,
                row.Status,
                row.TargetPunchId,
                original,
                new ProposedValues(
                    row.ProposedPunchType,
                    row.ProposedOccurredAtUtc is { } proposedAt ? CorrectionReads.Text(proposedAt) : null,
                    row.ProposedWorkdayDate is { } date ? CorrectionReads.Day(date) : null),
                await CorrectionReads.ProposedLocalAsync(
                    organization, row, zone ?? (row.CreatedPunchId is { } made ? createdZones.GetValueOrDefault(made) : null), cancellationToken).ConfigureAwait(false),
                proposers.GetValueOrDefault(row.ProposedByUserId),
                CorrectionReads.Text(row.ProposedAtUtc),
                CorrectionReads.Text(row.StatusChangedAtUtc),
                row.ResponseDueAtUtc is { } due ? CorrectionReads.Text(due) : null,
                row.AppliedAtUtc is { } applied ? CorrectionReads.Text(applied) : null));
        }

        return items;
    }
}

/// <summary>The filters, the shape and the cursor the lists of corrections share.</summary>
internal static class CorrectionLists
{
    /// <summary>The statuses of RN-187.</summary>
    public static readonly IReadOnlySet<string> Statuses = new HashSet<string>(CorrectionVocabulary.Statuses, StringComparer.Ordinal);

    /// <summary>The origins of 06 <c>Origin</c>.</summary>
    public static readonly IReadOnlySet<string> Origins = new HashSet<string>(CorrectionVocabulary.Origins, StringComparer.Ordinal);

    /// <summary>The filter <c>status</c> names statuses of RN-187.</summary>
    public static void CheckStatus(IReadOnlyList<string> status, List<Error> errors)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(errors);
        if (status.Any(static value => !Statuses.Contains(value)))
        {
            errors.Add(CorrectionProposals.Invalid(
                "status", "El estado debe ser PendingEmployee, PendingApproval, Accepted, Rejected, NoResponse, EmployerResolved o Withdrawn."));
        }
    }

    /// <summary>The size of the page is 1 to 200, and the cursor is one of a list with the same <paramref name="filters"/>.</summary>
    public static void CheckPage(int? limit, string? cursor, string filters, List<Error> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(CorrectionProposals.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (cursor is not null && After(cursor, filters) is null)
        {
            errors.Add(CorrectionProposals.Invalid("cursor", "El cursor no es válido o es de una lista con otros filtros."));
        }
    }

    /// <summary>The values of a filter in their canonical form: without repetitions and in order.</summary>
    public static string Canonical(IReadOnlyList<string> values) => string.Join(',', values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    /// <summary>Where the previous page ended, or null when the cursor does not decode or is of another list.</summary>
    public static PageMark? After(string? cursor, string filters)
    {
        if (NameCursor.Decode(cursor, filters) is not { } decoded
            || decoded.Name.Length is 0 or > 19
            || !decoded.Name.All(char.IsAsciiDigit)
            || !long.TryParse(decoded.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks > DateTime.MaxValue.Ticks)
        {
            return null;
        }

        return new PageMark(new DateTime(ticks, DateTimeKind.Utc), decoded.Id);
    }

    /// <summary>The cursor of the page after the one that ends with <paramref name="last"/>.</summary>
    public static string Next(PunchCorrection last, string filters)
    {
        ArgumentNullException.ThrowIfNull(last);
        return new NameCursor(last.ProposedAtUtc.Ticks.ToString(CultureInfo.InvariantCulture), last.Id).Encode(filters);
    }

    /// <summary>Where the previous page ended: when its last correction was proposed, and its id.</summary>
    public sealed record PageMark(DateTime ProposedAtUtc, Guid Id);
}
