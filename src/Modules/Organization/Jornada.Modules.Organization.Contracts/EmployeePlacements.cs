using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// Where a worker is placed over time (<see cref="IOrganizationQueries.GetEmployeePlacementsAsync"/>): every labour relation, adscription and membership
/// of a team, each with its period. Identifiers, zones and dates only. The effective schedule of a day reads the employer, the work site and the teams in
/// force on it (RN-040), and its holidays the employer and the work site (RN-048).
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="Employments">The labour relations (06 ENT-Employment), by hire date.</param>
/// <param name="Adscriptions">The adscriptions (06 ENT-EmployeeAssignment), by first day.</param>
/// <param name="Teams">The memberships of teams (06 ENT-Team, D38), by first day and then team.</param>
public sealed record EmployeePlacements(
    EmployeeId Employee,
    IReadOnlyList<EmploymentPeriod> Employments,
    IReadOnlyList<AdscriptionPeriod> Adscriptions,
    IReadOnlyList<TeamPeriod> Teams)
{
    /// <summary>The labour relation in force on <paramref name="date"/>, or null: not hired yet, terminated before it or between two relations.</summary>
    public EmploymentPeriod? EmploymentOn(LocalDate date) => Employments.LastOrDefault(period => period.Covers(date));

    /// <summary>The adscription in force on <paramref name="date"/>, or null.</summary>
    public AdscriptionPeriod? AdscriptionOn(LocalDate date) => Adscriptions.LastOrDefault(period => period.Covers(date));

    /// <summary>The teams the worker is a member of on <paramref name="date"/>: several at once is allowed (D38).</summary>
    public IReadOnlyList<TeamPeriod> TeamsOn(LocalDate date) => [.. Teams.Where(period => period.Covers(date))];
}

/// <summary>A labour relation with one employer (06 ENT-Employment).</summary>
/// <param name="EmploymentId">The relation.</param>
/// <param name="EmployerId">Its employer.</param>
/// <param name="HireDate">Its first day.</param>
/// <param name="TerminationDate">Its last day worked (inclusive, RF-ADM-015); null while it is open.</param>
public sealed record EmploymentPeriod(Guid EmploymentId, Guid EmployerId, LocalDate HireDate, LocalDate? TerminationDate)
{
    /// <summary>Whether the relation is in force on <paramref name="date"/>: from the hire date to the termination date, both included.</summary>
    public bool Covers(LocalDate date) => HireDate <= date && (TerminationDate is not { } last || date <= last);
}

/// <summary>An adscription to a work site (06 ENT-EmployeeAssignment), with the zone of that work site.</summary>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="TimeZone">Its IANA zone (06 ENT-WorkSite): the reference zone of a day on site (RN-002).</param>
/// <param name="ValidFrom">The first day.</param>
/// <param name="ValidTo">The first day after it (exclusive); null while it is the last one.</param>
public sealed record AdscriptionPeriod(Guid WorkSiteId, string TimeZone, LocalDate ValidFrom, LocalDate? ValidTo)
{
    /// <summary>Whether the adscription is in force on <paramref name="date"/> (half-open period).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}

/// <summary>A membership of a team (06 ENT-Team, D38).</summary>
/// <param name="TeamId">The team.</param>
/// <param name="ValidFrom">The first day in the team.</param>
/// <param name="ValidTo">The first day out of it (exclusive); null while it lasts.</param>
public sealed record TeamPeriod(Guid TeamId, LocalDate ValidFrom, LocalDate? ValidTo)
{
    /// <summary>Whether the worker is a member on <paramref name="date"/> (half-open period).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}
