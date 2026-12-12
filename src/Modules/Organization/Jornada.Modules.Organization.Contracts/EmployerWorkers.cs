using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>A worker with a labour relation in force at an employer (<see cref="IOrganizationQueries.ListEmployerWorkersAsync"/>).</summary>
/// <param name="Employee">The worker.</param>
/// <param name="EmployeeNumber">Their number at that employer (06 ENT-Employment <c>EmployeeNumber</c>, unique by employer).</param>
public sealed record EmployerWorker(EmployeeId Employee, string EmployeeNumber);
