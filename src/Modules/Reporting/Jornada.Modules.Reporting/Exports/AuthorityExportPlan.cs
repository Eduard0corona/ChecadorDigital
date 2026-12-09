using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// What an authority export generates (04 REP-028, RF-AUT-001; BLK-F1-029 part 29g-1): the employer, the work sites and the workers it is limited to
/// (none means all of them), the period and whether it includes the exact coordinates, with the files and columns of its template version.
/// </summary>
/// <param name="EmployerId">The employer, obligatory.</param>
/// <param name="WorkSites">The work sites it is limited to; empty for every work site of the employer.</param>
/// <param name="Employees">The workers it is limited to; empty for every worker of the employer in the period.</param>
/// <param name="Dates">The workday dates, both ends included.</param>
/// <param name="IncludeCoordinates">Whether the request included the exact coordinates with its justification (PRV-035, RF-AUT-002 CA2).</param>
/// <param name="Template">The files and columns of the template version the request chose (RN-242, RF-AUT-006).</param>
internal sealed record AuthorityExportPlan(
    Guid EmployerId,
    IReadOnlySet<Guid> WorkSites,
    IReadOnlySet<EmployeeId> Employees,
    DateInterval Dates,
    bool IncludeCoordinates,
    ExportTemplateDefinition Template)
{
    /// <summary>
    /// The plan of <paramref name="job"/> with <paramref name="template"/>, from the request it stored in <c>FiltersJson</c> (29e-1); null when the
    /// job is not an authority export or its filters do not read as the request wrote them.
    /// </summary>
    /// <param name="job">The export.</param>
    /// <param name="template">The definition of the template version the export names.</param>
    public static AuthorityExportPlan? For(ExportJob job, ExportTemplateDefinition template)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(template);
        var (from, to) = ExportReads.Period(job.FiltersJson);
        return ExportReads.Authority(job) is { } scope
            && !scope.EmployeeIds.Contains(Guid.Empty)
            && AuthorityExports.Date(from) is { } first
            && AuthorityExports.Date(to) is { } last
            && first <= last
                ? new AuthorityExportPlan(
                    scope.EmployerId,
                    scope.WorkSiteIds.ToHashSet(),
                    scope.EmployeeIds.Select(static id => EmployeeId.From(id)).ToHashSet(),
                    new DateInterval(first, last),
                    scope.IncludeSensitive.Coordinates,
                    template)
                : null;
    }

    /// <summary>Whether the export reaches <paramref name="employee"/>.</summary>
    /// <param name="employee">The worker.</param>
    public bool Reaches(EmployeeId employee) => Employees.Count == 0 || Employees.Contains(employee);

    /// <summary>Whether the export reaches <paramref name="workSite"/>.</summary>
    /// <param name="workSite">The work site.</param>
    public bool Reaches(Guid workSite) => WorkSites.Count == 0 || WorkSites.Contains(workSite);

    /// <summary>
    /// Whether the export holds a day of a workday or a punch: of its employer, on a work site it reaches and with its workday date in the period (04
    /// REP-028: "solo sus días bajo ese patrón").
    /// </summary>
    /// <param name="employer">The employer the day was recorded under.</param>
    /// <param name="workSite">The work site the day was recorded at.</param>
    /// <param name="date">The workday date.</param>
    public bool Holds(Guid employer, Guid workSite, LocalDate date) => employer == EmployerId && Reaches(workSite) && Dates.Contains(date);
}
