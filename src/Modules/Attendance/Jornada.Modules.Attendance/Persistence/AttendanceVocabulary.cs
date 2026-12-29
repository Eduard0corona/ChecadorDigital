using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// The values the columns of text of <c>att</c> admit (06 §3.7), from the enumerations of the contracts the engine already uses, so the checks of the table
/// and the code never drift apart.
/// </summary>
internal static class AttendanceVocabulary
{
    /// <summary>The longest name of an IANA zone that 06 admits (<c>ReferenceTimeZone</c> vc(64)).</summary>
    public const int TimeZoneMaxLength = 64;

    /// <summary>The longest reason of a recalculation (<c>LastRecalcReason</c> and <c>RecalcQueue.Reason</c>, vc(48)).</summary>
    public const int RecalcReasonMaxLength = 48;

    /// <summary><c>DayKind</c>: <c>Workday</c>, <c>NonWorkingDay</c>, <c>RestDay</c> and <c>Holiday</c> (RN-041).</summary>
    public static IReadOnlyList<string> DayKinds { get; } = Enum.GetNames<DayKind>();

    /// <summary><c>WorkMode</c>: <c>OnSite</c>, <c>Remote</c> and <c>Field</c> (RN-140; never hybrid).</summary>
    public static IReadOnlyList<string> WorkModes { get; } = Enum.GetNames<DayMode>();

    /// <summary><c>WorkdayType</c> and <c>ActualWorkdayType</c>: <c>Day</c>, <c>Night</c> and <c>Mixed</c> (RN-045).</summary>
    public static IReadOnlyList<string> WorkdayTypes { get; } = Enum.GetNames<WorkdayType>();

    /// <summary><c>MissingType</c>: the type of the punch that is missing (RN-025).</summary>
    public static IReadOnlyList<string> MissingTypes { get; } = Enum.GetNames<PunchTypeCode>();

    /// <summary>A missing punch that stands.</summary>
    public const string Open = "Open";

    /// <summary>A missing punch that a punch synchronized later supplied (RN-024).</summary>
    public const string ResolvedByPunch = "ResolvedByPunch";

    /// <summary>A missing punch that an accepted correction supplied.</summary>
    public const string ResolvedByCorrection = "ResolvedByCorrection";

    /// <summary><c>Status</c> of a missing punch.</summary>
    public static IReadOnlyList<string> MissingPunchStatuses { get; } = [Open, ResolvedByPunch, ResolvedByCorrection];

    /// <summary>
    /// The length of <c>Status</c>: vc(20), the length of <see cref="ResolvedByCorrection"/>, the longest of its values. 06 ENT-MissingPunch says vc(16),
    /// which does not fit one of the values it lists (<c>SUPUESTO</c> of the note, §4).
    /// </summary>
    public const int MissingPunchStatusMaxLength = 20;

    /// <summary>06 ENT-Timesheet <c>Status</c> vc(16) (<see cref="TimesheetStatus"/>, RN-188; BLK-F1-028 part 28b).</summary>
    public static IReadOnlyList<string> TimesheetStatuses { get; } = Enum.GetNames<TimesheetStatus>();

    /// <summary>06 ENT-TimesheetAcknowledgement <c>Response</c> vc(16) (<see cref="TimesheetResponse"/>).</summary>
    public static IReadOnlyList<string> TimesheetResponses { get; } = Enum.GetNames<TimesheetResponse>();

    /// <summary>06 ENT-TimesheetObjectionCase <c>Status</c> vc(16) (<see cref="TimesheetObjectionCaseStatus"/>).</summary>
    public static IReadOnlyList<string> TimesheetCaseStatuses { get; } = Enum.GetNames<TimesheetObjectionCaseStatus>();

    /// <summary>06 ENT-TimesheetObjectionCase <c>ResolutionCode</c> vc(32) (<see cref="TimesheetCaseResolution"/>).</summary>
    public static IReadOnlyList<string> TimesheetCaseResolutions { get; } = Enum.GetNames<TimesheetCaseResolution>();

    /// <summary>The worker of the summary, who answers it with their user (block <c>[E]</c> of 06 §1.4).</summary>
    public const string UserActor = "User";

    /// <summary>The system, which only writes the <c>NoResponse</c> of a term that ended (D14).</summary>
    public const string SystemActor = "System";

