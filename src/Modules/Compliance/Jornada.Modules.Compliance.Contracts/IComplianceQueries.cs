using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Contracts;

/// <summary>
/// The synchronous queries of Compliance for other modules (05 §3.4: Attendance consumes the contracts of Compliance), over the tables of the module in the
/// tenant of the request or the job. Identifiers, numbers and instants only: never the text of a document or data of a person.
/// </summary>
public interface IComplianceQueries
{
    /// <summary>
    /// The versions of the agreement of register of <paramref name="employerId"/> that <paramref name="employee"/> accepted, by any channel (RN-168: the
    /// app, the web portal, or paper, CCT or regulation registered by HR), each with the instant its acceptance was recorded: what tells which version
    /// their records of an instant are tied to (<see cref="AgreementAcceptanceHistory.InForceAt"/>). Empty when the employer has no agreement, when the
    /// worker accepted none of its versions, or when the id is not a worker of the tenant. A decline is not listed: it never undoes an acceptance.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="employerId">The employer of the agreement: that of the labour relation of the worker in force on the date of the record.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<AgreementAcceptanceHistory> GetAgreementAcceptancesAsync(EmployeeId employee, Guid employerId, CancellationToken cancellationToken);

    /// <summary>
    /// The standing of <paramref name="employee"/> before the agreement of register of <paramref name="employerId"/> just before each of the
    /// <paramref name="moments"/> (RN-168; 04 §2.2 <c>AgreementStatus</c> and <c>AgreementVersion</c>, MET-045; BLK-F1-032 part 32b-1): from their acts
    /// recorded before it and the versions published before it, by the same rule as <c>/me/agreement</c> and the progress of the acceptance. One read of
    /// the agreement for every moment, so the attendance of a range of dates asks once. <see cref="AgreementStandingAt.Without"/> for every moment when the
    /// employer has no agreement or the id is not a worker of the tenant.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="employerId">The employer of the agreement: that of the labour relation of the worker in force on the date of each moment.</param>
    /// <param name="moments">The moments, in any order (an attendance passes the end of each date, the start of the next one in its zone).</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The standing just before each distinct moment.</returns>
    ValueTask<IReadOnlyDictionary<Instant, AgreementStandingAt>> GetAgreementStandingsAsync(
        EmployeeId employee, Guid employerId, IReadOnlyCollection<Instant> moments, CancellationToken cancellationToken);
}
