using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>A page of the versions of the weekly summary of the person (07 API-Timesheets), the most recent week first.</summary>
/// <param name="Items">The versions of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record TimesheetPage(IReadOnlyList<TimesheetListItem> Items, string? NextCursor);

/// <summary>A version of the weekly summary in the list: its week, its number, where it stands and its term. Its content is read in the detail.</summary>
/// <param name="TimesheetId">The version.</param>
/// <param name="WeekStart">The first date of its week (<c>2027-01-11</c>).</param>
/// <param name="Version">Its number in the week, from 1.</param>
/// <param name="Status">Its status (RN-188): <c>Pending</c>, <c>Acknowledged</c>, <c>Objected</c>, <c>NoResponse</c> or <c>Superseded</c>.</param>
/// <param name="DeliveredAt">When it was delivered (07 <c>Instant</c>).</param>
/// <param name="ResponseDueAt">The last instant the worker may answer it (D37).</param>
/// <param name="SupersededById">The version that took its place; null unless it is <c>Superseded</c>.</param>
internal sealed record TimesheetListItem(
    Guid TimesheetId, string WeekStart, int Version, string Status, string DeliveredAt, string ResponseDueAt, Guid? SupersededById);

/// <summary>
/// A version of the weekly summary of the person (07 <c>GET /me/timesheets/{timesheetId}</c>): the document shown with its <c>contentSha256</c>, which the
/// answers take (RN-188), its number, its term and, once answered, the answer and the case it opened.
/// </summary>
/// <param name="TimesheetId">The version.</param>
/// <param name="WeekStart">The first date of its week.</param>
/// <param name="Version">Its number in the week.</param>
/// <param name="Status">Its status (RN-188).</param>
/// <param name="ContentSha256">The SHA-256 of the canonical bytes (JCS) of <paramref name="Content"/>, in base64url without padding: what an answer sends.</param>
/// <param name="GeneratedAt">When it was generated.</param>
/// <param name="DeliveredAt">When it was delivered.</param>
/// <param name="ResponseDueAt">The last instant the worker may answer it (D37).</param>
/// <param name="SupersededById">The version that took its place; null unless it is <c>Superseded</c>.</param>
/// <param name="Content">The document shown, member by member as it was hashed.</param>
/// <param name="Answer">The one answer of the version (RN-188); null while it has none.</param>
/// <param name="ObjectionCase">The case for HR its objection opened (D29); null without one.</param>
internal sealed record TimesheetDetail(
    Guid TimesheetId,
    string WeekStart,
    int Version,
    string Status,
    string ContentSha256,
    string GeneratedAt,
    string DeliveredAt,
    string ResponseDueAt,
    Guid? SupersededById,
    TimesheetDocumentView Content,
    TimesheetAnswerView? Answer,
    TimesheetCaseView? ObjectionCase);

/// <summary>The document of a version (<c>TimesheetCanonical.Document</c>, form 1): the week, the number of the version and the head of the chain.</summary>
/// <param name="V">The form of the document: 1.</param>
/// <param name="EmployeeId">The worker of the summary.</param>
/// <param name="WeekStart">The first date of the week.</param>
/// <param name="Days">The seven dates of the week.</param>
/// <param name="Version">The number of the version.</param>
/// <param name="ChainHead">The head of the chain of the worker when it was generated; null when the worker had no chain yet.</param>
internal sealed record TimesheetDocumentView(
    int V, Guid EmployeeId, string WeekStart, IReadOnlyList<TimesheetDayView> Days, int Version, TimesheetChainHeadView? ChainHead);

/// <summary>A date of the week: its calculated workdays (none on a date without a record) and the corrections of its workdays.</summary>
/// <param name="Date">The date.</param>
/// <param name="Workdays">Its workdays, by their place in the date.</param>
/// <param name="Corrections">The corrections of its workdays, by id.</param>
internal sealed record TimesheetDayView(string Date, IReadOnlyList<TimesheetWorkdayView> Workdays, IReadOnlyList<TimesheetCorrectionView> Corrections);

