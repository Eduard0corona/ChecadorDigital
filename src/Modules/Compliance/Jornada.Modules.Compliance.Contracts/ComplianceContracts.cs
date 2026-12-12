namespace Jornada.Modules.Compliance.Contracts;

/// <summary>
/// Marker of the Compliance contracts assembly (05 §3.3): the queries (<see cref="IComplianceQueries"/>), the integration events and the types that other
/// modules may consume. It lets hosts and architecture tests locate the assembly with <c>typeof(ComplianceContracts).Assembly</c>.
/// </summary>
public static class ComplianceContracts;
