using System.Buffers.Text;
using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Domain.Dashboards;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.Caching.Hybrid;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Dashboards;

/// <summary>
/// The board of the day (07 <c>GET /dashboards/today</c>; 04 MET-005, REP-003; RF-REP-001): the counters of the people within reach who have a row of the
/// daily fact today, with their presence live from TimeTracking. Every counter is a number of people; one whose source does not exist yet is null ("no
/// disponible"), never 0 (S2).
/// </summary>
/// <param name="AsOf">When it was computed (RFC 3339, UTC): the board is cached for 30 seconds, so it may be up to that old.</param>
/// <param name="Date">The date of today (<c>yyyy-MM-dd</c>): the one most of the rows share, each in its reference zone (RN-002).</param>
/// <param name="MetricVersion">The version of the definitions of 04 (<c>met/v1</c>).</param>
/// <param name="Counters">The counters.</param>
/// <param name="PresenceRate">Present among the scheduled over the scheduled (MET-005 <c>TasaPresencia</c>).</param>
[ImmutableObject(true)]
internal sealed record TodayBoardView(string AsOf, string Date, string MetricVersion, TodayBoardCounters Counters, TodayBoardRate PresenceRate);

/// <summary>The counters of the board of the day (MET-005, 07 <c>/team/today</c> <c>counters</c>), each a number of people.</summary>
/// <param name="Scheduled">Scheduled today whose expected start already came (<c>PROG_hoy</c>).</param>
/// <param name="Present">Working or on a break now (RN-022), scheduled or not.</param>
/// <param name="Working">Working now.</param>
/// <param name="OnBreak">On a break now.</param>
/// <param name="NotRegistered">Scheduled, without an entry today, past their expected start and its threshold.</param>
/// <param name="Remote">Of the scheduled or present, working remotely today.</param>
/// <param name="UnderReview">With some punch of today under review (RN-030).</param>
/// <param name="MissingPunches">With some missing punch of today still open (RN-025).</param>
/// <param name="WithoutAgreement">Without an agreement in force today (MET-045 <c>SinConvenio</c>); null when some row predates the column.</param>
/// <param name="Late">With a late arrival: null until the notices of BLK-F2-005.</param>
/// <param name="LateNotified">With a notice of late arrival pending: null until BLK-F2-005.</param>
/// <param name="AbsentJustified">Absent with a cause: null until the absences of BLK-F2-010.</param>
/// <param name="Traveling">On a trip: null until the trips arrive.</param>
/// <param name="Alerts">With an alert of limits (RN-088): null until the alerts arrive.</param>
/// <param name="KiosksOffline">Kiosks without connection (UX-070): null until the kiosks of BLK-F1-013.</param>
[ImmutableObject(true)]
internal sealed record TodayBoardCounters(
    int Scheduled,
    int Present,
    int Working,
    int OnBreak,
    int NotRegistered,
    int? Remote,
    int? UnderReview,
    int? MissingPunches,
    int? WithoutAgreement,
    int? Late,
    int? LateNotified,
    int? AbsentJustified,
    int? Traveling,
    int? Alerts,
    int? KiosksOffline);

/// <summary>A rate of the board with its parts.</summary>
/// <param name="Value">The rate, from 0 to 1; null when nobody is scheduled yet.</param>
/// <param name="Numerator">Its numerator.</param>
/// <param name="Denominator">Its denominator.</param>
[ImmutableObject(true)]
internal sealed record TodayBoardRate(decimal? Value, long Numerator, long Denominator);

/// <summary>
/// What the board of the day asks for: the scope of the permission, the team the caller narrowed it to (<c>scope=direct|chain</c>), and the filters.
/// </summary>
/// <param name="Scope">The scope of <c>Team.View</c> of the caller.</param>
/// <param name="Team">The team of the caller when they narrowed to it; null otherwise.</param>
/// <param name="WorkSiteId">Only the rows of this work site.</param>
/// <param name="DepartmentId">Only the rows of this department.</param>
internal sealed record TodayBoardRequest(EmployeeScope Scope, EmployeeScope? Team, Guid? WorkSiteId, Guid? DepartmentId);

