namespace Jornada.Modules.Scheduling.Contracts;

/// <summary>
/// Marker of the Scheduling contracts assembly (05 §3.3). Queries, integration events and DTOs that other modules may consume go
/// here; the assembly is empty on purpose until a functional block publishes the first contract. It lets hosts and architecture
/// tests locate the assembly with <c>typeof(SchedulingContracts).Assembly</c>.
/// </summary>
public static class SchedulingContracts;
