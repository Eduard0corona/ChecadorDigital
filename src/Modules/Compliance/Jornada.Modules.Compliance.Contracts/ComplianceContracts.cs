namespace Jornada.Modules.Compliance.Contracts;

/// <summary>
/// Marker of the Compliance contracts assembly (05 §3.3). Queries, integration events and DTOs that other modules may consume go
/// here; the assembly is empty on purpose until a functional block publishes the first contract. It lets hosts and architecture
/// tests locate the assembly with <c>typeof(ComplianceContracts).Assembly</c>.
/// </summary>
public static class ComplianceContracts;