/// <summary>A workday of a date as the summary shows it (RN-169).</summary>
/// <param name="Ordinal">Its place among the workdays of the date, from 1.</param>
/// <param name="DayKind">The kind of the date (RN-041).</param>
/// <param name="IsHoliday">Whether the date is a holiday of the worker.</param>
/// <param name="Punches">Its punches in force, by their time.</param>
/// <param name="ScheduledMinutes">The scheduled minutes.</param>
/// <param name="EffectiveMinutes">The effective minutes.</param>
/// <param name="ProvisionalMinutes">The minutes that rest on a punch under review or an estimate.</param>
/// <param name="DisputedMinutes">The minutes that rest on a correction applied without the agreement of the worker (D14).</param>
/// <param name="Flags">Its flags (RN-031).</param>
/// <param name="Incidents">The codes of its incidents.</param>
internal sealed record TimesheetWorkdayView(
    int Ordinal,
    string DayKind,
    bool IsHoliday,
    IReadOnlyList<TimesheetPunchView> Punches,
    int ScheduledMinutes,
    int EffectiveMinutes,
    int ProvisionalMinutes,
    int DisputedMinutes,
    IReadOnlyList<string> Flags,
    IReadOnlyList<string> Incidents);

/// <summary>A punch in force of a workday: its type, its time, its status and whether the time is an estimate (never shown as certified).</summary>
/// <param name="PunchId">The punch.</param>
/// <param name="Type">Its type.</param>
/// <param name="OccurredAt">Its time in force (07 <c>Instant</c>).</param>
/// <param name="Status">Its status.</param>
/// <param name="IsEstimated">Whether its time is an estimate.</param>
internal sealed record TimesheetPunchView(Guid PunchId, string Type, string OccurredAt, string Status, bool IsEstimated);

/// <summary>A correction of a workday of the date and its status when the version was generated (RN-187).</summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="Status">Its status.</param>
internal sealed record TimesheetCorrectionView(Guid CorrectionId, string Status);

/// <summary>The head of the chain of the worker when the version was generated.</summary>
/// <param name="Seq">The <c>seq</c> of its last entry.</param>
/// <param name="EntryHash">The hash of that entry, in base64url without padding.</param>
internal sealed record TimesheetChainHeadView(long Seq, string EntryHash);

/// <summary>The one answer of a version: the worker's agreement or objection, or the <c>NoResponse</c> of the system when its term ended (D14).</summary>
/// <param name="Response">The answer: <c>Acknowledged</c>, <c>Objected</c> or <c>NoResponse</c>.</param>
/// <param name="RecordedAt">When it was recorded, by the trusted clock of the server.</param>
/// <param name="ObjectedDates">The dates objected, each once and in order; null unless it is an objection.</param>
internal sealed record TimesheetAnswerView(string Response, string RecordedAt, IReadOnlyList<string>? ObjectedDates);

/// <summary>The case for HR that the objection of the version opened (D29), and where it stands.</summary>
/// <param name="ObjectionCaseId">The case.</param>
/// <param name="Status">Its status: <c>Open</c>, <c>InProgress</c> or <c>Resolved</c>.</param>
internal sealed record TimesheetCaseView(Guid ObjectionCaseId, string Status);

/// <summary>
/// The versions of the weekly summary of the person (07 <c>GET /me/timesheets?status=&amp;from=</c>), by pages of a cursor: those of their employee record
/// in the tenant of the token; a person without one has none.
/// </summary>
/// <param name="Person">The authenticated person: the worker is their employee record, never a parameter.</param>
/// <param name="Status">Only the versions in one of these statuses (RN-188); all of them when empty.</param>
/// <param name="From">Only the weeks that end on or after this date (<c>yyyy-MM-dd</c>), or null.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListMyTimesheetsQuery(UserId Person, IReadOnlyList<string> Status, string? From, int? Limit, string? Cursor) : IQuery<TimesheetPage>;

/// <summary>A version of the weekly summary of the person (07 <c>GET /me/timesheets/{timesheetId}</c>).</summary>
/// <param name="Person">The authenticated person.</param>
/// <param name="TimesheetId">The version.</param>
internal sealed record GetMyTimesheetQuery(UserId Person, Guid TimesheetId) : IQuery<TimesheetDetail>;

/// <summary>The shape of the list of the person; never the values in the messages.</summary>
internal sealed class ListMyTimesheetsValidator : IValidator<ListMyTimesheetsQuery>
{
    public IReadOnlyList<Error> Validate(ListMyTimesheetsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Status.Any(static value => !AttendanceVocabulary.TimesheetStatuses.Contains(value, StringComparer.Ordinal)))
        {
            errors.Add(TimesheetAnswers.Invalid("status", "El estado debe ser Pending, Acknowledged, Objected, NoResponse o Superseded."));
        }

