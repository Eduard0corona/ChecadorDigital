using System.Globalization;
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

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>A page of the review inbox (07 API-PunchReviews, RF-VER-014), by severity and then by age.</summary>
/// <param name="Items">The punches of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record PunchReviewPage(IReadOnlyList<PunchReviewItem> Items, string? NextCursor);

/// <summary>
/// A punch of the review inbox: its summary, its worker, its risk and its signals by their code (whoever reads the inbox may review the punches of that
/// worker, <c>PunchReview.View</c>). No coordinates and no selfie: the evidence is read in the detail (04 REP-018, D31).
/// </summary>
/// <param name="Punch">The punch, as the search answers it (07 <c>PunchSummary</c>).</param>
/// <param name="Employee">Its worker.</param>
/// <param name="MaxSeverity">The highest severity among its signals (06 ENT-PunchView), or null without signals.</param>
/// <param name="RiskScore">The sum of the weights of its signals (06 ENT-PunchView).</param>
/// <param name="Signals">Its signals, in the order of the detail (07 <c>SignalView</c>, with their code).</param>
/// <param name="StatusSince">Since when it has its status in force: its last change of status or, without one, when it was recorded (RFC 3339 UTC with milliseconds).</param>
internal sealed record PunchReviewItem(
    PunchSummary Punch, ReviewedEmployee Employee, string? MaxSeverity, short RiskScore, IReadOnlyList<SignalView> Signals, string StatusSince);

/// <summary>The worker of a punch of the review inbox (04 REP-018, "trabajador").</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="DisplayName">The name the tenant shows of them (06 ENT-Employee <c>DisplayName</c>); a personal datum, shown only to whoever reviews them.</param>
internal sealed record ReviewedEmployee(Guid EmployeeId, string DisplayName);

/// <summary>
/// The review inbox (07 API-PunchReviews: <c>GET /punch-reviews?status=UnderReview&amp;severity=&amp;signal=&amp;workSiteId=&amp;from=&amp;to=</c>,
/// RF-VER-014: "Lista filtrable por centro, motivo, fecha y riesgo"), "ordenada por severidad y antigüedad", by pages of a cursor. The scope of the caller
/// for <c>PunchReview.View</c> bounds the workers (05 §4.6); a work site named by the filters that does not exist is not found (07 §2.3).
/// </summary>
/// <param name="Scope">The scope of the caller for <c>PunchReview.View</c>.</param>
/// <param name="Status">Only the punches whose status in force is one of these (07 <c>PunchStatus</c>); <c>UnderReview</c> when empty.</param>
/// <param name="Severity">Only the punches whose highest severity is one of these; all of them when empty.</param>
/// <param name="Signal">Only the punches with at least one of these signals (06 §3.6.1); all of them when empty.</param>
/// <param name="WorkSiteId">Only the punches recorded at this work site.</param>
/// <param name="From">The first business date (07 §1.5: <c>YYYY-MM-DD</c>, inclusive) in the zone of reference of each punch, or null.</param>
/// <param name="To">The last business date (inclusive), or null.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListPunchReviewsQuery(
    EmployeeScope Scope,
    IReadOnlyList<string> Status,
    IReadOnlyList<string> Severity,
    IReadOnlyList<string> Signal,
    Guid? WorkSiteId,
    string? From,
    string? To,
    int? Limit,
    string? Cursor)
    : IQuery<PunchReviewPage>;

/// <summary>The shape of the filters; never the values in the messages.</summary>
internal sealed class ListPunchReviewsValidator : IValidator<ListPunchReviewsQuery>
{
    private static readonly HashSet<string> Severities = new(RiskSignalVocabulary.Severities, StringComparer.Ordinal);

    private static readonly HashSet<string> Signals = new(RiskSignalVocabulary.Codes, StringComparer.Ordinal);

    public IReadOnlyList<Error> Validate(ListPunchReviewsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Status.Any(static status => !SearchPunchesHandler.Statuses.Contains(status)))
        {
            errors.Add(Invalid("status", "El estado debe ser Valid, UnderReview o Invalidated."));
        }

        if (instance.Severity.Any(static severity => !Severities.Contains(severity)))
        {
            errors.Add(Invalid("severity", "La severidad debe ser Info, Low, Medium o High."));
        }

