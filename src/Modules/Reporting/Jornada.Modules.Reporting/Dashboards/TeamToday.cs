using System.Buffers.Text;
using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Reporting.Domain.Dashboards;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Dashboards;

/// <summary>
/// "Mi equipo hoy" (07 <c>GET /team/today</c>; UX-050; RF-REP-001): the counters of the people within reach who have a row of the daily fact on the date,
/// and a page of them by urgency with their name. A counter whose source does not exist yet is null ("no disponible"), never 0 (S2).
/// </summary>
/// <param name="AsOf">When the board was computed (RFC 3339, UTC): it is cached for 30 seconds, so it may be up to that old.</param>
/// <param name="Date">The date (<c>yyyy-MM-dd</c>): the one asked for, or the one most rows of today share, each in its reference zone (RN-002).</param>
/// <param name="MetricVersion">The version of the definitions of 04 (<c>met/v1</c>).</param>
/// <param name="Shift">The shift chosen (<c>HH:mm</c>, the start of the schedule in the reference zone); null for the whole day.</param>
/// <param name="Counters">The counters of everyone within reach (of the shift, when chosen), not only those of the page (S16).</param>
/// <param name="Shifts">The shifts of the date, by their start, with how many people each one has: the selector of UX-050.</param>
/// <param name="People">The page of the people by urgency.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record TeamTodayView(
    string AsOf,
    string Date,
    string MetricVersion,
    string? Shift,
    TeamTodayCounters Counters,
    IReadOnlyList<TeamTodayShift> Shifts,
    IReadOnlyList<TeamTodayPerson> People,
    string? NextCursor);

/// <summary>The counters of "Mi equipo hoy" (07 <c>/team/today</c> <c>counters</c>; MET-005), each a number of people.</summary>
/// <param name="Scheduled">Scheduled (<c>PROG_hoy</c>): with a shift chosen, every scheduled person of it; if not, those whose start already came.</param>
/// <param name="Present">Working or on a break now (RN-022), scheduled or not.</param>
/// <param name="Working">Working now.</param>
/// <param name="OnBreak">On a break now.</param>
/// <param name="Late">With a late arrival: null until the notices of BLK-F2-005.</param>
/// <param name="LateNotified">With a notice of late arrival pending: null until BLK-F2-005.</param>
/// <param name="NotRegistered">Scheduled, without an entry, past their expected start and its threshold.</param>
/// <param name="AbsentJustified">Absent with a cause, without its type: null until the absences of BLK-F2-010.</param>
/// <param name="Traveling">On a trip: null until the trips arrive.</param>
/// <param name="Remote">Of the scheduled or present, working remotely.</param>
/// <param name="UnderReview">With some punch of the date under review (RN-030).</param>
/// <param name="Alerts">With an alert of limits (RN-088): null until the alerts arrive.</param>
[ImmutableObject(true)]
internal sealed record TeamTodayCounters(
    int Scheduled,
    int Present,
    int Working,
    int OnBreak,
    int? Late,
    int? LateNotified,
    int NotRegistered,
    int? AbsentJustified,
    int? Traveling,
    int? Remote,
    int? UnderReview,
    int? Alerts);

/// <summary>A shift of the date: its start (<c>HH:mm</c> in the reference zone, "Turno 22:00") and how many people have it.</summary>
[ImmutableObject(true)]
internal sealed record TeamTodayShift(string Start, int People);

/// <summary>A person of "Mi equipo hoy".</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="DisplayName">Their name as a list shows it; null when Organization no longer has it.</param>
/// <param name="Initials">The initials of the name, for the avatar of UX-050; null without a name.</param>
/// <param name="State">NotRegistered, Pending, Working, OnBreak, Finished or NotScheduled ("Sin registrar", never "Falta": S3).</param>
/// <param name="FirstClockIn">The first entry in force of the date (RFC 3339, UTC); null without one.</param>
/// <param name="ExpectedStart">The expected start (RFC 3339, UTC; for a flexible day, <c>LateRef</c>: RN-060); null without a schedule.</param>
/// <param name="WorkMode">The work mode of the date (RN-140): OnSite, Remote or Field.</param>
/// <param name="Flags">UnderReview (a punch "en revisión"), MissingPunch (a missing punch open) and WithoutAgreement, in that order.</param>
/// <param name="Local">The hours in the reference zone of the person (07 §1.8).</param>
internal sealed record TeamTodayPerson(
    Guid EmployeeId,
    string? DisplayName,
    string? Initials,
    string State,
    string? FirstClockIn,
    string? ExpectedStart,
    string WorkMode,
    IReadOnlyList<string> Flags,
    TeamTodayLocal Local);

