using System.Globalization;
using System.Linq.Expressions;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Geography;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The search of punches by HR or a manager (07 §4: <c>GET /punches?employeeId=&amp;workSiteId=&amp;from=&amp;to=&amp;status=&amp;folio=</c>, RF-MAR-012
/// CA1: "RH puede buscar el marcaje por ese folio"), newest first and by pages of a cursor. The scope of the caller for <c>Punch.View</c> bounds the
/// workers (05 §4.6); a worker or a work site named by the filters that the caller cannot see is not found (07 §2.3), the same as one of another tenant.
/// </summary>
/// <param name="Scope">The scope of the caller for <c>Punch.View</c>.</param>
/// <param name="EmployeeId">Only the punches of this worker.</param>
/// <param name="WorkSiteId">Only the punches recorded at this work site.</param>
/// <param name="From">The first business date (07 §1.5: <c>YYYY-MM-DD</c>, inclusive) in the zone of reference of each punch, or null.</param>
/// <param name="To">The last business date (inclusive), or null.</param>
/// <param name="Status">Only the punches whose status in force is one of these (07 <c>PunchStatus</c>); all of them when empty.</param>
/// <param name="Folio">Only the punches with this folio, as a person writes it (<see cref="Domain.Folio.TryNormalize"/>).</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record SearchPunchesQuery(
    EmployeeScope Scope, Guid? EmployeeId, Guid? WorkSiteId, string? From, string? To, IReadOnlyList<string> Status, string? Folio, int? Limit, string? Cursor)
    : IQuery<PunchPage>;