    /// <summary>
    /// The kinds of actor of an answer (block <c>[E]</c>): the worker or the system, the two parts of the rows of <see cref="TimesheetMachine.Transitions"/>
    /// that append an answer. Never a kiosk nor support (<c>SUPUESTO</c> of the note, §2).
    /// </summary>
    public static IReadOnlyList<string> TimesheetActorKinds { get; } = [UserActor, SystemActor];

    /// <summary>The length of <c>Status</c> and <c>Response</c> of the summary and of <c>Status</c> of its case (06: vc(16)).</summary>
    public const int TimesheetStatusMaxLength = 16;

    /// <summary>06 ENT-TimesheetObjectionCase <c>ResolutionCode</c> vc(32).</summary>
    public const int TimesheetResolutionCodeMaxLength = 32;

    /// <summary>The block <c>[E]</c>: <c>ActorKind</c> vc(16).</summary>
    public const int ActorKindMaxLength = 16;

    /// <summary>
    /// 06 ENT-AttendanceEvent <c>SubjectType</c> vc(32): what the event is about. Today only the case of an objection (BLK-F1-028 part 28f-1b-1); the
    /// notices, absences, justifications and overtime of phase 2 add theirs with their blocks (06 §3.7).
    /// </summary>
    public static IReadOnlyList<string> AttendanceSubjectTypes { get; } = [TimesheetObjectionCaseSubject];

    /// <summary>The case of an objection of a weekly summary (06 ENT-TimesheetObjectionCase), the subject of the events of <c>/assign</c> and <c>/resolve</c>.</summary>
    public const string TimesheetObjectionCaseSubject = "TimesheetObjectionCase";

    /// <summary>
    /// 06 ENT-AttendanceEvent <c>EventType</c> vc(32): HR takes or reassigns a case (<see cref="CaseAssigned"/>) or closes it, the event named by how it
    /// closed (<see cref="TimesheetCaseResolution"/>: <c>CorrectionsResolved</c> or <c>NoChangeNeeded</c>), so the append-only event says it by itself
    /// (<c>SUPUESTO</c> of the note, §9).
    /// </summary>
    public static IReadOnlyList<string> AttendanceEventTypes { get; } = [CaseAssigned, .. TimesheetCaseResolutions];

    /// <summary>HR takes a case of objection, or reassigns it (<see cref="TimesheetObjectionCases.Assign"/>).</summary>
    public const string CaseAssigned = "Assigned";

    /// <summary>06 ENT-AttendanceEvent <c>FromStatus</c> and <c>ToStatus</c> vc(24): the statuses of its subjects (today those of a case).</summary>
    public static IReadOnlyList<string> AttendanceEventStatuses { get; } = TimesheetCaseStatuses;

    /// <summary>The kinds of actor of an event (block <c>[E]</c>): today only a person of HR, in their own name (<see cref="TimesheetObjectionCases"/>).</summary>
    public static IReadOnlyList<string> AttendanceEventActorKinds { get; } = [UserActor];

    /// <summary>06 ENT-AttendanceEvent <c>SubjectType</c> and <c>EventType</c> vc(32).</summary>
    public const int AttendanceEventCodeMaxLength = 32;

    /// <summary>06 ENT-AttendanceEvent <c>FromStatus</c> and <c>ToStatus</c> vc(24).</summary>
    public const int AttendanceEventStatusMaxLength = 24;

    /// <summary>The explanation of HR when it closes a case of objection as <c>NoChangeNeeded</c> (<c>PA-028-15</c>, option a).</summary>
    public const string CaseResolutionNote = "CaseResolution";

    /// <summary>
    /// The reason of an operation of a case of objection (06 ENT-TimesheetObjectionCaseOperation <c>ReasonNoteId</c>, ENT-AttendanceNote; BLK-F1-028 part
    /// 28f-2a-2): the text that reaches the port with the operation, delivered to the titular by ARCO (<c>PA-028-47</c>). The kind is a <c>SUPUESTO</c> of
    /// the shape in 06.
    /// </summary>
    public const string OperationReasonNote = "OperationReason";

    /// <summary>06 ENT-AttendanceNote <c>Kind</c> vc(24), as <c>time.PunchNote</c>: what the free text is.</summary>
    public static IReadOnlyList<string> AttendanceNoteKinds { get; } = [CaseResolutionNote, OperationReasonNote];

    /// <summary>06 ENT-AttendanceNote <c>Kind</c> vc(24).</summary>
    public const int AttendanceNoteKindMaxLength = 24;