/// <summary>
/// The pure part of the board of the day (BLK-F1-032 part 32c-1): which row of each worker is of today, what the classifier of 32a reads from it, the
/// counters, the tag of the answer and the key of the cache.
/// </summary>
/// <remarks>
/// <para>
/// SUPUESTO (S7, refined): "today" is, for each worker, the date of today in the reference zone of their row (RN-002, 07 §1.8), read among the dates around
/// today in the default zone of a tenant (06 §10.1), which the nightly sweep already creates (S8). A tenant with work sites in two zones sees each one with
/// its own today; the answer carries the date most rows share.
/// </para>
/// <para>
/// SUPUESTO (S6 for today): the scope is the one of today (<c>IEmployeeScopeFilter</c>), and so is the structure of the date of today, so the
/// intersection of 04 is the scope itself. <c>workSiteId</c> and <c>departmentId</c> filter by the work site and the department of the row; the
/// department is exact, without its subtree, until the subtree reaches Reporting (part 32d-1).
/// </para>
/// </remarks>
internal static class TodayBoard
{
    /// <summary>How long a board stays in the cache (05 §11.2: "caché 30 s por (tenant, alcance)").</summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    /// <summary>The zone whose today anchors the dates read (06 §10.1: the default zone of a tenant).</summary>
    public static readonly DateTimeZone AnchorZone = JornadaTzdb.Provider[DailyFactRows.FallbackTimeZone];

    /// <summary>The options of the entries of the cache: the same life in memory and in the distributed cache, if there were one.</summary>
    public static readonly HybridCacheEntryOptions EntryOptions = new() { Expiration = CacheDuration, LocalCacheExpiration = CacheDuration };

    /// <summary>How an instant of a board is written (RFC 3339 in UTC, to the millisecond).</summary>
    public static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>
    /// The team the caller narrows the board to (07 <c>scope=direct|chain</c>, as in <c>/team/today</c>): <c>direct</c>, their direct reports;
    /// <c>chain</c>, their whole chain; nothing, the whole scope of the permission. False for any other value.
    /// </summary>
    /// <param name="scope">The parameter.</param>
    /// <param name="reach">The reach; null without the parameter.</param>
    public static bool TryParseReach(string? scope, out ManagerReach? reach)
    {
        (var valid, reach) = scope switch
        {
            null or "" => (true, (ManagerReach?)null),
            "direct" => (true, ManagerReach.DirectReports),
            "chain" => (true, ManagerReach.WholeChain),
            _ => (false, null),
        };
        return valid;
    }

    /// <summary>
    /// The workers both lists reach: null stands for the whole tenant (<c>EmployeesAsync</c>), so it is the other list; narrowing never widens.
    /// </summary>
    public static IReadOnlyCollection<EmployeeId>? Intersect(IReadOnlyCollection<EmployeeId>? scope, IReadOnlyCollection<EmployeeId>? team) =>
        (scope, team) switch
        {
            (null, _) => team,
            (_, null) => scope,
            _ => [.. scope.Intersect(team)],
        };

