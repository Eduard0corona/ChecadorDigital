using System.Globalization;
using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>
/// The progress of conformity of a week (07 <c>GET /timesheets?weekStart=&amp;status=&amp;workSiteId=</c>, D54 DD-4): the counts of 04 MET-046 over the
/// workers in reach and, by pages of a cursor, the latest version of each one.
/// </summary>
/// <param name="WeekStart">The week.</param>
/// <param name="Counts">The counts of the week in reach (and of the work site), whatever <c>status</c> and the page say.</param>
/// <param name="Items">The latest version of each worker of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record TimesheetProgress(string WeekStart, TimesheetProgressCounts Counts, IReadOnlyList<TimesheetProgressItem> Items, string? NextCursor);

/// <summary>The counts of 04 MET-046 (<see cref="TimesheetConformityCounts"/>): the percentages divide them, and this never rounds.</summary>
/// <param name="Issued">The workers with a summary of the week.</param>
/// <param name="Pending">Those whose latest version still waits within its term.</param>
/// <param name="Acknowledged">Those whose latest version was acknowledged.</param>
/// <param name="Objected">Those whose latest version was objected.</param>
/// <param name="NoResponse">Those whose latest version had no answer within its term (D14: never acknowledged).</param>
/// <param name="Closed">The denominator <c>G</c>: answered or whose term ended.</param>
/// <param name="AcknowledgedAnyVersion">Those with some version of the week acknowledged (<c>%ConfirmadoAlguna</c>).</param>
/// <param name="ObjectedDates">The dates objected in the latest versions objected (<c>DíasObjetados</c>).</param>
internal sealed record TimesheetProgressCounts(
    int Issued, int Pending, int Acknowledged, int Objected, int NoResponse, int Closed, int AcknowledgedAnyVersion, int ObjectedDates);

/// <summary>The latest version of the summary of the week of a worker in the progress.</summary>
/// <param name="TimesheetId">The version.</param>
/// <param name="Employee">The worker.</param>
/// <param name="Version">Its number in the week.</param>
/// <param name="Status">Where it stands as MET-046 counts it: a <c>Pending</c> past its term is <c>NoResponse</c>.</param>
/// <param name="DeliveredAt">When it was delivered.</param>
/// <param name="ResponseDueAt">The last instant the worker may answer it (D37).</param>
/// <param name="ObjectionCaseId">The case its objection opened (D29); null without one.</param>
internal sealed record TimesheetProgressItem(
    Guid TimesheetId, TimesheetEmployeeView Employee, int Version, string Status, string DeliveredAt, string ResponseDueAt, Guid? ObjectionCaseId);

/// <summary>A worker as the lists of HR show them (06 ENT-Employee <c>DisplayName</c>).</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="DisplayName">Their name.</param>
internal sealed record TimesheetEmployeeView(Guid EmployeeId, string DisplayName);

/// <summary>The progress of conformity of a week for the workers the caller reaches with <c>Timesheet.View</c> (07 <c>GET /timesheets</c>).</summary>
/// <param name="Scope">The scope of the caller for <c>Timesheet.View</c>.</param>
/// <param name="WeekStart">The first date of the week (<c>yyyy-MM-dd</c>); required.</param>
/// <param name="Status">Only the workers whose latest version is in one of these statuses; all of them when empty.</param>
/// <param name="WorkSiteId">Only the workers adscribed to this work site today, or null.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListTimesheetProgressQuery(
    EmployeeScope Scope, string? WeekStart, IReadOnlyList<string> Status, Guid? WorkSiteId, int? Limit, string? Cursor) : IQuery<TimesheetProgress>;

/// <summary>The shape of the progress; never the values in the messages.</summary>
internal sealed class ListTimesheetProgressValidator : IValidator<ListTimesheetProgressQuery>
{
    /// <summary>The statuses of a latest version: never <c>Superseded</c>.</summary>
    internal static readonly IReadOnlyList<string> LatestStatuses =
        [.. AttendanceVocabulary.TimesheetStatuses.Where(static status => status != nameof(TimesheetStatus.Superseded))];

