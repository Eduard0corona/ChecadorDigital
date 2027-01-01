namespace Jornada.Modules.Scheduling.Contracts;

/// <summary>
/// Marker of the Scheduling contracts assembly (05 §3.3). Queries, integration events, DTOs and the pure rules other modules may consume go here: since
/// BLK-F1-004, the context of a worker on a day (<see cref="ISchedulingQueries"/>), the classification of art. 60 (<see cref="Workdays.WorkdayClassifier"/>), the conversion of a scheduled hour to UTC
/// (<see cref="Workdays.ReferenceTime"/>) and the kinds of day (<see cref="Workdays.DayKind"/>); since BLK-F2-004 part 4j-1,
/// the calendar of an approver (<see cref="Approvers.IApproverCalendar"/>), the only part of these contracts the approval engine of Requests reads (ADR-020 §2). It lets hosts and architecture tests locate the assembly
/// with <c>typeof(SchedulingContracts).Assembly</c>.
/// </summary>
public static class SchedulingContracts;