        if (instance.Signal.Any(static signal => !Signals.Contains(signal)))
        {
            errors.Add(Invalid("signal", "La señal no es una del catálogo."));
        }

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

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && ListPunchReviewsHandler.After(instance) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una búsqueda con otros filtros."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Reads one page of the inbox: the highest severity first (<c>High</c>, <c>Medium</c>, <c>Low</c>, <c>Info</c>, then the punches without signals), and
/// within a severity the oldest punch first by its original time, then by id; each with its summary (<see cref="PunchViews.ReadAsync"/>), the name of its
/// worker (Organization), its signals and since when it has its status.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> "antigüedad" is the age of the punch (its original time, the oldest first), the order a reviewer clears a backlog in; the time in its
/// status (<see cref="PunchReviewItem.StatusSince"/>) is answered for the indicator of SLA of UX-071. The filter <c>severity</c> is the highest severity
/// of the punch (06 ENT-PunchView <c>MaxSeverity</c>), and <c>signal</c> reads <c>time.RiskSignal</c>, which holds the signals from BLK-F1-018 part 18a
/// onwards. The business dates are read as the search reads them (<see cref="SearchPunchesHandler.WithinDatesAsync"/>).
/// </remarks>
internal sealed class ListPunchReviewsHandler(
    TimeTrackingDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, IMunicipalityLocator municipalities, IIntegrityLedger ledger)
    : IQueryHandler<ListPunchReviewsQuery, PunchReviewPage>
{
    // The ranks of the severities in the order of the inbox: the highest first, and a punch without signals last.
    private const int HighRank = 4;

    private const int MediumRank = 3;

    private const int LowRank = 2;

    private const int InfoRank = 1;

    private const int NoSignalRank = 0;

    public async Task<Result<PunchReviewPage>> Handle(ListPunchReviewsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.WorkSiteId is { } site
            && (await organization.GetWorkSiteNamesAsync([site], cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay un centro de trabajo con ese id.");
        }

        var reached = await query.Scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);
        if (reached is { Count: 0 })
        {
            return new PunchReviewPage([], NextCursor: null);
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

        var statuses = StatusesOf(query);
        views = views.Where(view => statuses.Contains(view.CurrentStatus));
        var severities = query.Severity.Distinct(StringComparer.Ordinal).ToList();
        if (severities.Count > 0)
        {
            views = views.Where(view => view.MaxSeverity != null && severities.Contains(view.MaxSeverity));
        }

        var codes = query.Signal.Distinct(StringComparer.Ordinal).ToList();
        if (codes.Count > 0)
        {
            var signals = context.RiskSignals.AsNoTracking();
            views = views.Where(view => signals.Any(signal => signal.PunchId == view.PunchId && codes.Contains(signal.SignalCode)));
        }

        var from = query.From is not null && BusinessDates.TryParse(query.From, out var start) ? start : null;
        var to = query.To is not null && BusinessDates.TryParse(query.To, out var end) ? end : null;
        if (from is not null || to is not null)
        {
            punches = await SearchPunchesHandler.WithinDatesAsync(punches, from, to, cancellationToken).ConfigureAwait(false);
        }

        var rows = views
            .Join(punches, static view => view.PunchId, static punch => punch.Id, static (view, punch) => new { view, punch })
            .Select(static row => new
            {
                row.view,
                row.punch,
                Rank = row.view.MaxSeverity == nameof(Domain.Severity.High) ? HighRank
                    : row.view.MaxSeverity == nameof(Domain.Severity.Medium) ? MediumRank
                    : row.view.MaxSeverity == nameof(Domain.Severity.Low) ? LowRank
                    : row.view.MaxSeverity == nameof(Domain.Severity.Info) ? InfoRank
                    : NoSignalRank,
            });
        if (After(query) is { } after)
        {
            // Keyset: the punches after the last one of the previous page in the same order. The ids are compared by SQL Server, as it sorts them.
            rows = rows.Where(row => row.Rank < after.Rank
                || (row.Rank == after.Rank && row.view.OriginalOccurredAtUtc > after.OccurredAtUtc)
                || (row.Rank == after.Rank && row.view.OriginalOccurredAtUtc == after.OccurredAtUtc && row.view.PunchId > after.Id));
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var page = await rows
            .OrderByDescending(static row => row.Rank)
            .ThenBy(static row => row.view.OriginalOccurredAtUtc)
            .ThenBy(static row => row.view.PunchId)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var kept = page.Take(limit).ToList();
        var next = page.Count > limit
            ? new NameCursor(Mark(kept[^1].Rank, kept[^1].view.OriginalOccurredAtUtc), kept[^1].view.PunchId).Encode(Filters(query))
            : null;
        var items = kept.Select(static row => new StoredPunch(row.punch, row.view)).ToList();
        return new PunchReviewPage(await ItemsAsync(items, cancellationToken).ConfigureAwait(false), next);
    }

    /// <summary>The filters of the inbox as its cursor keeps them, in their canonical form: a cursor of another search is refused.</summary>
    internal static string Filters(ListPunchReviewsQuery query) =>
        string.Join(
            '&',
            "status=" + string.Join(',', StatusesOf(query).Order(StringComparer.Ordinal)),
            "severity=" + Canonical(query.Severity),
            "signal=" + Canonical(query.Signal),
            "workSiteId=" + query.WorkSiteId?.ToString("D", CultureInfo.InvariantCulture),
            "from=" + query.From,
            "to=" + query.To);

    /// <summary>Where the previous page ended, or null when the cursor does not decode or is of another search.</summary>
    internal static PageMark? After(ListPunchReviewsQuery query)
    {
        if (NameCursor.Decode(query.Cursor, Filters(query)) is not { } cursor
            || cursor.Name.Split(':') is not [var rank, var time]
            || rank is not [>= '0' and <= '4']
            || time.Length is 0 or > 19
            || !time.All(char.IsAsciiDigit)
            || !long.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks > DateTime.MaxValue.Ticks)
        {
            return null;
        }

        return new PageMark(rank[0] - '0', new DateTime(ticks, DateTimeKind.Utc), cursor.Id);
    }

    private static string Mark(int rank, DateTime occurredAtUtc) =>
        string.Create(CultureInfo.InvariantCulture, $"{rank}:{occurredAtUtc.Ticks}");

    private static List<string> StatusesOf(ListPunchReviewsQuery query) =>
        query.Status.Count == 0 ? [nameof(PunchStatus.UnderReview)] : query.Status.Distinct(StringComparer.Ordinal).ToList();

    private static string Canonical(IReadOnlyList<string> values) => string.Join(',', values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    /// <summary>
    /// The items of the page: the summaries, then the names of the workers, the signals and the last changes of status of the punches, one query per kind.
    /// </summary>
    /// <exception cref="InvalidOperationException">The worker of a punch is not an employee of its tenant: the data of the tenant is inconsistent.</exception>
    private async Task<IReadOnlyList<PunchReviewItem>> ItemsAsync(List<StoredPunch> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var summaries = await PunchViews.ReadAsync(rows, organization, municipalities, ledger, cancellationToken).ConfigureAwait(false);
        var names = await organization.GetEmployeeDisplayNamesAsync([.. rows.Select(static row => row.Punch.EmployeeId).Distinct()], cancellationToken)
            .ConfigureAwait(false);
        Guid[] ids = [.. rows.Select(static row => row.Punch.Id)];
        var signals = (await context.RiskSignals.AsNoTracking().Where(signal => ids.Contains(signal.PunchId)).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToLookup(static signal => signal.PunchId);
        var changed = await context.PunchStatusChanges.AsNoTracking()
            .Where(change => ids.Contains(change.PunchId))
            .GroupBy(static change => change.PunchId)
            .Select(static group => new { PunchId = group.Key, Last = group.Max(static change => change.RecordedAtUtc) })
            .ToDictionaryAsync(static row => row.PunchId, static row => row.Last, cancellationToken)
            .ConfigureAwait(false);
        return
        [
            .. rows.Select((row, index) => new PunchReviewItem(
                summaries[index],
                new ReviewedEmployee(
                    row.Punch.EmployeeId.Value,
                    names.TryGetValue(row.Punch.EmployeeId, out var name)
                        ? name
                        : throw new InvalidOperationException("The worker of a punch is not an employee of its tenant.")),
                row.View.MaxSeverity,
                row.View.RiskScore,
                [
                    .. RiskSignalVocabulary.Ordered(signals[row.Punch.Id])
                        .Select(static signal => new SignalView(signal.Code.ToString(), ReviewCategory.Of(signal.Code).ToString(), signal.Severity.ToString())),
                ],
                PunchViews.InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(
                    changed.TryGetValue(row.Punch.Id, out var last) ? last : row.Punch.RecordedAtUtc, DateTimeKind.Utc))))),
        ];
    }

    /// <summary>Where the previous page ended: the rank of its severity, its original time and its id.</summary>
    internal sealed record PageMark(int Rank, DateTime OccurredAtUtc, Guid Id);
}