/// <summary>The hours of a person in their reference zone, computed by the server (07 §1.8: "Entrada 08:57").</summary>
/// <param name="ReferenceTimeZone">The IANA zone of the work site of the row.</param>
/// <param name="FirstClockIn">The first entry, <c>HH:mm</c>.</param>
/// <param name="ExpectedStart">The expected start, <c>HH:mm</c>.</param>
[ImmutableObject(true)]
internal sealed record TeamTodayLocal(string ReferenceTimeZone, string? FirstClockIn, string? ExpectedStart);

/// <summary>
/// What the cache keeps of "Mi equipo hoy": everything but the names, which are read for each page and never leave the request (no name in a cache, a log
/// or a tag).
/// </summary>
[ImmutableObject(true)]
internal sealed record TeamTodayBoard(
    string AsOf, string Date, string? Shift, TeamTodayCounters Counters, IReadOnlyList<TeamTodayShift> Shifts, IReadOnlyList<TeamTodayEntry> Entries);

/// <summary>A person of the board without the name, with the key of their place in the order of urgency (<see cref="TeamToday.Page"/>).</summary>
[ImmutableObject(true)]
internal sealed record TeamTodayEntry(
    Guid EmployeeId,
    string Key,
    string State,
    string? FirstClockIn,
    string? ExpectedStart,
    string WorkMode,
    IReadOnlyList<string> Flags,
    TeamTodayLocal Local);

/// <summary>What "Mi equipo hoy" asks for: the scope of the permission, the team of the caller when narrowed, the shift and the date.</summary>
/// <param name="Scope">The scope of <c>Team.View</c> of the caller.</param>
/// <param name="Team">The team of the caller (<c>scope=direct|chain</c>); null for the whole scope of the permission.</param>
/// <param name="Shift">The minute of the day of the start of the shift (<c>ShiftStartLocalMinute</c>); null for the whole day.</param>
/// <param name="Date">The date asked for (today or yesterday); null for today of each worker (<see cref="TodayBoard.Today"/>).</param>
internal sealed record TeamTodayRequest(EmployeeScope Scope, EmployeeScope? Team, int? Shift, LocalDate? Date);

/// <summary>
/// The pure part of "Mi equipo hoy" (BLK-F1-032 part 32c-2): the parameters, the board of the rows with the classifier of 32a, its pages by urgency, the
/// view with the names, its tag and the key of its cache.
/// </summary>
/// <remarks>
/// <para>
/// SUPUESTO (S7): without <c>date</c>, today is that of each worker in their reference zone, as in <c>/dashboards/today</c>; <c>date</c> admits today and
/// yesterday in the default zone of a tenant, so the shift of 22:00 of yesterday can still be followed after midnight, and reads the rows of that date.
/// </para>
/// <para>
/// SUPUESTO (S16): a page holds up to 200 people (<c>limit</c>, 200 by default, the most names Organization reads at once); the counters and the shifts are
/// of everyone within reach. The cursor goes after the last person of the page in the order of urgency: someone whose state changes between two pages may
/// appear twice or not at all, and the next poll shows them in their place.
/// </para>
/// <para>
/// SUPUESTO: <c>notice</c> (the notice of a late arrival, 07) is not in the answer until BLK-F2-005 gives it a shape; the flags are only those with a source
/// (no <c>Late</c> until then).
/// </para>
/// </remarks>
internal static class TeamToday
{
    /// <summary>The page without a <c>limit</c> (S16): as many people as names Organization reads at once.</summary>
    public const int DefaultLimit = 200;

    private static readonly LocalTimePattern ClockText = LocalTimePattern.CreateWithInvariantCulture("HH':'mm");

    /// <summary>
    /// The shift of <c>shift=HH:mm</c> as a minute of the day (0 to 1439), null without the parameter. False when it is not an hour <c>HH:mm</c>.
    /// </summary>
    public static bool TryParseShift(string? text, out int? minute)
    {
        minute = null;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        var parsed = ClockText.Parse(text);
        if (!parsed.Success)
        {
            return false;
        }

        minute = (parsed.Value.Hour * 60) + parsed.Value.Minute;
        return true;
    }

    /// <summary>The date of <c>date=yyyy-MM-dd</c>, null without the parameter. False when it is not a date of the calendar.</summary>
    public static bool TryParseDate(string? text, out LocalDate? date)
    {
        date = null;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        var parsed = LocalDatePattern.Iso.Parse(text);
        date = parsed.Success ? parsed.Value : null;
        return parsed.Success;
    }