    /// <summary>
    /// The row of today of each worker: the one whose date is today in its reference zone at <paramref name="now"/>; the later one if two dates are today in
    /// two zones (a transfer between zones around midnight).
    /// </summary>
    public static IReadOnlyList<DailyEmployeeFact> Today(IEnumerable<DailyEmployeeFact> rows, Instant now)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return
        [
            .. rows
                .Where(row => LocalDate.FromDateOnly(row.WorkdayDate) == now.InZone(DailyFactRows.ZoneOf(row.ReferenceTimeZone)).Date)
                .GroupBy(static row => row.EmployeeId)
                .Select(static group => group.MaxBy(static row => row.WorkdayDate)!)
                .OrderBy(static row => row.EmployeeId.Value),
        ];
    }

    /// <summary>
    /// What the classifier of 32a reads of a worker: scheduled per <c>PROG</c> (<see cref="MetricSets.InProg"/>), the expected start and its threshold, the
    /// modality of the day, and the presence; without a presence, out of work and with nothing in review (a worker who never punched).
    /// </summary>
    /// <remarks>SUPUESTO: a row without a threshold (written before part 32b-3) has none: the sweep fills it the next night (S18).</remarks>
    public static PresenceInput Input(DailyEmployeeFact fact, EmployeePresence? presence)
    {
        ArgumentNullException.ThrowIfNull(fact);
        var row = fact.ToFactRow();
        return new PresenceInput(
            fact.EmployeeId,
            MetricSets.InProg(row),
            fact.ExpectedStartUtc is { } start ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(start, DateTimeKind.Utc)) : null,
            Duration.FromMinutes(Math.Max(fact.RegistrationGraceMinutes ?? 0, 0)),
            presence?.State switch
            {
                LiveWorkStateCode.Working => LiveWorkState.Working,
                LiveWorkStateCode.OnBreak => LiveWorkState.OnBreak,
                _ => LiveWorkState.Off,
            },
            presence?.FirstClockIn,
            row.WorkMode,
            presence?.PunchesUnderReview ?? 0);
    }

    /// <summary>
    /// The board of <paramref name="rows"/> (one per worker, of today) at <paramref name="now"/>: MET-005 without a chosen shift, plus the missing punches and
    /// the agreements of the rows. <paramref name="anchor"/> is the date when there is no row.
    /// </summary>
    public static TodayBoardView View(
        IReadOnlyCollection<DailyEmployeeFact> rows, IReadOnlyDictionary<EmployeeId, EmployeePresence> presence, Instant now, LocalDate anchor)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(presence);
        var counters = PresenceClassifier.Count(rows.Select(row => Input(row, presence.GetValueOrDefault(row.EmployeeId))), now, shiftChosen: false);
        int? withoutAgreement = rows.Any(static row => row.AgreementStatus is null)
            ? null
            : rows.Count(static row => row.AgreementStatus is nameof(AgreementStatus.WithoutAgreement) or nameof(AgreementStatus.Declined));
        var date = SharedDate(rows, anchor);
        var rate = counters.PresenceRate;
        return new TodayBoardView(
            InstantText.Format(now),
            LocalDatePattern.Iso.Format(date),
            MetricVersion.Current,
            new TodayBoardCounters(
                counters.Scheduled,
                counters.Present,
                counters.Working,
                counters.OnBreak,
                counters.NotRegistered,
                counters.Remote,
                counters.UnderReview,
                rows.Count(static row => row.MissingPunchOpenCount > 0),
                withoutAgreement,
                counters.Late,
                counters.LateNoticePending,
                counters.JustifiedAbsent,
                counters.OnTrip,
                counters.Alerts,
                KiosksOffline: null),
            new TodayBoardRate(rate.Value, rate.Numerator ?? 0, rate.Denominator ?? 0));
    }

    /// <summary>The date most of <paramref name="rows"/> share (the later one on a tie); <paramref name="anchor"/> when there is no row.</summary>
    public static LocalDate SharedDate(IEnumerable<DailyEmployeeFact> rows, LocalDate anchor) =>
        rows
            .GroupBy(static row => row.WorkdayDate)
            .OrderByDescending(static group => group.Count())
            .ThenByDescending(static group => group.Key)
            .Select(static group => (DateOnly?)group.Key)
            .FirstOrDefault() is { } shared
            ? LocalDate.FromDateOnly(shared)
            : anchor;

    /// <summary>
    /// The weak <c>ETag</c> of a board: the first 12 bytes of the SHA-256 of its date and its counters, in base64url. The moment it was computed is not in it,
    /// so a poll that finds the same counters gets its 304 even after the cache renewed the board.
    /// </summary>
    public static string Tag(TodayBoardView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var counters = view.Counters;
        var rate = view.PresenceRate;
        int?[] values =
        [
            counters.Scheduled, counters.Present, counters.Working, counters.OnBreak, counters.NotRegistered, counters.Remote, counters.UnderReview,
            counters.MissingPunches, counters.WithoutAgreement, counters.Late, counters.LateNotified, counters.AbsentJustified, counters.Traveling,
            counters.Alerts, counters.KiosksOffline,
        ];
        var content = string.Join(
            '|',
            [view.Date, view.MetricVersion, .. values.Select(static value => value?.ToString(CultureInfo.InvariantCulture) ?? "-"),
             rate.Numerator.ToString(CultureInfo.InvariantCulture), rate.Denominator.ToString(CultureInfo.InvariantCulture)]);
        return "W/\"" + Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(content)).AsSpan(0, 12)) + "\"";
    }

    /// <summary>Whether <c>If-None-Match</c> names <paramref name="tag"/>: the weak comparison of RFC 9110 §13.1.2, over a list of tags or <c>*</c>.</summary>
    public static bool Matches(string? ifNoneMatch, string tag)
    {
        ArgumentException.ThrowIfNullOrEmpty(tag);
        if (string.IsNullOrWhiteSpace(ifNoneMatch))
        {
            return false;
        }

        var opaque = Opaque(tag);
        return ifNoneMatch.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(candidate => candidate == "*" || string.Equals(Opaque(candidate), opaque, StringComparison.Ordinal));

        static string Opaque(string entityTag) => entityTag.StartsWith("W/", StringComparison.Ordinal) ? entityTag[2..] : entityTag;
    }

    /// <summary>
    /// The key of the cache of a board (05 §11.2): the tenant, the permission, what the scope reaches (never a name), the team, the filters and the date of
    /// the anchor. Two people with the same scope share it; two tenants never do.
    /// </summary>
    public static string CacheKey(TenantId tenant, TodayBoardRequest request, Instant now)
    {
        ArgumentNullException.ThrowIfNull(request);
        var date = LocalDatePattern.Iso.Format(now.InZone(AnchorZone).Date);
        return string.Join(
            ':',
            "jornada:dashboards:today",
            tenant.Value.ToString("N", CultureInfo.InvariantCulture),
            Permissions.TeamView.Value,
            ScopeKey(request.Scope),
            request.Team is { } team ? ScopeKey(team) : "-",
            request.WorkSiteId?.ToString("N", CultureInfo.InvariantCulture) ?? "-",
            request.DepartmentId?.ToString("N", CultureInfo.InvariantCulture) ?? "-",
            date);
    }

    /// <summary>
    /// What a scope reaches inside a cache key: <c>all</c> and <c>none</c> as they are, any other scope as the SHA-256 of <see cref="Describe"/> in base64url
    /// (43 characters), so the key keeps its length whatever the number of units (HybridCache does not store a key past its <c>MaximumKeyLength</c>, 1024
    /// by default).
    /// </summary>
    public static string ScopeKey(EmployeeScope scope)
    {
        var described = Describe(scope);
        return described is "all" or "none" ? described : Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(described)));
    }

    /// <summary>What a scope reaches, as a stable text of ids: the whole tenant, nothing, or its person, records, team and units in order.</summary>
    public static string Describe(EmployeeScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.IsWholeTenant)
        {
            return "all";
        }

        if (scope.IsNothing)
        {
            return "none";
        }

        var units = string.Join(
            ',', scope.Units.Select(static unit => unit.Type + "." + unit.Id.ToString("N", CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal));
        var team = scope.IncludesTeam ? scope.TeamReach.ToString() : "-";
        return $"e.{scope.Employee?.Value.ToString("N", CultureInfo.InvariantCulture) ?? "-"};s.{(scope.IncludesOwnRecords ? 1 : 0)};t.{team};u.{units}";
    }
}