    /// <summary>06 ENT-AttendanceNote <c>Text</c> nvc(1000), as <c>time.PunchNote</c>.</summary>
    public const int AttendanceNoteMaxLength = 1000;

    /// <summary>06 ENT-TimesheetObjectionCaseOperation <c>Status</c>: admitted, the port did not confirm yet.</summary>
    public const string OperationPending = "Pending";

    /// <summary>06 ENT-TimesheetObjectionCaseOperation <c>Status</c>: the call ended without a definite answer; only a reconciliation settles it.</summary>
    public const string OperationUncertain = "Uncertain";

    /// <summary>06 ENT-TimesheetObjectionCaseOperation <c>Status</c>: the correction exists and its <c>Origin</c> link was recorded.</summary>
    public const string OperationConfirmed = "Confirmed";

    /// <summary>06 ENT-TimesheetObjectionCaseOperation <c>Status</c>: the port refused it by a rule; no link.</summary>
    public const string OperationRejected = "Rejected";

    /// <summary>06 ENT-TimesheetObjectionCaseOperation <c>Status</c> vc(16) (ADR-IMP-014 step 6).</summary>
    public static IReadOnlyList<string> OperationStatuses { get; } = [OperationPending, OperationUncertain, OperationConfirmed, OperationRejected];

    /// <summary>06 ENT-TimesheetObjectionCaseOperation <c>Status</c> vc(16).</summary>
    public const int OperationStatusMaxLength = 16;

    /// <summary>06 ENT-TimesheetObjectionCaseOperation <c>OutcomeCode</c> vc(48): the code of the error of the port, with no check of the catalogue.</summary>
    public const int OperationOutcomeCodeMaxLength = 48;

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>LinkKind</c>: a case of an earlier version of the same worker and week.</summary>
    public const string PriorCaseLink = "PriorCase";

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>LinkKind</c>: a correction, with its <c>Role</c>.</summary>
    public const string CorrectionLink = "Correction";

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>LinkKind</c>: an explicit review for HR of an ambiguous reference (ADR-IMP-014 point 7.5); no effect.</summary>
    public const string ReferenceReviewLink = "ReferenceReview";

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>LinkKind</c> vc(16).</summary>
    public static IReadOnlyList<string> LinkKinds { get; } = [PriorCaseLink, CorrectionLink, ReferenceReviewLink];

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>Role</c>: the one case that originated the correction (its <c>ObjectionCaseId</c>).</summary>
    public const string OriginRole = "Origin";

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>Role</c>: another case of the week that shares the correction.</summary>
    public const string ReferenceRole = "Reference";

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>Role</c> vc(16), only with <see cref="CorrectionLink"/>.</summary>
    public static IReadOnlyList<string> LinkRoles { get; } = [OriginRole, ReferenceRole];

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>Provenance</c> vc(24) (closed catalogue, <c>SUPUESTO</c> of 06): the scan at the opening or the recovery.</summary>
    public const string AutoOnNewVersion = "AutoOnNewVersion";

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>Provenance</c>: the propagation of an <c>Origin</c> confirmed later (<c>PA-028-41</c>).</summary>
    public const string AutoOnOriginConfirmed = "AutoOnOriginConfirmed";

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>Provenance</c> vc(24).</summary>
    public static IReadOnlyList<string> LinkProvenances { get; } = [AutoOnNewVersion, AutoOnOriginConfirmed];

    /// <summary>
    /// 06 ENT-TimesheetObjectionCaseLink <c>ReviewReasonCode</c> vc(32) (closed catalogue of lasting reasons, <c>SUPUESTO</c> of 06; ADR-IMP-014 point 7.5):
    /// the workday is no longer the one its <c>Origin</c> validated, or a reassignment splits it across the dates objected.
    /// </summary>
    public static IReadOnlyList<string> LinkReviewReasons { get; } = ["WorkdayChanged", "ReassignmentSplit"];

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>LinkKind</c> and <c>Role</c> vc(16).</summary>
    public const int LinkCodeMaxLength = 16;

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>Provenance</c> vc(24).</summary>
    public const int LinkProvenanceMaxLength = 24;

    /// <summary>06 ENT-TimesheetObjectionCaseLink <c>ReviewReasonCode</c> vc(32).</summary>
    public const int LinkReviewReasonMaxLength = 32;
}