    /// <summary>Whether <paramref name="date"/> is today or yesterday in the default zone of a tenant at <paramref name="now"/> (S7).</summary>
    public static bool IsTodayOrYesterday(LocalDate date, Instant now)
    {
        var today = now.InZone(TodayBoard.AnchorZone).Date;
        return date == today || date == today.PlusDays(-1);
    }

    /// <summary>The filters a cursor is bound to (07 §1.5: another filter with an old cursor is a 400): the team, the shift and the date, as given.</summary>
    public static string Filters(string? reach, string? shift, string? date) => string.Join('|', "team-today", reach ?? "-", shift ?? "-", date ?? "-");

    /// <summary>
    /// The board of <paramref name="rows"/> (one per worker, of the date) at <paramref name="now"/>: the shifts of the date, and the counters and the people
    /// by urgency of the shift when one is chosen (MET-005: the shift of 22:00 is evaluated on its <c>WorkdayDate</c>).
    /// </summary>
    public static TeamTodayBoard Board(
        IReadOnlyCollection<DailyEmployeeFact> rows, IReadOnlyDictionary<EmployeeId, EmployeePresence> presence, Instant now, LocalDate date, int? shift)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(presence);
        var shifts = rows
            .Where(static row => row.ShiftStartLocalMinute is not null)
            .GroupBy(static row => row.ShiftStartLocalMinute!.Value)
            .OrderBy(static group => group.Key)
            .Select(static group => new TeamTodayShift(Clock(group.Key), group.Count()))
            .ToList();
        var chosen = shift is { } start ? rows.Where(row => row.ShiftStartLocalMinute == start).ToList() : [.. rows];
        var byWorker = chosen.ToDictionary(static row => row.EmployeeId);
        var inputs = chosen.Select(row => TodayBoard.Input(row, presence.GetValueOrDefault(row.EmployeeId))).ToList();
        var counters = PresenceClassifier.Count(inputs, now, shiftChosen: shift is not null);
        return new TeamTodayBoard(
            TodayBoard.InstantText.Format(now),
            LocalDatePattern.Iso.Format(date),
            shift is { } minute ? Clock(minute) : null,
            new TeamTodayCounters(
                counters.Scheduled,
                counters.Present,
                counters.Working,
                counters.OnBreak,
                counters.Late,
                counters.LateNoticePending,
                counters.NotRegistered,
                counters.JustifiedAbsent,
                counters.OnTrip,
                counters.Remote,
                counters.UnderReview,
                counters.Alerts),
            shifts,
            [.. PresenceClassifier.Order(inputs, now).Select(entry => Entry(entry, byWorker[entry.Person.Employee]))]);
    }

    /// <summary>
    /// The page of <paramref name="board"/> after <paramref name="after"/> (from the first without one), of up to <paramref name="limit"/> people, and the
    /// cursor of the next page when more remain. The key of an entry orders as the classifier does: state, then with a start before without one, then the
    /// start, then the worker.
    /// </summary>
    public static (IReadOnlyList<TeamTodayEntry> Page, NameCursor? Next) Page(TeamTodayBoard board, NameCursor? after, int limit)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, NameCursor.MinLimit);
        var rest = after is null ? board.Entries : [.. board.Entries.Where(entry => Compare(entry, after) > 0)];
        if (rest.Count <= limit)
        {
            return (rest, null);
        }

        var page = rest.Take(limit).ToList();
        return (page, new NameCursor(page[^1].Key, page[^1].EmployeeId));

        static int Compare(TeamTodayEntry entry, NameCursor cursor)
        {
            var byKey = string.CompareOrdinal(entry.Key, cursor.Name);
            return byKey != 0 ? byKey : entry.EmployeeId.CompareTo(cursor.Id);
        }
    }

    /// <summary>The answer: the board with its page of people and their names (only here: never in the cache, a log or the tag).</summary>
    public static TeamTodayView View(
        TeamTodayBoard board, IReadOnlyList<TeamTodayEntry> page, IReadOnlyDictionary<EmployeeId, string> names, string? nextCursor)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(names);
        return new TeamTodayView(
            board.AsOf,
            board.Date,
            MetricVersion.Current,
            board.Shift,
            board.Counters,
            board.Shifts,
            [
                .. page.Select(entry =>
                {
                    var name = names.GetValueOrDefault(EmployeeId.From(entry.EmployeeId));
                    return new TeamTodayPerson(
                        entry.EmployeeId, name, Initials(name), entry.State, entry.FirstClockIn, entry.ExpectedStart, entry.WorkMode, entry.Flags, entry.Local);
                }),
            ],
            nextCursor);
    }

    /// <summary>
    /// The weak <c>ETag</c> of an answer: the first 12 bytes of the SHA-256 of the date, the shift, the counters, the shifts and the people of the page
    /// without their names, and the cursor, in base64url. Neither the moment it was computed nor a name is in it.
    /// </summary>
    public static string Tag(TeamTodayView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var counters = view.Counters;
        int?[] values =
        [
            counters.Scheduled, counters.Present, counters.Working, counters.OnBreak, counters.Late, counters.LateNotified, counters.NotRegistered,
            counters.AbsentJustified, counters.Traveling, counters.Remote, counters.UnderReview, counters.Alerts,
        ];
        var content = new StringBuilder()
            .AppendJoin('|', [view.Date, view.MetricVersion, view.Shift ?? "-", view.NextCursor ?? "-"])
            .Append('#')
            .AppendJoin('|', values.Select(static value => value?.ToString(CultureInfo.InvariantCulture) ?? "-"))
            .Append('#')
            .AppendJoin('|', view.Shifts.Select(static shift => shift.Start + "=" + shift.People.ToString(CultureInfo.InvariantCulture)));
        foreach (var person in view.People)
        {
            content.Append('#').AppendJoin(
                '|',
                [
                    person.EmployeeId.ToString("N", CultureInfo.InvariantCulture), person.State, person.FirstClockIn ?? "-", person.ExpectedStart ?? "-",
                    person.WorkMode, string.Join(',', person.Flags), person.Local.ReferenceTimeZone,
                ]);
        }

        return "W/\"" + Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString())).AsSpan(0, 12)) + "\"";
    }

    /// <summary>
    /// The key of the cache of a board (05 §11.2): the tenant, the permission, what the scope reaches (never a name), the team, the shift, and the date
    /// asked for or the date of the anchor. Two people with the same scope share it; two tenants never do. The page is not in it: every page of a board
    /// reads the same entry. What the scope and the team reach on the date of a past row (D54 DD-1) depends only on them and on the date, already in it.
    /// </summary>
    public static string CacheKey(TenantId tenant, TeamTodayRequest request, Instant now)
    {
        ArgumentNullException.ThrowIfNull(request);
        var date = request.Date is { } asked
            ? "d." + LocalDatePattern.Iso.Format(asked)
            : "t." + LocalDatePattern.Iso.Format(now.InZone(TodayBoard.AnchorZone).Date);
        return string.Join(
            ':',
            "jornada:team:today",
            tenant.Value.ToString("N", CultureInfo.InvariantCulture),
            Permissions.TeamView.Value,
            TodayBoard.ScopeKey(request.Scope),
            request.Team is { } team ? TodayBoard.ScopeKey(team) : "-",
            request.Shift?.ToString(CultureInfo.InvariantCulture) ?? "-",
            date);
    }

    /// <summary>The initials of a name: the first letter of its first word and of its last one, in capitals ("Ana Zamora" → "AZ").</summary>
    public static string? Initials(string? name)
    {
        var words = name?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        return words.Length switch
        {
            0 => null,
            1 => First(words[0]),
            _ => First(words[0]) + First(words[^1]),
        };

        static string First(string word) => StringInfo.GetNextTextElement(word).ToUpper(CultureInfo.InvariantCulture);
    }

    private static TeamTodayEntry Entry(PresenceEntry entry, DailyEmployeeFact row)
    {
        var person = entry.Person;
        var zone = DailyFactRows.ZoneOf(row.ReferenceTimeZone);
        var start = person.ExpectedStart;
        var ticks = start?.ToUnixTimeTicks() ?? 0;
        var key = string.Create(CultureInfo.InvariantCulture, $"{(int)entry.State}.{(start is null ? 1 : 0)}.{ticks:D19}");
        List<string> flags = [];
        if (person.PunchesUnderReview > 0)
        {
            flags.Add("UnderReview");
        }

        if (row.MissingPunchOpenCount > 0)
        {
            flags.Add("MissingPunch");
        }

        if (row.AgreementStatus is nameof(AgreementStatus.WithoutAgreement) or nameof(AgreementStatus.Declined))
        {
            flags.Add("WithoutAgreement");
        }

        return new TeamTodayEntry(
            person.Employee.Value,
            key,
            entry.State.ToString(),
            person.FirstClockIn is { } clockIn ? TodayBoard.InstantText.Format(clockIn) : null,
            start is { } expected ? TodayBoard.InstantText.Format(expected) : null,
            row.EffectiveWorkMode,
            flags,
            new TeamTodayLocal(
                zone.Id,
                person.FirstClockIn is { } local ? ClockText.Format(local.InZone(zone).TimeOfDay) : null,
                start is { } localStart ? ClockText.Format(localStart.InZone(zone).TimeOfDay) : null));
    }

    private static string Clock(int minute) => ClockText.Format(LocalTime.Midnight.PlusMinutes(minute));
}