        if (instance.From is not null && TimesheetReads.FromOf(instance.From) is null)
        {
            errors.Add(TimesheetAnswers.Invalid("from", "La fecha inicial va en formato aaaa-mm-dd, del 1 de enero de 2000 al 31 de diciembre de 2099."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(TimesheetAnswers.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && TimesheetReads.After(instance.Cursor, TimesheetReads.Filters(instance)) is null)
        {
            errors.Add(TimesheetAnswers.Invalid("cursor", "El cursor no es válido o es de una lista con otros filtros."));
        }

        return errors;
    }
}

/// <summary>
/// Reads the versions of the weekly summary of the person from <c>att.Timesheet</c>, by the id of their own employee record alone (the tenant is bounded by
/// the EF filter and by row-level security), without tracking.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the list holds every version, also the superseded ones, which stay as the evidence of what was shown (RN-169), the most recent week first
/// and, within a week, the highest number first: the version in force of a week comes before those it replaced. <c>from</c> keeps the weeks that end on or
/// after that date (a week has seven dates), so the week that holds it is listed.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the detail of a version of another worker, of another tenant or that does not exist is the same 404 (SEC-003), as its answers. A
/// superseded, answered or expired version is read as any other: the worker sees the history of their week, and its status says it no longer takes an answer.
/// </para>
/// </remarks>
internal sealed class TimesheetReadHandler(AttendanceDbContext context, ITenantMembers members)
    : IQueryHandler<ListMyTimesheetsQuery, TimesheetPage>, IQueryHandler<GetMyTimesheetQuery, TimesheetDetail>
{
    public async Task<Result<TimesheetPage>> Handle(ListMyTimesheetsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return new TimesheetPage([], NextCursor: null);
        }

        var rows = context.Timesheets.AsNoTracking().Where(row => row.EmployeeId == employee);
        var statuses = query.Status.Distinct(StringComparer.Ordinal).ToList();
        if (statuses.Count > 0)
        {
            rows = rows.Where(row => statuses.Contains(row.Status));
        }

        if (TimesheetReads.FromOf(query.From) is { } from)
        {
            // A week has seven dates: it ends on or after `from` when it starts after the date seven days before it.
            var after = from.PlusDays(-TimesheetWeek.DayCount).ToDateOnly();
            rows = rows.Where(row => row.WeekStart > after);
        }

        var filters = TimesheetReads.Filters(query);
        if (TimesheetReads.After(query.Cursor, filters) is { } mark)
        {
            // Keyset: the versions after the last one of the previous page in the same order (a week and a number name one version of the worker).
            rows = rows.Where(row => row.WeekStart < mark.WeekStart || (row.WeekStart == mark.WeekStart && row.Version < mark.Version));
        }

        var size = query.Limit ?? NameCursor.DefaultLimit;
        var page = await rows
            .OrderByDescending(static row => row.WeekStart)
            .ThenByDescending(static row => row.Version)
            .Select(static row => new { row.Id, row.WeekStart, row.Version, row.Status, row.DeliveredAtUtc, row.ResponseDueAtUtc, row.SupersededById })
            .Take(size + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var kept = page.Take(size).ToList();
        var next = page.Count > size
            ? new NameCursor(TimesheetReads.Mark(kept[^1].WeekStart, kept[^1].Version), kept[^1].Id).Encode(filters)
            : null;
        return new TimesheetPage(
            [
                .. kept.Select(static row => new TimesheetListItem(
                    row.Id,
                    TimesheetReads.Day(row.WeekStart),
                    row.Version,
                    row.Status,
                    TimesheetReads.Text(row.DeliveredAtUtc),
                    TimesheetReads.Text(row.ResponseDueAtUtc),
                    row.SupersededById)),
            ],
            next);
    }

    public async Task<Result<TimesheetDetail>> Handle(GetMyTimesheetQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee
            || await context.Timesheets.AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == query.TimesheetId && row.EmployeeId == employee, cancellationToken)
                .ConfigureAwait(false) is not { } row)
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay un resumen semanal tuyo con ese id.");
        }

        var answer = await context.TimesheetAcknowledgements.AsNoTracking()
            .Where(answer => answer.TimesheetId == row.Id)
            .Select(static answer => new { answer.Response, answer.RecordedAtUtc, answer.ObjectedDatesJson })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        var objection = await context.ObjectionCases.AsNoTracking()
            .Where(objection => objection.TimesheetId == row.Id)
            .Select(static objection => new TimesheetCaseView(objection.Id, objection.Status))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return new TimesheetDetail(
            row.Id,
            TimesheetReads.Day(row.WeekStart),
            row.Version,
            row.Status,
            System.Buffers.Text.Base64Url.EncodeToString(row.ContentSha256),
            TimesheetReads.Text(row.GeneratedAtUtc),
            TimesheetReads.Text(row.DeliveredAtUtc),
            TimesheetReads.Text(row.ResponseDueAtUtc),
            row.SupersededById,
            TimesheetReads.Shown(row),
            answer is null
                ? null
                : new TimesheetAnswerView(
                    answer.Response,
                    TimesheetReads.Text(answer.RecordedAtUtc),
                    answer.ObjectedDatesJson is { } dates ? JsonSerializer.Deserialize<string[]>(dates) : null),
            objection);
    }
}