/// <summary>The shape of the search; never the values in the messages.</summary>
internal sealed class SearchPunchesValidator : IValidator<SearchPunchesQuery>
{
    public IReadOnlyList<Error> Validate(SearchPunchesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        LocalDate? from = null;
        LocalDate? to = null;
        if (instance.From is not null && !BusinessDates.TryParse(instance.From, out from))
        {
            errors.Add(Invalid("from", "La fecha inicial debe ser una fecha AAAA-MM-DD."));
        }

        if (instance.To is not null && !BusinessDates.TryParse(instance.To, out to))
        {
            errors.Add(Invalid("to", "La fecha final debe ser una fecha AAAA-MM-DD."));
        }

        if (from is { } start && to is { } end && end < start)
        {
            errors.Add(Invalid("to", "La fecha final no puede ser anterior a la inicial."));
        }

        if (instance.Status.Any(static status => !SearchPunchesHandler.Statuses.Contains(status)))
        {
            errors.Add(Invalid("status", "El estado debe ser Valid, UnderReview o Invalidated."));
        }

        if (instance.Folio is not null && !Folio.TryNormalize(instance.Folio, out _))
        {
            errors.Add(Invalid("folio", "El folio debe tener la forma J-XXXXX-XXXXX."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && SearchPunchesHandler.After(instance) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una búsqueda con otros filtros."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Reads one page of the punches in reach, newest first by their original time and id (the order of <c>/me/punches</c>), each with its punch, the name of
/// its work site and the fingerprint of its entry (<see cref="PunchViews.ReadAsync"/>).
/// </summary>
/// <remarks>
/// The scope comes from Organization as the list of the workers it reaches today (<see cref="EmployeeScopeQueries.EmployeesAsync"/>): the context of
/// TimeTracking cannot translate the predicate over the tables of the structure (05 §3.4). The business dates are read in the zone of reference of each
/// punch (07 §1.8, Z3: <c>Punch.ReferenceTimeZone</c>): the search first reads which zones hold punches around the dates, then keeps, for each zone, the
/// instants between its midnights, all in one predicate SQL Server evaluates with the keyset of the page.
/// </remarks>
internal sealed class SearchPunchesHandler(
    TimeTrackingDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, IMunicipalityLocator municipalities, IIntegrityLedger ledger)
    : IQueryHandler<SearchPunchesQuery, PunchPage>
{
    /// <summary>The statuses of 07 <c>PunchStatus</c> a punch can have in force (06 ENT-PunchView <c>CurrentStatus</c>).</summary>
    public static readonly IReadOnlySet<string> Statuses = new HashSet<string>(
        [nameof(PunchStatus.Valid), nameof(PunchStatus.UnderReview), nameof(PunchStatus.Invalidated)], StringComparer.Ordinal);

    public async Task<Result<PunchPage>> Handle(SearchPunchesQuery query, CancellationToken cancellationToken)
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

        if (query.WorkSiteId is { } site
            && (await organization.GetWorkSiteNamesAsync([site], cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay un centro de trabajo con ese id.");
        }

        if (reached is { Count: 0 })
        {
            return new PunchPage([], NextCursor: null);
        }

        var punches = context.Punches.AsNoTracking();
        var views = context.PunchViews.AsNoTracking();
        if (reached is not null)
        {
            var workers = reached.ToList();
            views = views.Where(view => workers.Contains(view.EmployeeId));
            punches = punches.Where(punch => workers.Contains(punch.EmployeeId));
        }

        if (query.WorkSiteId is { } workSite)
        {
            punches = punches.Where(punch => punch.WorkSiteId == workSite);
        }

        if (query.Folio is not null && Folio.TryNormalize(query.Folio, out var folio))
        {
            punches = punches.Where(punch => punch.Folio == folio);
        }

        var statuses = query.Status.Distinct(StringComparer.Ordinal).ToList();
        if (statuses.Count > 0)
        {
            views = views.Where(view => statuses.Contains(view.CurrentStatus));
        }

        var from = query.From is not null && BusinessDates.TryParse(query.From, out var start) ? start : null;
        var to = query.To is not null && BusinessDates.TryParse(query.To, out var end) ? end : null;
        if (from is not null || to is not null)
        {
            punches = await WithinDatesAsync(punches, from, to, cancellationToken).ConfigureAwait(false);
        }

        if (After(query) is { } after)
        {
            // Keyset: the punches after the last one of the previous page in the same order. The ids are compared by SQL Server, as it sorts them.
            views = views.Where(view => view.OriginalOccurredAtUtc < after.OccurredAtUtc
                || (view.OriginalOccurredAtUtc == after.OccurredAtUtc && view.PunchId < after.Id));
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var page = await views
            .Join(punches, static view => view.PunchId, static punch => punch.Id, static (view, punch) => new { view, punch })
            .OrderByDescending(static row => row.view.OriginalOccurredAtUtc)
            .ThenByDescending(static row => row.view.PunchId)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).Select(static row => new StoredPunch(row.punch, row.view)).ToList();
        var next = page.Count > limit
            ? new NameCursor(items[^1].View.OriginalOccurredAtUtc.Ticks.ToString(CultureInfo.InvariantCulture), items[^1].View.PunchId).Encode(Filters(query))
            : null;
        return new PunchPage([.. await PunchViews.ReadAsync(items, organization, municipalities, ledger, cancellationToken).ConfigureAwait(false)], next);
    }

    /// <summary>The filters of the search as its cursor keeps them, in their canonical form: a cursor of another search is refused.</summary>
    internal static string Filters(SearchPunchesQuery query) =>
        string.Join(
            '&',
            "employeeId=" + query.EmployeeId?.ToString("D", CultureInfo.InvariantCulture),
            "workSiteId=" + query.WorkSiteId?.ToString("D", CultureInfo.InvariantCulture),
            "from=" + query.From,
            "to=" + query.To,
            "status=" + string.Join(',', query.Status.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)),
            "folio=" + (query.Folio is not null && Folio.TryNormalize(query.Folio, out var folio) ? folio : query.Folio));

    /// <summary>The original time and the id of the last punch of the previous page, or null when the cursor does not decode or is of another search.</summary>
    internal static PageMark? After(SearchPunchesQuery query) =>
        NameCursor.Decode(query.Cursor, Filters(query)) is { } cursor
        && cursor.Name.Length is > 0 and <= 19
        && cursor.Name.All(char.IsAsciiDigit)
        && long.TryParse(cursor.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
        && ticks <= DateTime.MaxValue.Ticks
            ? new PageMark(new DateTime(ticks, DateTimeKind.Utc), cursor.Id)
            : null;

    /// <summary>
    /// The punches whose time falls between the midnights of <paramref name="from"/> and of the day after <paramref name="to"/> in their zone of
    /// reference. The zones are the ones of the punches in a window wide enough for every offset (UTC−12 to UTC+14), read first.
    /// </summary>
    internal static async Task<IQueryable<Punch>> WithinDatesAsync(IQueryable<Punch> punches, LocalDate? from, LocalDate? to, CancellationToken cancellationToken)
    {
        var (earliest, latest) = BusinessDates.AnyZone(from, to);
        var around = punches.Where(punch => punch.ReferenceTimeZone != null);
        if (earliest is { } low)
        {
            around = around.Where(punch => punch.TrustedOccurredAtUtc >= low);
        }

        if (latest is { } high)
        {
            around = around.Where(punch => punch.TrustedOccurredAtUtc < high);
        }

        var zones = await around.Select(static punch => punch.ReferenceTimeZone!).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        return punches.Where(BusinessDates.Within(zones, from, to));
    }

    /// <summary>Where the previous page ended.</summary>
    internal sealed record PageMark(DateTime OccurredAtUtc, Guid Id);
}

/// <summary>
/// The business dates of a search (07 §1.5 and §1.8: <c>YYYY-MM-DD</c>, read in the zone of reference of the worker, Z3) as instants of each zone:
/// from the start of the first day to the start of the day after the last one, with NodaTime and the TZDB of the server (a day of 23 or 25 hours where
/// the zone changes its offset).
/// </summary>
internal static class BusinessDates
{
    private static readonly LocalDatePattern Iso = LocalDatePattern.Iso;

    // The dates a stored instant can carry with every offset around them: a DateTime holds years 1 to 9999.
    private static readonly LocalDate Earliest = new(1970, 1, 2);

    private static readonly LocalDate Latest = new(9999, 12, 30);

    /// <summary>A business date of 07 (<c>2027-01-15</c>) between 1970 and 9999.</summary>
    public static bool TryParse(string text, out LocalDate? date)
    {
        var result = Iso.Parse(text);
        date = result.Success && result.Value >= Earliest && result.Value <= Latest ? result.Value : null;
        return date is not null;
    }

    /// <summary>
    /// The instants every zone's window falls in: the start of <paramref name="from"/> at UTC+14 and the start of the day after <paramref name="to"/> at
    /// UTC−12. Null for an open end.
    /// </summary>
    public static (DateTime? Earliest, DateTime? Latest) AnyZone(LocalDate? from, LocalDate? to) =>
        (from?.AtMidnight().InUtc().ToInstant().Minus(Duration.FromHours(14)).ToDateTimeUtc(),
         to?.PlusDays(1).AtMidnight().InUtc().ToInstant().Plus(Duration.FromHours(12)).ToDateTimeUtc());

    /// <summary>The instants of the business dates in <paramref name="zone"/>: [start of <paramref name="from"/>, start of the day after <paramref name="to"/>).</summary>
    /// <exception cref="InvalidOperationException">The zone is not in the TZDB: it was validated when the punch was recorded.</exception>
    public static (DateTime? Start, DateTime? End) Window(string zone, LocalDate? from, LocalDate? to)
    {
        var tz = JornadaTzdb.Provider.GetZoneOrNull(zone)
            ?? throw new InvalidOperationException("The zone of reference of a stored punch is not in the TZDB: it was validated when the punch was recorded.");
        return (from is { } first ? tz.AtStartOfDay(first).ToInstant().ToDateTimeUtc() : null,
            to is { } last ? tz.AtStartOfDay(last.PlusDays(1)).ToInstant().ToDateTimeUtc() : null);
    }

    /// <summary>
    /// One predicate SQL Server evaluates: for each zone, a punch of that zone of reference whose time falls in the window of the dates in that zone. No
    /// zone, no punch.
    /// </summary>
    public static Expression<Func<Punch, bool>> Within(IReadOnlyCollection<string> zones, LocalDate? from, LocalDate? to)
    {
        ArgumentNullException.ThrowIfNull(zones);
        var punch = Expression.Parameter(typeof(Punch), "punch");
        var zoneOf = Expression.Property(punch, nameof(Punch.ReferenceTimeZone));
        var time = Expression.Property(punch, nameof(Punch.TrustedOccurredAtUtc));
        Expression body = Expression.Constant(false);
        foreach (var zone in zones.Order(StringComparer.Ordinal))
        {
            var (start, end) = Window(zone, from, to);
            Expression part = Expression.Equal(zoneOf, Parameter(zone));
            if (start is { } low)
            {
                part = Expression.AndAlso(part, Expression.GreaterThanOrEqual(time, Parameter(low)));
            }

            if (end is { } high)
            {
                part = Expression.AndAlso(part, Expression.LessThan(time, Parameter(high)));
            }

            body = Expression.OrElse(body, part);
        }

        return Expression.Lambda<Func<Punch, bool>>(body, punch);
    }

    // A value of a closure, so EF Core sends it as a parameter and not as a literal in the text of the query.
    private static MemberExpression Parameter<T>(T value) => Expression.Property(Expression.Constant(new Box<T>(value)), nameof(Box<T>.Value));

    private sealed record Box<T>(T Value);
}
