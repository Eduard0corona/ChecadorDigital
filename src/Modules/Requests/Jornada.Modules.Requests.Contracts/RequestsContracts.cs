namespace Jornada.Modules.Requests.Contracts;

/// <summary>
/// Marker of the Requests contracts assembly (05 §3.3). Queries, integration events and DTOs that other modules may consume go
/// here; the assembly is empty on purpose until a functional block publishes the first contract. It lets hosts and architecture
/// tests locate the assembly with <c>typeof(RequestsContracts).Assembly</c>.
/// </summary>
public static class RequestsContracts;
