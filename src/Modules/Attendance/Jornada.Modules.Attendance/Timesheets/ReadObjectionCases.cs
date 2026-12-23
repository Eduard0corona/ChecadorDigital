using System.Globalization;
using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>A page of the cases of objection in reach (07 <c>GET /timesheet-objection-cases?status=</c>), the most recently opened first.</summary>
/// <param name="Items">The cases of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record ObjectionCasePage(IReadOnlyList<ObjectionCaseSummary> Items, string? NextCursor);

/// <summary>A case of objection (D29, 06 ENT-TimesheetObjectionCase): the version objected, its worker, its dates and where it stands.</summary>
/// <param name="ObjectionCaseId">The case.</param>
/// <param name="TimesheetId">The version objected.</param>
/// <param name="Employee">The worker who objected.</param>
/// <param name="WeekStart">The week of the version.</param>
/// <param name="ObjectedDates">Every date objected, each once and in order.</param>
/// <param name="Status">Its status: <c>Open</c>, <c>InProgress</c> or <c>Resolved</c> (RN-188).</param>
/// <param name="AssignedTo">Who of HR took it; null while it is <c>Open</c>.</param>
/// <param name="OpenedAt">When the objection opened it.</param>
/// <param name="ResolvedAt">When it was closed; null before.</param>
/// <param name="ResolutionCode">How it was closed (<c>CorrectionsResolved</c> or <c>NoChangeNeeded</c>); null before.</param>
internal sealed record ObjectionCaseSummary(
    Guid ObjectionCaseId,
    Guid TimesheetId,
    TimesheetEmployeeView Employee,
    string WeekStart,
    IReadOnlyList<string> ObjectedDates,
    string Status,
    CaseAssigneeView? AssignedTo,
    string OpenedAt,
    string? ResolvedAt,
    string? ResolutionCode);

/// <summary>A case of objection with the version it objects (07 <c>GET /timesheet-objection-cases/{caseId}</c>).</summary>
/// <param name="Case">The case.</param>
/// <param name="Timesheet">The version objected as it stands now.</param>
internal sealed record ObjectionCaseDetail(ObjectionCaseSummary Case, ObjectedVersionView Timesheet);

/// <summary>The version a case objects: its number, its status, the hash the worker objected and the version that took its place.</summary>
/// <param name="TimesheetId">The version.</param>
/// <param name="Version">Its number in the week.</param>
/// <param name="Status">Its status (RN-188): <c>Objected</c>, or <c>Superseded</c> once a change of the week issued another.</param>
/// <param name="ContentSha256">The SHA-256 of its document (base64url without padding): what the worker objected.</param>
/// <param name="SupersededById">The version that took its place; null unless it is <c>Superseded</c>.</param>
internal sealed record ObjectedVersionView(Guid TimesheetId, int Version, string Status, string ContentSha256, Guid? SupersededById);

/// <summary>The person of HR who took a case.</summary>
/// <param name="UserId">The person.</param>
/// <param name="DisplayName">Their name; null when they are no longer a member of the tenant.</param>
internal sealed record CaseAssigneeView(Guid UserId, string? DisplayName);

/// <summary>The cases of objection of the workers the caller reaches with <c>Timesheet.Manage</c> (07, "HR, ADM").</summary>
/// <param name="Scope">The scope of the caller for <c>Timesheet.Manage</c>.</param>
/// <param name="Status">Only the cases in one of these statuses; all of them when empty.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListObjectionCasesQuery(EmployeeScope Scope, IReadOnlyList<string> Status, int? Limit, string? Cursor) : IQuery<ObjectionCasePage>;

/// <summary>A case of objection of a worker the caller reaches with <c>Timesheet.Manage</c>.</summary>
/// <param name="Scope">The scope of the caller.</param>
/// <param name="ObjectionCaseId">The case.</param>
internal sealed record GetObjectionCaseQuery(EmployeeScope Scope, Guid ObjectionCaseId) : IQuery<ObjectionCaseDetail>;