    public IReadOnlyList<Error> Validate(ListTimesheetProgressQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (TimesheetReads.FromOf(instance.WeekStart) is null)
        {
            errors.Add(TimesheetAnswers.Invalid("weekStart", "Indica la semana como aaaa-mm-dd, del 1 de enero de 2000 al 31 de diciembre de 2099."));
        }

        if (instance.Status.Any(static value => !LatestStatuses.Contains(value, StringComparer.Ordinal)))
        {
            errors.Add(TimesheetAnswers.Invalid("status", "El estado debe ser Pending, Acknowledged, Objected o NoResponse."));
        }

        TimesheetReads.CheckPage(
            instance.Limit, instance.Cursor is null || NameCursor.Decode(instance.Cursor, TimesheetProgressHandler.Filters(instance)) is not null, errors);
        return errors;
    }
}

/// <summary>
/// Reads the progress of a week from <c>att.Timesheet</c> and its answers, without tracking, for the workers the scope of the caller reaches today and in
/// the week (D63; the tenant is bounded by the EF filter and by row-level security), and counts it with <see cref="TimesheetConformity"/> (part 28a).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> <c>weekStart</c> is required: the progress is of one week (MET-046 counts each worker and week once). A week is the one its versions
/// were issued for (<c>WeekStart</c>), so a date that is not the first day of anyone's week has no summaries. Only the latest version of each worker is
/// listed and counted; whether an earlier one was acknowledged reads its answer, because a superseded version keeps <c>Superseded</c> as its status.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a latest version <c>Pending</c> past its term is shown and counted as <c>NoResponse</c>, even before <c>TimesheetDeadlineJob</c> writes it
/// (D14, as <see cref="TimesheetConformity"/>), and <c>status</c> filters on that. The counts cover the week in reach (and the work site), whatever
/// <c>status</c> and the page say. The page is ordered by worker id, as the database has no name of Organization to order by.
/// </para>
/// <para>
/// D63 (DD-1): a worker counts and shows when the scope reaches them today and also on some date of the week (<see cref="TimesheetWeekReach"/>): a new
/// manager sees the weeks from the one of the transfer, and the former manager none. <c>SUPUESTO:</c> <c>workSiteId</c> keeps the workers adscribed to that
/// work site today; one the tenant does not have is a 404. A worker who calls it reaches only their own week (S), as <c>GET /corrections</c>.
/// </para>
/// </remarks>
internal sealed class TimesheetProgressHandler(
    AttendanceDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, IReportStructure structure, IClock clock)
    : IQueryHandler<ListTimesheetProgressQuery, TimesheetProgress>
{
    public async Task<Result<TimesheetProgress>> Handle(ListTimesheetProgressQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var week = (TimesheetReads.FromOf(query.WeekStart) ?? throw new InvalidOperationException("The validator admitted a week without its date.")).ToDateOnly();
        var reached = await query.Scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);
        if (query.WorkSiteId is { } site)
        {
            if (site == Guid.Empty || !(await organization.GetWorkSiteNamesAsync([site], cancellationToken).ConfigureAwait(false)).ContainsKey(site))
            {
                return Error.NotFound(ErrorCodes.NotFound, "No hay un centro de trabajo con ese id.");
            }

            var onSite = await scopeFilter.EmployeesAsync(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.WorkSite, site)), cancellationToken)
                .ConfigureAwait(false);
            reached = reached is null ? onSite : [.. reached.Intersect(onSite)];
        }

        var rows = context.Timesheets.AsNoTracking().Where(row => row.WeekStart == week);
        if (reached is not null)
        {
            var workers = reached.ToList();
            rows = rows.Where(row => workers.Contains(row.EmployeeId));
        }

        var versions = await rows
            .Select(static row => new { row.Id, row.EmployeeId, row.Version, row.Status, row.DeliveredAtUtc, row.ResponseDueAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var answers = await (
                from answer in context.TimesheetAcknowledgements.AsNoTracking()
                join version in rows on answer.TimesheetId equals version.Id
                select new { answer.TimesheetId, version.EmployeeId, answer.Response, answer.ObjectedDatesJson })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var acknowledged = answers.Where(static answer => answer.Response == nameof(TimesheetResponse.Acknowledged)).Select(static answer => answer.EmployeeId).ToHashSet();
        var objectedDates = answers.Where(static answer => answer.ObjectedDatesJson is not null)
            .ToDictionary(static answer => answer.TimesheetId, static answer => JsonSerializer.Deserialize<string[]>(answer.ObjectedDatesJson!)!.Length);

        var now = clock.GetCurrentInstant();
        var latest = versions.GroupBy(static version => version.EmployeeId).Select(static week => week.MaxBy(static version => version.Version)!).ToList();

        // D63 (DD-1): of the workers in the scope today, only those the scope also reached on some date of the week, in the counts and in the items.
        var weekReach = await TimesheetWeekReach.OfAsync(query.Scope, scopeFilter, structure, organization, cancellationToken).ConfigureAwait(false);
        HashSet<Guid> seen = [];
        foreach (var version in latest)
        {
            if (await weekReach.ReachesAsync(version.EmployeeId, week, cancellationToken).ConfigureAwait(false))
            {
                seen.Add(version.Id);
            }
        }

        latest = [.. latest.Where(version => seen.Contains(version.Id))];
        var states = latest.Select(version =>
        {
            var status = Enum.Parse<TimesheetStatus>(version.Status);
            return new TimesheetWeekState(
                version.EmployeeId,
                LocalDate.FromDateOnly(week),
                status,
                Utc(version.ResponseDueAtUtc),
                acknowledged.Contains(version.EmployeeId),
                status == TimesheetStatus.Objected ? objectedDates.GetValueOrDefault(version.Id) : 0);
        }).ToList();
        var counts = TimesheetConformity.Of(states, now);

        var statuses = query.Status.ToHashSet(StringComparer.Ordinal);
        var filters = Filters(query);
        var after = NameCursor.Decode(query.Cursor, filters)?.Id;
        var size = query.Limit ?? NameCursor.DefaultLimit;
        var page = latest
            .Select(version => (Version: version, Status: Shown(version.Status, Utc(version.ResponseDueAtUtc), now)))
            .Where(row => statuses.Count == 0 || statuses.Contains(row.Status))
            .Where(row => after is not { } mark || row.Version.EmployeeId.Value.CompareTo(mark) > 0)
            .OrderBy(static row => row.Version.EmployeeId.Value)
            .Take(size + 1)
            .ToList();
        var kept = page.Take(size).ToList();
        var next = page.Count > size ? new NameCursor(string.Empty, kept[^1].Version.EmployeeId.Value).Encode(filters) : null;

        IReadOnlyDictionary<EmployeeId, string> names = kept.Count == 0
            ? new Dictionary<EmployeeId, string>()
            : await organization.GetEmployeeDisplayNamesAsync([.. kept.Select(static row => row.Version.EmployeeId)], cancellationToken).ConfigureAwait(false);
        Guid[] shown = [.. kept.Select(static row => row.Version.Id)];
        var cases = await context.ObjectionCases.AsNoTracking()
            .Where(objection => shown.Contains(objection.TimesheetId))
            .ToDictionaryAsync(static objection => objection.TimesheetId, static objection => objection.Id, cancellationToken)
            .ConfigureAwait(false);
        return new TimesheetProgress(
            TimesheetReads.Day(week),
            new TimesheetProgressCounts(
                counts.Issued, counts.Pending, counts.Acknowledged, counts.Objected, counts.NoResponse, counts.Closed, counts.AcknowledgedAnyVersion, counts.ObjectedDates),
            [
                .. kept.Select(row => new TimesheetProgressItem(
                    row.Version.Id,
                    TimesheetReads.Employee(row.Version.EmployeeId, names),
                    row.Version.Version,
                    row.Status,
                    TimesheetReads.Text(row.Version.DeliveredAtUtc),
                    TimesheetReads.Text(row.Version.ResponseDueAtUtc),
                    cases.TryGetValue(row.Version.Id, out var objection) ? objection : null)),
            ],
            next);
    }

    /// <summary>The filters of the progress as its cursor keeps them, in their canonical form: a cursor of a query with other filters is refused.</summary>
    internal static string Filters(ListTimesheetProgressQuery query) =>
        string.Join(
            '&',
            "list=timesheets",
            "weekStart=" + query.WeekStart,
            "status=" + string.Join(',', query.Status.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)),
            "workSiteId=" + query.WorkSiteId?.ToString("D", CultureInfo.InvariantCulture));

    // MET-046 and D14: a version still Pending past its term is without an answer, whether or not the job wrote it.
    private static string Shown(string status, Instant due, Instant now) =>
        status == nameof(TimesheetStatus.Pending) && !TimesheetDeadline.IsOpen(due, now) ? nameof(TimesheetStatus.NoResponse) : status;

    private static Instant Utc(DateTime utc) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
