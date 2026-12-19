using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>The calculated workdays of the person (07 <c>GET /me/workdays?from=&amp;to=</c>), their parameters as received.</summary>
/// <param name="Person">The authenticated person: the worker is their employee record (<see cref="ITenantMembers.GetEmployeeAsync"/>), never a parameter.</param>
/// <param name="From">The first date, <c>yyyy-MM-dd</c>.</param>
/// <param name="To">The last date, <c>yyyy-MM-dd</c>.</param>
internal sealed record ListMyWorkdaysQuery(UserId Person, string? From, string? To) : IQuery<WorkdayPage>;

/// <summary>The calculated workdays of a worker (07 <c>GET /employees/{employeeId}/workdays?from=&amp;to=</c>), their parameters as received.</summary>
/// <param name="Scope">The scope of <c>Punch.View</c> of the caller: it must reach the worker, and each workday by the structure of its date.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="From">The first date, <c>yyyy-MM-dd</c>.</param>
/// <param name="To">The last date, <c>yyyy-MM-dd</c>.</param>
internal sealed record ListEmployeeWorkdaysQuery(EmployeeScope Scope, Guid EmployeeId, string? From, string? To) : IQuery<WorkdayPage>;

/// <summary>The range of the history of the person (<see cref="WorkdayRange.Check"/>): a 400 <c>ValidationFailed</c> for each parameter that is wrong.</summary>
internal sealed class ListMyWorkdaysValidator : IValidator<ListMyWorkdaysQuery>
{
    public IReadOnlyList<Error> Validate(ListMyWorkdaysQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return WorkdayRange.Check(instance.From, instance.To);
    }
}

/// <summary>The range of the view of a worker (<see cref="WorkdayRange.Check"/>): a 400 <c>ValidationFailed</c> for each parameter that is wrong.</summary>
internal sealed class ListEmployeeWorkdaysValidator : IValidator<ListEmployeeWorkdaysQuery>
{
    public IReadOnlyList<Error> Validate(ListEmployeeWorkdaysQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return WorkdayRange.Check(instance.From, instance.To);
    }
}

/// <summary>
/// Answers the history of the person from <c>att.WorkdayRecord</c>: the workdays of their own employee record in the range, read by that id alone (the
/// tenant is bounded by the EF filter and by RLS).
/// </summary>
/// <remarks>
/// SUPUESTO: a person without an employee record in the tenant (or whose membership is not active) has no workdays: the list comes empty, as
/// <c>GET /me/punches</c> and <c>GET /me/summary</c> answer. Only the dates with a calculated workday are listed; a date without one (rest, "Sin registro")
/// is not invented here.
/// </remarks>
internal sealed class ListMyWorkdaysHandler(AttendanceDbContext context, ITenantMembers members, ITimeTrackingQueries timeTracking)
    : IQueryHandler<ListMyWorkdaysQuery, WorkdayPage>
{
    public async Task<Result<WorkdayPage>> Handle(ListMyWorkdaysQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return new WorkdayPage([], NextCursor: null);
        }

        var rows = await WorkdayReads.RowsAsync(context, employee, WorkdayRange.Of(query.From, query.To), cancellationToken).ConfigureAwait(false);
        return await WorkdayReads.PageAsync(timeTracking, employee, rows, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Answers the view of a worker for their manager, HR, the administrator, payroll and the auditor from <c>att.WorkdayRecord</c>: a worker outside the
/// scope today, of another tenant or that does not exist is a 404 (07 §2.3, 05 §4.5), and of those it reaches, the workdays whose date also falls in the
/// scope (<see cref="WorkdayReach"/>, D54 DD-1, D63).
/// </summary>
internal sealed class ListEmployeeWorkdaysHandler(
    AttendanceDbContext context,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    IReportStructure structure,
    ITimeTrackingQueries timeTracking)
    : IQueryHandler<ListEmployeeWorkdaysQuery, WorkdayPage>
{
    public async Task<Result<WorkdayPage>> Handle(ListEmployeeWorkdaysQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.EmployeeId == Guid.Empty)
        {
            // The empty UUID names no worker, and EmployeeId.From refuses it: the same 404 as one that does not exist, never a 500.
            return Error.NotFound(ErrorCodes.NotFound, "No hay un trabajador con ese id a tu alcance.");
        }

        var employee = EmployeeId.From(query.EmployeeId);
        if (!await query.Scope.IncludesAsync(employee, scopeFilter, cancellationToken).ConfigureAwait(false)
            || await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false) is not { } placements)
        {
            // 07 §2.3: a worker outside the scope, of another tenant or that does not exist is the same answer.
            return Error.NotFound(ErrorCodes.NotFound, "No hay un trabajador con ese id a tu alcance.");
        }

        var reach = await WorkdayReach.OfAsync(query.Scope, placements, scopeFilter, structure, cancellationToken).ConfigureAwait(false);
        var rows = await WorkdayReads.RowsAsync(context, employee, WorkdayRange.Of(query.From, query.To), cancellationToken).ConfigureAwait(false);
        var seen = rows
            .Where(row => reach.Reaches(LocalDate.FromDateOnly(row.WorkdayDate), row.EmployerId, row.WorkSiteId, row.DepartmentId))
            .ToList();
        return await WorkdayReads.PageAsync(timeTracking, employee, seen, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>The reads both lists share: the rows of a worker in a range, and their page with the evidence of their punches.</summary>
internal static class WorkdayReads
{
    /// <summary>The workdays of <paramref name="employee"/> whose date falls in <paramref name="range"/>, by date and then by their place in the date.</summary>
    public static async Task<IReadOnlyList<WorkdayRecord>> RowsAsync(
        AttendanceDbContext context, EmployeeId employee, DateInterval range, CancellationToken cancellationToken)
    {
        var first = range.Start.ToDateOnly();
        var last = range.End.ToDateOnly();
        return await context.WorkdayRecords.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.WorkdayDate >= first && row.WorkdayDate <= last)
            .OrderBy(static row => row.WorkdayDate)
            .ThenBy(static row => row.Ordinal)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>The page of <paramref name="rows"/>, with what TimeTracking says of their punches: one read for all of them.</summary>
    public static async Task<WorkdayPage> PageAsync(
        ITimeTrackingQueries timeTracking, EmployeeId employee, IReadOnlyList<WorkdayRecord> rows, CancellationToken cancellationToken)
    {
        HashSet<Guid> punches = [.. rows.SelectMany(WorkdayViews.PunchesOf)];
        var evidence = punches.Count == 0
            ? new Dictionary<Guid, PunchEvidence>()
            : (await timeTracking.GetPunchEvidenceAsync(employee, punches, cancellationToken).ConfigureAwait(false)).ToDictionary(static punch => punch.PunchId);
        return new WorkdayPage([.. rows.Select(row => WorkdayViews.Of(row, evidence))], NextCursor: null);
    }
}
