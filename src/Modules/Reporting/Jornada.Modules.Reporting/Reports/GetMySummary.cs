using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>The summary of the worker (07 <c>GET /me/summary?granularity=&amp;from=&amp;to=</c> and its alias), its parameters as received.</summary>
/// <param name="Person">The authenticated person: the worker is their employee record (<see cref="ITenantMembers.GetEmployeeAsync"/>), never a parameter.</param>
/// <param name="Scope">The scope of <c>Report.View</c> of the caller: it must reach that record.</param>
/// <param name="Granularity"><c>week</c> or <c>month</c>.</param>
/// <param name="From">The first date, <c>yyyy-MM-dd</c>.</param>
/// <param name="To">The last date, <c>yyyy-MM-dd</c>.</param>
internal sealed record GetMySummaryQuery(UserId Person, EmployeeScope Scope, string? Granularity, string? From, string? To) : IQuery<MySummaryView>;

/// <summary>The shape of the summary (<see cref="MySummary.Check"/>): a 400 <c>ValidationFailed</c> for each parameter that is wrong.</summary>
internal sealed class GetMySummaryValidator : IValidator<GetMySummaryQuery>
{
    public IReadOnlyList<Error> Validate(GetMySummaryQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return MySummary.Check(instance.Granularity, instance.From, instance.To);
    }
}

/// <summary>
/// Answers the summary of the worker from <c>rep.DailyEmployeeFact</c>: the days of their own employee record in the range, read by that id alone (RLS
/// bounds the tenant), split with <see cref="MySummary"/>.
/// </summary>
/// <remarks>
/// SUPUESTO: a person without an employee record in the tenant (or whose membership is not active), or whose <c>Report.View</c> does not reach their own
/// record (the aggregates of direction, support), has no days: the summary comes with its periods and no day in them, as <c>GET /me/corrections</c> gives
/// an empty list. The weeks start on the <c>week_start_day</c> in force on <c>from</c> (Monday by default, the ISO week), as in <c>GET /reports</c>; the
/// closing of the evaluation takes the largest policies in force in the range (S5).
/// </remarks>
internal sealed class GetMySummaryHandler(
    ReportingDbContext context,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IReportStructure structure,
    ILegalParameters legal,
    IClock clock)
    : IQueryHandler<GetMySummaryQuery, MySummaryView>
{
    public async Task<Result<MySummaryView>> Handle(GetMySummaryQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // The validator already checked the shapes: these parse.
        _ = MySummary.TryParseGranularity(query.Granularity, out var granularity);
        _ = ReportCatalog.TryParseDate(query.From, out var from);
        _ = ReportCatalog.TryParseDate(query.To, out var to);
        var now = clock.GetCurrentInstant();
        var weekStart = granularity == ReportGranularity.Week
            ? await ReportCalendar.WeekStartAsync(legal, from, cancellationToken).ConfigureAwait(false)
            : (IsoDayOfWeek?)null;

        IReadOnlyList<FactRow> rows = [];
        Instant? dataAsOf = null;
        EvaluationClosing? closing = null;
        if (await OwnRecordAsync(query, cancellationToken).ConfigureAwait(false) is { } employee)
        {
            (rows, dataAsOf) = await ReadAsync(employee, from, to, cancellationToken).ConfigureAwait(false);
            if (rows.Count > 0)
            {
                closing = await ReportCalendar.ClosingAsync(structure, new DateInterval(from, to), cancellationToken).ConfigureAwait(false);
            }
        }

        return MySummary.Build(rows, from, to, granularity, weekStart, closing, now, dataAsOf);
    }

    /// <summary>The employee record of the caller when their <c>Report.View</c> reaches it; null otherwise.</summary>
    private async Task<EmployeeId?> OwnRecordAsync(GetMySummaryQuery query, CancellationToken cancellationToken)
    {
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return null;
        }

        return await query.Scope.IncludesAsync(employee, scopeFilter, cancellationToken).ConfigureAwait(false) ? employee : null;
    }

    /// <summary>The days of <paramref name="employee"/> from <paramref name="from"/> to <paramref name="to"/>, and the latest update among them.</summary>
    private async Task<(IReadOnlyList<FactRow> Rows, Instant? DataAsOf)> ReadAsync(
        EmployeeId employee, LocalDate from, LocalDate to, CancellationToken cancellationToken)
    {
        var first = from.ToDateOnly();
        var last = to.ToDateOnly();
        var facts = await context.DailyEmployeeFacts.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.WorkdayDate >= first && row.WorkdayDate <= last)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (facts.Count == 0)
        {
            return ([], null);
        }

        var latest = facts.Max(static fact => fact.UpdatedAtUtc);
        return ([.. facts.Select(static fact => fact.ToFactRow())], Instant.FromDateTimeUtc(DateTime.SpecifyKind(latest, DateTimeKind.Utc)));
    }
}
