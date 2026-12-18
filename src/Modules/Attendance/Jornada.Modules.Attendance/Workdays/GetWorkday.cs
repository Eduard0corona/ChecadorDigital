using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>The detail of one day of the person (07 <c>GET /me/workdays/{workdayDate}</c>), its date as received.</summary>
/// <param name="Person">The authenticated person: the worker is their employee record (<see cref="ITenantMembers.GetEmployeeAsync"/>), never a parameter.</param>
/// <param name="WorkdayDate">The date, <c>yyyy-MM-dd</c>.</param>
internal sealed record GetMyWorkdayQuery(UserId Person, string? WorkdayDate) : IQuery<WorkdayDetail>;

/// <summary>The detail of one day of a worker (07 <c>GET /employees/{employeeId}/workdays/{workdayDate}</c>), its date as received.</summary>
/// <param name="Scope">The scope of <c>Punch.View</c> of the caller: it must reach the worker, and each workday by the structure of its date.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WorkdayDate">The date, <c>yyyy-MM-dd</c>.</param>
internal sealed record GetEmployeeWorkdayQuery(EmployeeScope Scope, Guid EmployeeId, string? WorkdayDate) : IQuery<WorkdayDetail>;

/// <summary>The date of the detail of the person (<see cref="WorkdayRange.CheckDate"/>): a 400 <c>ValidationFailed</c> when it is wrong.</summary>
internal sealed class GetMyWorkdayValidator : IValidator<GetMyWorkdayQuery>
{
    public IReadOnlyList<Error> Validate(GetMyWorkdayQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return WorkdayRange.CheckDate(instance.WorkdayDate);
    }
}

/// <summary>The date of the detail of a worker (<see cref="WorkdayRange.CheckDate"/>): a 400 <c>ValidationFailed</c> when it is wrong.</summary>
internal sealed class GetEmployeeWorkdayValidator : IValidator<GetEmployeeWorkdayQuery>
{
    public IReadOnlyList<Error> Validate(GetEmployeeWorkdayQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return WorkdayRange.CheckDate(instance.WorkdayDate);
    }
}

/// <summary>
/// Answers the detail of a day of the person from <c>att.WorkdayRecord</c> and TimeTracking: the workdays of their own employee record on that date, read by
/// that id alone (the tenant is bounded by the EF filter and by RLS).
/// </summary>
/// <remarks>
/// SUPUESTO: a date without a calculated workday is a 404, and so is a person without an employee record in the tenant: there is no day to detail, and the
/// history (<c>GET /me/workdays</c>) lists only the dates with one.
/// </remarks>
internal sealed class GetMyWorkdayHandler(AttendanceDbContext context, ITenantMembers members, ITimeTrackingQueries timeTracking)
    : IQueryHandler<GetMyWorkdayQuery, WorkdayDetail>
{
    public async Task<Result<WorkdayDetail>> Handle(GetMyWorkdayQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return WorkdayDetailReads.NoWorkday();
        }

        var date = WorkdayRange.DateOf(query.WorkdayDate);
        var rows = await WorkdayReads.RowsAsync(context, employee, new DateInterval(date, date), cancellationToken).ConfigureAwait(false);
        return await WorkdayDetailReads.DetailAsync(timeTracking, members, employee, date, rows, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Answers the detail of a day of a worker for their manager, HR, the administrator, payroll and the auditor, with the scope of the lists (22a): a worker
/// outside the scope today, of another tenant or that does not exist is a 404 (07 §2.3, 05 §4.5), and of those it reaches, only the workdays whose date
/// also falls in the scope (<see cref="WorkdayReach"/>, D54 DD-1, D63); a date with none of them is a 404 as well.
/// </summary>
internal sealed class GetEmployeeWorkdayHandler(
    AttendanceDbContext context,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    IReportStructure structure,
    ITenantMembers members,
    ITimeTrackingQueries timeTracking)
    : IQueryHandler<GetEmployeeWorkdayQuery, WorkdayDetail>
{
    public async Task<Result<WorkdayDetail>> Handle(GetEmployeeWorkdayQuery query, CancellationToken cancellationToken)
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

        var date = WorkdayRange.DateOf(query.WorkdayDate);
        var reach = await WorkdayReach.OfAsync(query.Scope, placements, scopeFilter, structure, cancellationToken).ConfigureAwait(false);
        var rows = await WorkdayReads.RowsAsync(context, employee, new DateInterval(date, date), cancellationToken).ConfigureAwait(false);
        var seen = rows
            .Where(row => reach.Reaches(LocalDate.FromDateOnly(row.WorkdayDate), row.EmployerId, row.WorkSiteId, row.DepartmentId))
            .ToList();
        return await WorkdayDetailReads.DetailAsync(timeTracking, members, employee, date, seen, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>The reads both details share: what TimeTracking keeps of the day and the names of the people who acted on its corrections.</summary>
internal static class WorkdayDetailReads
{
    /// <summary>The 404 of a date without a calculated workday the caller can see: the same answer whether it was not calculated or is out of reach.</summary>
    public static Error NoWorkday() => Error.NotFound(ErrorCodes.NotFound, "No hay una jornada calculada de ese día a tu alcance.");

    /// <summary>
    /// The detail of <paramref name="date"/> with its <paramref name="rows"/> (a 404 without any): one read of TimeTracking for every punch, correction and
    /// note of the day, and one of the names of the people.
    /// </summary>
    public static async Task<Result<WorkdayDetail>> DetailAsync(
        ITimeTrackingQueries timeTracking,
        ITenantMembers members,
        EmployeeId employee,
        LocalDate date,
        IReadOnlyList<WorkdayRecord> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return NoWorkday();
        }

        HashSet<Guid> punches = [.. rows.SelectMany(WorkdayViews.AllPunchesOf)];
        var day = await timeTracking.GetDayRecordAsync(employee, date, punches, cancellationToken).ConfigureAwait(false);
        var people = WorkdayDetails.PeopleOf(day);
        var names = people.Count == 0
            ? new Dictionary<UserId, string>()
            : (await members.FindManyAsync(people, cancellationToken).ConfigureAwait(false))
                .ToDictionary(static pair => pair.Key, static pair => pair.Value.DisplayName);
        return WorkdayDetails.Of(date, rows, day, names);
    }
}
