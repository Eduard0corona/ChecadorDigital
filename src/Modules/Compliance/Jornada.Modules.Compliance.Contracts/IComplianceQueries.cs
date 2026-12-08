using Jornada.SharedKernel;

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
}