/// <summary>The filters, the cursor and the forms the reads of the summary share.</summary>
internal static class TimesheetReads
{
    // The document as it was hashed: every member known (a document of another form fails rather than shows part of it), none missing, no null where the
    // form has none. Its members are the camelCase of the views, which the API writes back with the same names.
    private static readonly JsonSerializerOptions DocumentOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>The date of <c>from</c>, of 2000–2099; null when it is not one.</summary>
    public static LocalDate? FromOf(string? text) =>
        TimesheetAnswers.DateOf(text) is { } date && date >= WorkdayRange.MinDate && date <= WorkdayRange.MaxDate ? date : null;

    /// <summary>The filters of the list as its cursor keeps them, in their canonical form: a cursor of a list with other filters is refused.</summary>
    public static string Filters(ListMyTimesheetsQuery query) =>
        string.Join(
            '&',
            "list=me-timesheets",
            "status=" + string.Join(',', query.Status.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)),
            "from=" + query.From);

    /// <summary>Where a page ends: the week and the number of its last version.</summary>
    public static string Mark(DateOnly weekStart, int version) =>
        Day(weekStart) + "." + version.ToString(CultureInfo.InvariantCulture);

    /// <summary>Where the previous page ended, or null when the cursor does not decode or is of a list with other filters.</summary>
    public static PageMark? After(string? cursor, string filters)
    {
        if (NameCursor.Decode(cursor, filters) is not { } decoded
            || decoded.Name.Split('.') is not [var week, var number]
            || TimesheetAnswers.DateOf(week) is not { } start
            || number.Length is 0 or > 9
            || !number.All(char.IsAsciiDigit)
            || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var version))
        {
            return null;
        }

        return new PageMark(start.ToDateOnly(), version);
    }

    /// <summary>The errors of the page of a list of HR: <c>limit</c> from 1 to 200 and a cursor of the same list with the same filters.</summary>
    public static void CheckPage(int? limit, bool cursorValid, List<Error> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(TimesheetAnswers.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (!cursorValid)
        {
            errors.Add(TimesheetAnswers.Invalid("cursor", "El cursor no es válido o es de una lista con otros filtros."));
        }
    }

    /// <summary>A worker with their name, which Organization gives for every worker of the tenant.</summary>
    /// <exception cref="InvalidOperationException">The worker is not an employee of the tenant: the data of the tenant is inconsistent.</exception>
    public static TimesheetEmployeeView Employee(EmployeeId employee, IReadOnlyDictionary<EmployeeId, string> names) =>
        new(
            employee.Value,
            names.TryGetValue(employee, out var name) ? name : throw new InvalidOperationException("The worker of a weekly summary is an employee of its tenant."));

    /// <summary>A date as <c>2027-01-11</c>.</summary>
    public static string Day(DateOnly date) => date.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture);

    /// <summary>A stored instant as 07 writes it (<c>2027-01-18T06:00:00.000Z</c>).</summary>
    public static string Text(DateTime utc) => WorkdayViews.InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    /// <summary>
    /// The document a version showed: its <c>ContentJson</c> undone, checked against the hash it names (as <c>CK_Timesheet_ContentJson</c> keeps it) and read
    /// member by member. Anything else is never shown as what the worker saw.
    /// </summary>
    /// <exception cref="InvalidOperationException">The content kept is not the compressed document of its hash, or not a document of form 1.</exception>
    public static TimesheetDocumentView Shown(TimesheetRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        TimesheetDocumentView? document;
        try
        {
            var shown = TimesheetSources.Decompress(row.ContentJson);
            if (!SHA256.HashData(shown).AsSpan().SequenceEqual(row.ContentSha256))
            {
                throw NotShown();
            }

            document = JsonSerializer.Deserialize<TimesheetDocumentView>(shown, DocumentOptions);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            throw NotShown();
        }

        return document is { V: TimesheetCanonical.FormVersion } ? document : throw NotShown();
    }

    // The message names the store, never the row or its content.
    private static InvalidOperationException NotShown() => new(
        "A version of att.Timesheet keeps a content that is not the compressed document of form 1 of the hash it names; the read shows nothing as what was shown.");

    /// <summary>Where the previous page ended: the week and the number of its last version.</summary>
    public sealed record PageMark(DateOnly WeekStart, int Version);
}
