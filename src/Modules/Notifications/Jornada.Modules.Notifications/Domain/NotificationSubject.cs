using Jornada.Modules.Notifications.Domain.Templating;

namespace Jornada.Modules.Notifications.Domain;

/// <summary>
/// What a notification is about (06 ENT-Notification <c>SubjectType</c>): the entity of 06 whose id the integration event of its notifiable event carries
/// (<c>SubjectId</c>). The name is what is stored: never rename a member.
/// </summary>
internal enum NotificationSubjectType
{
    /// <summary>06 ENT-PunchCorrection: the <c>CorrectionId</c> of <c>CorrectionProposedV1</c>, <c>CorrectionReminderDueV1</c>, <c>CorrectionRespondedV1</c> and <c>CorrectionResolvedV1</c>.</summary>
    PunchCorrection,

    /// <summary>06 ENT-Punch: the <c>PunchId</c> of <c>PunchStatusChangedV1</c>.</summary>
    Punch,

    /// <summary>06 ENT-MissingPunch: the <c>Id</c> of <c>MissingPunchDetectedV1</c>.</summary>
    MissingPunch,

    /// <summary>06 ENT-TimeRecordingAgreementVersion: the <c>AgreementVersionId</c> of <c>AgreementVersionPublishedV1</c>.</summary>
    TimeRecordingAgreementVersion,

    /// <summary>06 ENT-ExportJob: the <c>ExportId</c> of <c>ExportCompletedV1</c>.</summary>
    ExportJob,

    /// <summary>
    /// An occurrence of a missing punch (06 ENT-MissingPunch <c>OccurrenceId</c>, ENT-MissingPunchEscalationNotice): the <c>OccurrenceId</c> of
    /// <c>MissingPunchEscalatedV1</c>, which a move of the row keeps (BLK-F1-021 part 21g-1).
    /// </summary>
    MissingPunchOccurrence,

    /// <summary>06 ENT-Timesheet: the <c>TimesheetId</c> of <c>TimesheetIssuedV1</c>, one version of the weekly summary (BLK-F1-028 part 28h-1).</summary>
    Timesheet,

    /// <summary>06 ENT-TimesheetObjectionCase: the <c>ObjectionCaseId</c> of <c>TimesheetObjectionCaseOpenedV1</c> (BLK-F1-028 part 28h-1).</summary>
    TimesheetObjectionCase,
}

/// <summary>The subject of each notifiable event (BLK-F1-021 part 21b): a notification of an event is always about the same kind of thing.</summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 21b): <c>SubjectType</c> and <c>SubjectId</c> are not null, as in 06 (no <c>?</c>): every event of F1 carries the id of what it is
/// about. An event about nothing in particular (a notice to a whole tenant) would make them nullable, an additive change.
/// </remarks>
internal static class NotificationSubjects
{
    /// <summary>The subject of a notification of <paramref name="code"/>.</summary>
    /// <param name="code">The event.</param>
    /// <exception cref="ArgumentOutOfRangeException">The code is not a member of <see cref="NotificationEventCode"/>.</exception>
    public static NotificationSubjectType Of(NotificationEventCode code) => code switch
    {
        NotificationEventCode.CorrectionProposed
            or NotificationEventCode.CorrectionReminder
            or NotificationEventCode.CorrectionResponded
            or NotificationEventCode.CorrectionEmployerResolved => NotificationSubjectType.PunchCorrection,
        NotificationEventCode.PunchReviewed or NotificationEventCode.PunchInvalidated => NotificationSubjectType.Punch,
        NotificationEventCode.MissingPunchDetected => NotificationSubjectType.MissingPunch,
        NotificationEventCode.MissingPunchEscalated => NotificationSubjectType.MissingPunchOccurrence,
        NotificationEventCode.AgreementPending => NotificationSubjectType.TimeRecordingAgreementVersion,
        NotificationEventCode.ExportReady => NotificationSubjectType.ExportJob,
        NotificationEventCode.TimesheetReady => NotificationSubjectType.Timesheet,
        NotificationEventCode.TimesheetObjectionCaseOpened => NotificationSubjectType.TimesheetObjectionCase,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Unknown event code."),
    };
}
