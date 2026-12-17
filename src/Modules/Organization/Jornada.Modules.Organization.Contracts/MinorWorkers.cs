using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// The workers under 18 that a level of the structure reaches (RN-051, D36; BLK-F2-003 part 3i): Scheduling refuses to program for them what art. 177 and
/// 178 forbid (RN-047, last row), and the calculation of a workday caps the daily limit of a worker under 16 (RN-046). Read over the tables of Organization
/// in the tenant of the request (row-level security and the tenant filter of EF), so a worker of another tenant is never in the answer.
/// <para>
/// Data minimization (D36, 08 §3): only the identifier of each worker and the two dates the rules read, nothing of a worker who is 18 or older on every
/// date asked, and the day they turn 16 only while it is still ahead. These dates are personal data: a caller never writes them, nor whether a worker is a
/// minor, to a log, to telemetry, to an event, to the free text of an audit entry or to a problem detail.
/// </para>
/// </summary>
public interface IMinorWorkers
{
    /// <summary>
    /// The workers that <paramref name="level"/> reaches on some date of <paramref name="dates"/> on which they are under 18 (<see cref="MinorWorker.IsUnder18"/>),
    /// by id:
    /// <list type="bullet">
    /// <item><see cref="WorkerReach.Employee"/>: the worker <paramref name="target"/>, on every date.</item>
    /// <item><see cref="WorkerReach.PolicyGroup"/>, <see cref="WorkerReach.Team"/>, <see cref="WorkerReach.WorkSite"/>: the members of the group or the team
    /// and the workers adscribed to the work site, on the dates of their membership or adscription (<c>[ValidFrom, ValidTo)</c>).</item>
    /// <item><see cref="WorkerReach.Employer"/>: the workers of a labour relation with the employer, from the hire date to the termination date, both
    /// included (RF-ADM-015 CA1).</item>
    /// <item><see cref="WorkerReach.Tenant"/>: the workers of any labour relation of the tenant, on the same dates.</item>
    /// </list>
    /// </summary>
    /// <param name="level">The level of the structure.</param>
    /// <param name="target">The worker, group, team, work site or employer; null for the whole tenant, and only then.</param>
    /// <param name="dates">The dates, both ends included.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentException">A target with the whole tenant, or none with another level.</exception>
    ValueTask<IReadOnlyList<MinorWorker>> ListAsync(WorkerReach level, Guid? target, DateInterval dates, CancellationToken cancellationToken);
}

/// <summary>
/// A level of the structure that reaches workers: those of an assignment of a schedule (06 ENT-ScheduleAssignment <c>TargetType</c>), in the same order.
/// </summary>
public enum WorkerReach
{
    /// <summary>One worker.</summary>
    Employee,

    /// <summary>The members of a group of policies.</summary>
    PolicyGroup,

    /// <summary>The members of a team.</summary>
    Team,

    /// <summary>The workers adscribed to a work site.</summary>
    WorkSite,

    /// <summary>The workers of a labour relation with an employer.</summary>
    Employer,

    /// <summary>Every worker of the tenant.</summary>
    Tenant,
}

/// <summary>
/// A worker under 18 on some date asked (<see cref="IMinorWorkers.ListAsync"/>), with the dates of RN-051 (06 <c>Employee.Age16Date</c> and
/// <c>MajorityDate</c>, which RN-051 calls <c>Turns16On</c> and <c>Turns18On</c>; the date of birth is never kept, D36).
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="Age16Date">The day they turn 16; null when they are 16 or older on every date asked.</param>
/// <param name="MajorityDate">The day they turn 18; null only in a row that lacks it (Organization refuses it).</param>
public sealed record MinorWorker(EmployeeId Employee, LocalDate? Age16Date, LocalDate? MajorityDate)
{
    /// <summary>RN-051: <c>IsUnder16(d) = Turns16On is not null AND d &lt; Turns16On</c>.</summary>
    /// <param name="date">The date.</param>
    public bool IsUnder16(LocalDate date) => Age16Date is { } sixteen && date < sixteen;

    /// <summary>
    /// RN-051: <c>IsUnder18(d) = Turns18On is not null AND d &lt; Turns18On</c>. <c>SUPUESTO</c> of BLK-F2-003 (as Scheduling reads it): a worker under 16
    /// is also under 18, whatever <see cref="MajorityDate"/> holds.
    /// </summary>
    /// <param name="date">The date.</param>
    public bool IsUnder18(LocalDate date) => IsUnder16(date) || (MajorityDate is { } eighteen && date < eighteen);
}
