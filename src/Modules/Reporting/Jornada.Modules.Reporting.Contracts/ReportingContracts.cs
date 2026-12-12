namespace Jornada.Modules.Reporting.Contracts;

/// <summary>
/// Marker of the Reporting contracts assembly (05 §3.3). Queries, integration events and DTOs that other modules may consume go
/// here; the assembly is empty on purpose until a functional block publishes the first contract. It lets hosts and architecture
/// tests locate the assembly with <c>typeof(ReportingContracts).Assembly</c>.
/// </summary>
public static class ReportingContracts;
