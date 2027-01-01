using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>What a reading of the direct manager of a person at an instant accredits (<see cref="IOrganizationQueries.ReadDirectManagerAsync"/>).</summary>
public enum DirectManagerStanding
{
    /// <summary>
    /// Not accredited: no adscription in force at the instant (none started yet, one ended without a successor from that day, a real gap), or not a worker
    /// of the tenant. Unknown data, not "without a manager": a caller that must not read it as A-2 fails closed.
    /// </summary>
    NotPlaced = 0,

    /// <summary>Placed that day, in an adscription in force, without a direct manager assigned on its local date (A-2: HR of the scope).</summary>
    NoManager = 1,

    /// <summary>Placed that day, with the direct manager of the assignment in force on its local date (06 ENT-ManagerAssignment, D38).</summary>
    Manager = 2,
}

/// <summary>
/// The direct manager of a person at an instant, with what accredits it (<c>SUPUESTO</c> 271; RN-200, A-2; recommendation of the authorized assistant on
/// #600, comment 8251795516): the adscription in force at the instant and its local date, read as <c>GetPunchContextAsync</c> reads them, and the
/// assignment of the manager in force on that date. Both rows are read in one statement, so they come from the same version of the data of the person.
/// </summary>
/// <param name="Standing">What the reading accredits.</param>
/// <param name="AdscriptionId">The row of the adscription in force (06 ENT-EmployeeAssignment <c>Id</c>); null when <see cref="DirectManagerStanding.NotPlaced"/>.</param>
/// <param name="Date">The local date of the instant in the zone of the work site of that adscription (its last day across a change of zone toward the west,
/// D18); null when <see cref="DirectManagerStanding.NotPlaced"/>.</param>
/// <param name="ManagerAssignmentId">The row of the assignment of the manager (06 ENT-ManagerAssignment <c>Id</c>); only with
/// <see cref="DirectManagerStanding.Manager"/>.</param>
/// <param name="Manager">The direct manager; only with <see cref="DirectManagerStanding.Manager"/>.</param>
public sealed record DirectManagerReading(
    DirectManagerStanding Standing, Guid? AdscriptionId, LocalDate? Date, Guid? ManagerAssignmentId, EmployeeId? Manager)
{
    /// <summary>A reading that accredits nothing.</summary>
    public static DirectManagerReading NotPlaced { get; } = new(DirectManagerStanding.NotPlaced, null, null, null, null);

    /// <summary>Placed in <paramref name="adscriptionId"/> on <paramref name="date"/>, without a manager that day (A-2).</summary>
    public static DirectManagerReading WithoutManager(Guid adscriptionId, LocalDate date) => new(DirectManagerStanding.NoManager, adscriptionId, date, null, null);

    /// <summary>Placed in <paramref name="adscriptionId"/> on <paramref name="date"/>, with <paramref name="manager"/> by <paramref name="assignmentId"/>.</summary>
    public static DirectManagerReading WithManager(Guid adscriptionId, LocalDate date, Guid assignmentId, EmployeeId manager) =>
        new(DirectManagerStanding.Manager, adscriptionId, date, assignmentId, manager);
}
