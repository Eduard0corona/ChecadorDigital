using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Structure;

/// <summary>
/// The structure of the reports for Reporting (<see cref="IReportStructure"/>, BLK-F1-032 part 32d-1), over the tables of the module in the tenant of the
/// request (row-level security and the tenant filter of EF): one read each.
/// </summary>
internal sealed class ReportStructureQueries(OrganizationDbContext context) : IReportStructure
{
    private static readonly PolicyDefinition OpenWorkdayMax = Definition("open_workday_max_hours");

    private static readonly PolicyDefinition AbsenceDetectionDelay = Definition("absence_detection_delay_hours");

    public async ValueTask<IReadOnlyList<Guid>> GetDepartmentSubtreeAsync(Guid department, CancellationToken cancellationToken) =>
        await context.DepartmentClosures.AsNoTracking()
            .Where(row => row.AncestorId == department)
            .Select(static row => row.DescendantId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<TeamMembershipPeriod>> ListTeamMembershipsAsync(
        IReadOnlyCollection<Guid>? teams, DateInterval dates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dates);
        var first = dates.Start.ToDateOnly();
        var last = dates.End.ToDateOnly();
        var rows = context.TeamMemberships.AsNoTracking().Where(row => row.ValidFrom <= last && (row.ValidTo == null || row.ValidTo > first));
        if (teams is not null)
        {
            // One parameter (OPENJSON), whatever the number of teams.
            List<Guid> wanted = [.. teams.Distinct()];
            rows = rows.Where(row => wanted.Contains(row.TeamId));
        }

        var memberships = await rows.Select(static row => new { row.TeamId, row.EmployeeId, row.ValidFrom, row.ValidTo })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return
        [
            .. memberships.Select(static row => new TeamMembershipPeriod(
                row.TeamId,
                EmployeeId.From(row.EmployeeId),
                LocalDate.FromDateOnly(row.ValidFrom),
                row.ValidTo is { } end ? LocalDate.FromDateOnly(end) : null)),
        ];
    }

    public async ValueTask<IReadOnlyDictionary<Guid, string>> GetDepartmentNamesAsync(IReadOnlyCollection<Guid> departments, CancellationToken cancellationToken)
    {
        var wanted = Bounded(departments);
        return wanted.Count == 0
            ? new Dictionary<Guid, string>()
            : await context.Departments.AsNoTracking()
                .Where(row => wanted.Contains(row.Id))
                .ToDictionaryAsync(static row => row.Id, static row => row.Name, cancellationToken)
                .ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyDictionary<Guid, string>> GetTeamNamesAsync(IReadOnlyCollection<Guid> teams, CancellationToken cancellationToken)
    {
        var wanted = Bounded(teams);
        return wanted.Count == 0
            ? new Dictionary<Guid, string>()
            : await context.Teams.AsNoTracking()
                .Where(row => wanted.Contains(row.Id))
                .ToDictionaryAsync(static row => row.Id, static row => row.Name, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>The values of both keys in force on some date of the interval, at every level and target, then the largest with the default.</summary>
    public async ValueTask<EvaluationClosingPolicies> GetLargestEvaluationClosingAsync(DateInterval dates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dates);
        var first = dates.Start.ToDateOnly();
        var last = dates.End.ToDateOnly();
        var policy = nameof(PolicyArea.Attendance);
        var openKey = OpenWorkdayMax.Key.Name;
        var delayKey = AbsenceDetectionDelay.Key.Name;
        var values = await context.PolicyValues.AsNoTracking()
            .Where(row => row.Policy == policy && (row.Key == openKey || row.Key == delayKey))
            .Where(row => row.ValidFrom <= last && (row.ValidTo == null || row.ValidTo > first))
            .Select(static row => new { row.Key, row.ValueJson })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // A value is checked against the kind of its key when it is saved (5d-1): a whole number of hours in its range.
        long Largest(PolicyDefinition definition) => values
            .Where(row => row.Key == definition.Key.Name)
            .Select(static row => JsonSerializer.Deserialize<long>(row.ValueJson))
            .Append(definition.Default!.Value.GetInt64())
            .Max();

        return new EvaluationClosingPolicies(Duration.FromHours(Largest(OpenWorkdayMax)), Duration.FromHours(Largest(AbsenceDetectionDelay)));
    }

    private static List<Guid> Bounded(IReadOnlyCollection<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var distinct = ids.Distinct().ToList();
        return distinct.Count <= ReportStructureLimits.MaxNames
            ? distinct
            : throw new ArgumentException($"At most {ReportStructureLimits.MaxNames} names are read at once.", nameof(ids));
    }

    private static PolicyDefinition Definition(string name) =>
        PolicyCatalog.Find(PolicyArea.Attendance, name) is { Default: not null } definition
            ? definition
            : throw new InvalidOperationException($"The catalogue of 03 §12.3 has no default for Attendance.{name}.");
}