/// <summary>The shape of the list of cases; never the values in the messages.</summary>
internal sealed class ListObjectionCasesValidator : IValidator<ListObjectionCasesQuery>
{
    public IReadOnlyList<Error> Validate(ListObjectionCasesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Status.Any(static value => !AttendanceVocabulary.TimesheetCaseStatuses.Contains(value, StringComparer.Ordinal)))
        {
            errors.Add(TimesheetAnswers.Invalid("status", "El estado debe ser Open, InProgress o Resolved."));
        }

        TimesheetReads.CheckPage(
            instance.Limit, instance.Cursor is null || ObjectionCaseReadHandler.After(instance.Cursor, ObjectionCaseReadHandler.Filters(instance)) is not null, errors);
        return errors;
    }
}

/// <summary>
/// Reads the cases of objection from <c>att.TimesheetObjectionCase</c>, without tracking, for the workers the scope of the caller reaches today and on some
/// date of the week of the case (D63 DD-1, <see cref="TimesheetWeekReach"/>; the tenant is bounded by the EF filter and by row-level security).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the list is the most recently opened first, as the corrections of HR (UX-072); <c>status</c> filters one or several statuses
/// (<c>status=Open&amp;status=InProgress</c> are those still waiting). A case of a worker out of reach, of another tenant or that does not exist is the same
/// 404 (07 §2.3, SEC-003).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a case shows who of HR took it, as the corrections show who proposed them: the reader is HR of the scope. The links of its corrections
/// (part 28f-2, ADR-IMP-014) and its transitions with the explanation of a <c>NoChangeNeeded</c> (<c>att.AttendanceEvent</c>, written since part 28f-1b-2,
/// <c>PA-028-47</c>) are not here yet.
/// </para>
/// </remarks>
internal sealed class ObjectionCaseReadHandler(
    AttendanceDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, IReportStructure structure, ITenantMembers members)
    : IQueryHandler<ListObjectionCasesQuery, ObjectionCasePage>, IQueryHandler<GetObjectionCaseQuery, ObjectionCaseDetail>
{
    // When the last case of a page was opened, to the tick of datetime2(3) and beyond.
    private const string MarkFormat = "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fffffff";

    public async Task<Result<ObjectionCasePage>> Handle(ListObjectionCasesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var reached = await query.Scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);
        if (reached is { Count: 0 })
        {
            return new ObjectionCasePage([], NextCursor: null);
        }

        var rows = context.ObjectionCases.AsNoTracking();
        if (reached is not null)
        {
            var workers = reached.ToList();
            rows = rows.Where(row => workers.Contains(row.EmployeeId));
        }

        var statuses = query.Status.Distinct(StringComparer.Ordinal).ToList();
        if (statuses.Count > 0)
        {
            rows = rows.Where(row => statuses.Contains(row.Status));
        }

        var filters = Filters(query);
        var size = query.Limit ?? NameCursor.DefaultLimit;
        var weekReach = await TimesheetWeekReach.OfAsync(query.Scope, scopeFilter, structure, organization, cancellationToken).ConfigureAwait(false);
        var mark = After(query.Cursor, filters);
        List<TimesheetObjectionCaseRecord> page = [];
        while (page.Count <= size)
        {
            // Keyset: the cases after the last one read in the same order (the ids compared by SQL Server, as it sorts them), by chunks, keeping those
            // whose week the scope reached (D63, DD-1) until one more than the page.
            var chunk = rows;
            if (mark is var (opened, last))
            {
                chunk = chunk.Where(row => row.CreatedAtUtc < opened || (row.CreatedAtUtc == opened && row.Id < last));
            }

            var read = await chunk
                .OrderByDescending(static row => row.CreatedAtUtc)
                .ThenByDescending(static row => row.Id)
                .Take(size + 1)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in read)
            {
                if (page.Count <= size && await weekReach.ReachesAsync(row.EmployeeId, row.WeekStart, cancellationToken).ConfigureAwait(false))
                {
                    page.Add(row);
                }
            }

            if (read.Count <= size)
            {
                break;
            }

            mark = (read[^1].CreatedAtUtc, read[^1].Id);
        }

        var kept = page.Take(size).ToList();
        var next = page.Count > size ? new NameCursor(kept[^1].CreatedAtUtc.ToString(MarkFormat, CultureInfo.InvariantCulture), kept[^1].Id).Encode(filters) : null;
        return new ObjectionCasePage(await SummariesAsync(kept, cancellationToken).ConfigureAwait(false), next);
    }

    public async Task<Result<ObjectionCaseDetail>> Handle(GetObjectionCaseQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var found = await context.ObjectionCases.AsNoTracking()
            .Join(context.Timesheets.AsNoTracking(), objection => objection.TimesheetId, version => version.Id, (objection, version) => new { objection, version })
            .SingleOrDefaultAsync(pair => pair.objection.Id == query.ObjectionCaseId, cancellationToken)
            .ConfigureAwait(false);
        if (found is null
            || !await query.Scope.IncludesAsync(found.objection.EmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false)
            || !await (await TimesheetWeekReach.OfAsync(query.Scope, scopeFilter, structure, organization, cancellationToken).ConfigureAwait(false))
                .ReachesAsync(found.objection.EmployeeId, found.objection.WeekStart, cancellationToken)
                .ConfigureAwait(false))
        {
            // 07 §2.3: a case of a worker out of reach, of another tenant or that does not exist is the same answer.
            return Error.NotFound(ErrorCodes.NotFound, "No hay un caso de objeción con ese id a tu alcance.");
        }

        var summary = (await SummariesAsync([found.objection], cancellationToken).ConfigureAwait(false))[0];
        return new ObjectionCaseDetail(
            summary,
            new ObjectedVersionView(
                found.version.Id,
                found.version.Version,
                found.version.Status,
                System.Buffers.Text.Base64Url.EncodeToString(found.version.ContentSha256),
                found.version.SupersededById));
    }

    /// <summary>Where the previous page ended (when its last case was opened, and its id), or null when the cursor does not decode or has other filters.</summary>
    internal static (DateTime Opened, Guid Id)? After(string? cursor, string filters) =>
        NameCursor.Decode(cursor, filters) is { } mark
        && DateTime.TryParseExact(mark.Name, MarkFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var opened)
            ? (opened, mark.Id)
            : null;

    /// <summary>The filters of the list as its cursor keeps them, in their canonical form: a cursor of a query with other filters is refused.</summary>
    internal static string Filters(ListObjectionCasesQuery query) =>
        string.Join('&', "list=timesheet-objection-cases", "status=" + string.Join(',', query.Status.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)));

    /// <summary>The cases with the names of their workers and of who took them, one query per kind.</summary>
    /// <exception cref="InvalidOperationException">The worker of a case is not an employee of its tenant: the data of the tenant is inconsistent.</exception>
    private async Task<IReadOnlyList<ObjectionCaseSummary>> SummariesAsync(List<TimesheetObjectionCaseRecord> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var names = await organization.GetEmployeeDisplayNamesAsync([.. rows.Select(static row => row.EmployeeId).Distinct()], cancellationToken).ConfigureAwait(false);
        var assignees = await members.FindManyAsync(
                [.. rows.Where(static row => row.AssignedToUserId is not null).Select(static row => row.AssignedToUserId!.Value).Distinct()], cancellationToken)
            .ConfigureAwait(false);
        return
        [
            .. rows.Select(row => new ObjectionCaseSummary(
                row.Id,
                row.TimesheetId,
                TimesheetReads.Employee(row.EmployeeId, names),
                TimesheetReads.Day(row.WeekStart),
                JsonSerializer.Deserialize<string[]>(row.ObjectedDatesJson) ?? [],
                row.Status,
                row.AssignedToUserId is { } user ? new CaseAssigneeView(user.Value, assignees.TryGetValue(user, out var member) ? member.DisplayName : null) : null,
                TimesheetReads.Text(row.CreatedAtUtc),
                row.ResolvedAtUtc is { } resolved ? TimesheetReads.Text(resolved) : null,
                row.ResolutionCode)),
        ];
    }
}
