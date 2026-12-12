namespace Jornada.Modules.TimeTracking.Contracts;

/// <summary>
/// Marker of the TimeTracking contracts assembly (05 §3.3). Queries, integration events and DTOs that other modules may consume go
/// here: since BLK-F1-006, the events of the punch path (<c>IntegrationEvents</c>). It lets hosts and architecture tests locate the assembly with
/// <c>typeof(TimeTrackingContracts).Assembly</c>.
/// </summary>
public static class TimeTrackingContracts;
