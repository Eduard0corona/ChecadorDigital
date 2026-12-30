using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Compliance.Contracts.Retention;
using NodaTime;

namespace Jornada.Modules.Attendance.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>att</c> (BLK-F1-033 part 33i-1d-1; BLK-F1-028 part 28c; 08 §4.10: the access to the record of
/// the workday, its weekly summaries and their objections "Procede", with its folios and hashes): every column of the row as it is stored, except what is
/// not the titular's.
/// </summary>
/// <remarks>
/// <para>
/// Never delivered: who created or changed a row (<c>CreatedByUserId</c>, <c>UpdatedByUserId</c>), who answered a version (<c>ActorUserId</c>,
/// <c>OnBehalfOfUserId</c>, always null), who of HR took a case or made a transition of it (<c>AssignedToUserId</c>, <c>ActorUserId</c> of an event,
/// withheld with their marks) and who wrote a note (<c>AuthorUserId</c>): users,
/// <see cref="DataCategory.Audit"/>, §2 of the note of BLK-F1-033; the tenant and the id of the titular, which the package names; the version of the row
/// (<c>RowVersion</c>). The structure of the tenant around the titular (employer, work site, department, pay period, schedule, agreement) goes by its id
/// only, as in part 33i-1c-1.
/// </para>
/// <para>
/// Each value is the stored one: the days as dates, the instants in UTC to the millisecond, the minutes, versions and sequences as whole numbers, the ids as
/// ids, the hashes and commitments as lower-case hexadecimal, and the JSON as its text: the segments, the split by date and the values of the calculation,
/// which hold only the punches of the titular, by id, with their type, instant and status, and the policies and legal parameters of the tenant
/// (<c>WorkdayRecords</c>); the head of the chain of a version and the dates of an objection. The content of a version goes whole, as the canonical text
/// shown (<see cref="Record(TimesheetRecord)"/>). Nothing of it reaches a log.
/// </para>
/// </remarks>
internal static class AttendanceAccess
{
    // The text of a version is read as UTF-8 that refuses an invalid byte, so the text delivered encodes back to the very bytes hashed.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// A calculated workday of the titular (06 ENT-WorkdayRecord), by its date and its place among the workdays of the date (<c>2027-07-15/1</c>; above 1,
    /// <c>DoubleShift</c>, RN-005): its classification, its expected and actual times, its minutes, its flags (RN-031) and what calculated it (RN-222).
    /// </summary>
    public static PersonalDataRecord Record(WorkdayRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord($"{DateId(row.WorkdayDate)}/{row.Ordinal.ToString(CultureInfo.InvariantCulture)}", Fields(
            ("workdayDate", Day(row.WorkdayDate)),
            ("ordinal", PersonalDataValue.WholeNumber(row.Ordinal)),
            ("employerId", PersonalDataValue.Id(row.EmployerId)),
            ("workSiteId", PersonalDataValue.Id(row.WorkSiteId)),
            ("departmentId", PersonalDataValue.Id(row.DepartmentId)),
            ("payPeriodId", PersonalDataValue.Id(row.PayPeriodId)),
            ("referenceTimeZone", PersonalDataValue.Text(row.ReferenceTimeZone)),
            ("workMode", PersonalDataValue.Text(row.WorkMode)),
            ("dayKind", PersonalDataValue.Text(row.DayKind)),
            ("isHoliday", PersonalDataValue.Boolean(row.IsHoliday)),
            ("isDesignatedToWork", PersonalDataValue.Boolean(row.IsDesignatedToWork)),
            ("workdayType", PersonalDataValue.Text(row.WorkdayType)),
            ("actualWorkdayType", PersonalDataValue.Text(row.ActualWorkdayType)),
            ("scheduleVersionId", PersonalDataValue.Id(row.ScheduleVersionId)),
            ("expectedStart", Utc(row.ExpectedStartUtc)),
            ("expectedEndOrdinary", Utc(row.ExpectedEndOrdinaryUtc)),
            ("firstClockIn", Utc(row.FirstClockInUtc)),
            ("lastClockOut", Utc(row.LastClockOutUtc)),
            ("scheduledMinutes", PersonalDataValue.WholeNumber(row.ScheduledMinutes)),
            ("grossMinutes", PersonalDataValue.WholeNumber(row.GrossMinutes)),
            ("computableBreakMinutes", PersonalDataValue.WholeNumber(row.ComputableBreakMinutes)),
            ("nonComputableBreakMinutes", PersonalDataValue.WholeNumber(row.NonComputableBreakMinutes)),
            ("earlyArrivalExcludedMinutes", PersonalDataValue.WholeNumber(row.EarlyArrivalExcludedMinutes)),
            ("effectiveMinutes", PersonalDataValue.WholeNumber(row.EffectiveMinutes)),
            ("provisionalMinutes", PersonalDataValue.WholeNumber(row.ProvisionalMinutes)),
            ("disputedMinutes", PersonalDataValue.WholeNumber(row.DisputedMinutes)),
            ("lateMinutes", PersonalDataValue.WholeNumber(row.LateMinutes)),
            ("earlyDepartureMinutes", PersonalDataValue.WholeNumber(row.EarlyDepartureMinutes)),
            ("permissionMinutes", PersonalDataValue.WholeNumber(row.PermissionMinutes)),
            ("absenceMinutes", PersonalDataValue.WholeNumber(row.AbsenceMinutes)),
            ("ordinaryMinutes", PersonalDataValue.WholeNumber(row.OrdinaryMinutes)),
            ("excessOverAgreedMinutes", PersonalDataValue.WholeNumber(row.ExcessOverAgreedMinutes)),
            ("excessOverLegalMinutes", PersonalDataValue.WholeNumber(row.ExcessOverLegalMinutes)),
            ("emergencyMinutes", PersonalDataValue.WholeNumber(row.EmergencyMinutes)),
            ("restDayWorkMinutes", PersonalDataValue.WholeNumber(row.RestDayWorkMinutes)),
            ("holidayWorkMinutes", PersonalDataValue.WholeNumber(row.HolidayWorkMinutes)),
            ("isSundayWork", PersonalDataValue.Boolean(row.IsSundayWork)),
            ("isOpen", PersonalDataValue.Boolean(row.IsOpen)),
            ("openUntil", Utc(row.OpenUntilUtc)),
            ("isIncomplete", PersonalDataValue.Boolean(row.IsIncomplete)),
            ("isProvisional", PersonalDataValue.Boolean(row.IsProvisional)),
            ("isCorrected", PersonalDataValue.Boolean(row.IsCorrected)),
            ("isDisputed", PersonalDataValue.Boolean(row.IsDisputed)),
            ("isPostClose", PersonalDataValue.Boolean(row.IsPostClose)),
            ("hasNoAgreement", PersonalDataValue.Boolean(row.HasNoAgreement)),
            ("isExempt", PersonalDataValue.Boolean(row.IsExempt)),
            ("agreementVersionId", PersonalDataValue.Id(row.AgreementVersionId)),
            ("lateArrivalNoticeId", PersonalDataValue.Id(row.LateArrivalNoticeId)),
            ("segments", PersonalDataValue.Text(row.SegmentsJson)),
            ("calendarSplit", PersonalDataValue.Text(row.CalendarSplitJson)),
            ("policyVersions", PersonalDataValue.Text(row.PolicyVersionsJson)),
            ("calculationVersion", PersonalDataValue.WholeNumber(row.CalculationVersion)),
            ("ruleSetVersion", PersonalDataValue.Text(row.RuleSetVersion)),
            ("revision", PersonalDataValue.WholeNumber(row.Revision)),
            ("lastRecalcReason", PersonalDataValue.Text(row.LastRecalcReason)),
            ("calculatedAt", Utc(row.CalculatedAtUtc))));
    }

    /// <summary>
    /// A missing punch of the titular (06 ENT-MissingPunch, RN-025): the date, the type that is missing, when it was detected and escalated, its status and
    /// its occurrence (the key of its escalation notice).
    /// </summary>
    public static PersonalDataRecord Record(MissingPunchRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("workdayDate", Day(row.WorkdayDate)),
            ("missingType", PersonalDataValue.Text(row.MissingType)),
            ("detectedAt", Utc(row.DetectedAtUtc)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("escalatedAt", Utc(row.EscalatedAtUtc)),
            ("occurrenceId", PersonalDataValue.Id(row.OccurrenceId)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>
    /// A version of the weekly summary of the titular (06 ENT-Timesheet; RN-169, NRM-016), by its id: its week and number; the document shown, whole, as the
    /// exact canonical text whose SHA-256 is <c>contentSha256</c> (the hash the titular answers and their chain keeps); the head of their chain when it was
    /// generated; its status, its times and the version that took its place.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (BLK-F1-028 part 28c): the content goes whole, as the UTF-8 text the version hashed, so that the titular can hash it again and compare
    /// it with <c>contentSha256</c> and with the chain: it is the evidence of what they were shown. It names the titular inside (<c>employeeId</c>), as the
    /// document shown did, and nothing of another person (the punches and corrections of the week by id, with their type, time, status and whether the time
    /// is estimated; never who proposed a correction). It is read only if it is the <c>COMPRESS</c> of the bytes of its hash, as
    /// <c>CK_Timesheet_ContentJson</c> keeps it; anything else is never delivered as what was shown.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The content kept is not the compressed UTF-8 of its hash: nothing is delivered (the access fails closed).</exception>
    public static PersonalDataRecord Record(TimesheetRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("weekStart", Day(row.WeekStart)),
            ("version", PersonalDataValue.WholeNumber(row.Version)),
            ("content", PersonalDataValue.Text(ContentShown(row))),
            ("contentSha256", Hex(row.ContentSha256)),
            ("chainHeads", PersonalDataValue.Text(row.ChainHeadsJson)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("generatedAt", Utc(row.GeneratedAtUtc)),
            ("deliveredAt", Utc(row.DeliveredAtUtc)),
            ("responseDueAt", Utc(row.ResponseDueAtUtc)),
            ("supersededById", PersonalDataValue.Id(row.SupersededById)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>
    /// An answer to a version of the summary of the titular (06 ENT-TimesheetAcknowledgement; RN-188), by its id: the version and the hash answered, the
    /// answer with the dates objected, the note of its comment by id, the evidence of the act (device and the commitment of the address), its place in the
    /// chain and who answered by kind: <c>User</c>, the titular, or <c>System</c>, the <c>NoResponse</c> of a term that ended (D14).
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (BLK-F1-028 part 28c): the evidence of the act is the titular's, because only they answer (D14: nobody answers on their behalf;
    /// <c>CK_TimesheetAcknowledgement_Actor</c>), as the evidence of their own acceptance of a correction (BLK-F1-033 part 33i-1b-2). Their user is not
    /// delivered (<c>actorKind</c> says who acted), as in the chain of <c>time</c>; the text of the comment comes with the store of the notes of <c>att</c>.
    /// </remarks>
    public static PersonalDataRecord Record(TimesheetAcknowledgementRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("timesheetId", PersonalDataValue.Id(row.TimesheetId)),
            ("response", PersonalDataValue.Text(row.Response)),
            ("contentSha256", Hex(row.ContentSha256)),
            ("objectedDates", PersonalDataValue.Text(row.ObjectedDatesJson)),
            ("noteId", PersonalDataValue.Id(row.NoteId)),
            ("deviceId", PersonalDataValue.Id(row.DeviceId)),
            ("ipCommitment", Hex(row.IpCommitment)),
            ("ledgerSeq", PersonalDataValue.WholeNumber(row.LedgerSeq)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    /// <summary>
    /// A case that an objection of the titular opened (06 ENT-TimesheetObjectionCase; D29), by its id: the version and the week objected, the dates, its
    /// status and how it closed. Who of HR took it is withheld (<c>assigneeWithheld</c>, true only when someone did).
    /// </summary>
    public static PersonalDataRecord Record(TimesheetObjectionCaseRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("timesheetId", PersonalDataValue.Id(row.TimesheetId)),
            ("weekStart", Day(row.WeekStart)),
            ("objectedDates", PersonalDataValue.Text(row.ObjectedDatesJson)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("assigneeWithheld", PersonalDataValue.Boolean(row.AssignedToUserId is not null)),
            ("resolvedAt", Utc(row.ResolvedAtUtc)),
            ("resolutionCode", PersonalDataValue.Text(row.ResolutionCode)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    // The canonical text a version showed: the gzip of SQL Server's COMPRESS (or of GZipStream) undone, checked against the hash the version names, and read
    // as strict UTF-8. The message of the failure names the store, never the row or its content.
    /// <summary>
    /// A transition of a subject of <c>att</c> about the titular (06 ENT-AttendanceEvent; 03 §10; BLK-F1-028 part 28f-1b-1), by its id: what it is about,
    /// what happened, the statuses before and after, its note by id, when it was recorded and the kind of its actor. Who of HR acted is withheld
    /// (<c>actorWithheld</c>, true when a user is named): another person, <see cref="DataCategory.Audit"/>.
    /// </summary>
    public static PersonalDataRecord Record(AttendanceEventRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("subjectType", PersonalDataValue.Text(row.SubjectType)),
            ("subjectId", PersonalDataValue.Id(row.SubjectId)),
            ("eventType", PersonalDataValue.Text(row.EventType)),
            ("fromStatus", PersonalDataValue.Text(row.FromStatus)),
            ("toStatus", PersonalDataValue.Text(row.ToStatus)),
            ("noteId", PersonalDataValue.Id(row.NoteId)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind)),
            ("actorWithheld", PersonalDataValue.Boolean(row.ActorUserId is not null))));
    }

    /// <summary>
    /// A note about a subject of <c>att</c> of the titular (06 ENT-AttendanceNote; BLK-F1-028 part 28f-1b-1), by its id: its kind, what it is about, its
    /// commitment, its text, when it was written and when the retention suppresses or suppressed it; a suppressed note has no text to deliver. Never its salt
    /// (the secret of its commitment) nor who wrote it.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (part 28f-1b-1): the explanation of a case closed as <c>NoChangeNeeded</c> answers the objection of the titular, so it is addressed to
    /// them, as the justification of HR of a correction that RN-164 notifies to the worker (<c>time.PunchNote</c>, <c>EmployerResolution</c>, BLK-F1-033 part
    /// 33i-1b-2): its text is delivered. So is the reason of an operation of a case (<c>OperationReason</c>, part 28f-2a-2), by the fifth resolution of the
    /// owner of 23-dic-2026 (<c>PA-028-47</c>; D30, as the <c>CorrectionReason</c> of <c>time.PunchNote</c>), whatever the status of its operation, also
    /// <c>Pending</c>, <c>Uncertain</c> or <c>Rejected</c>: the note does not know it, and the status alone never withholds the text. Only a justified
    /// restriction of the access (data of a third party), with its auditable reason, would; none exists today. A kind that is not addressed to the titular
    /// would be withheld, and <c>textWithheld</c> says so; today there is none.
    /// </remarks>
    public static PersonalDataRecord Record(AttendanceNoteRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var delivered = DeliveredNoteKinds.Contains(row.Kind, StringComparer.Ordinal);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("kind", PersonalDataValue.Text(row.Kind)),
            ("subjectId", PersonalDataValue.Id(row.SubjectId)),
            ("commitment", Hex(row.Commitment)),
            ("text", PersonalDataValue.Text(delivered ? row.Text : null)),
            ("textWithheld", PersonalDataValue.Boolean(!delivered && row.Text is not null)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("retainUntil", Utc(row.RetainUntilUtc)),
            ("suppressedAt", Utc(row.SuppressedAtUtc))));
    }

    /// <summary>
    /// An operation of a case of an objection of the titular (06 ENT-TimesheetObjectionCaseOperation; ADR-IMP-014 step 6; BLK-F1-028 part 28f-2a-2), by its
    /// id (the <c>OperationId</c> of the port), as a semantic projection: the case, the note of its reason by id (its text comes with the store of the notes,
    /// <c>PA-028-47</c>, whatever the status), the workday, its status, the correction or the code of the port, when it was settled, and when it was created
    /// and updated. Never the proposal as stored (<c>RequestJson</c>: not yet a versioned schema with an allowlist, review 8200161085), who asked it or changed
    /// it (<see cref="DataCategory.Audit"/>), the hashes of the key and of the body (internal values of the idempotency, a SHA-256 without a key that links
    /// and anonymizes nothing, as <c>time.PunchCorrectionOperationOutcome</c>), nor the end of the propagation of its correction, a technical mark of a job,
    /// as the end of the scan of the case.
    /// </summary>
    public static PersonalDataRecord Record(TimesheetObjectionCaseOperationRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("caseId", PersonalDataValue.Id(row.CaseId)),
            ("reasonNoteId", PersonalDataValue.Id(row.ReasonNoteId)),
            ("workdayDate", Day(row.WorkdayDate)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("correctionId", PersonalDataValue.Id(row.CorrectionId)),
            ("outcomeCode", PersonalDataValue.Text(row.OutcomeCode)),
            ("completedAt", Utc(row.CompletedAtUtc)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>
    /// A link of a case of an objection of the titular (06 ENT-TimesheetObjectionCaseLink; ADR-IMP-014 point 7; part 28f-2a-2), by its id: the case, the kind,
    /// the earlier case, the correction with its role and workday, the operation of an origin, the case of the origin, the provenance and the reason of a
    /// review, when it was recorded and whether a person or the system wrote it. Never who (<see cref="DataCategory.Audit"/>).
    /// </summary>
    public static PersonalDataRecord Record(TimesheetObjectionCaseLinkRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("caseId", PersonalDataValue.Id(row.CaseId)),
            ("linkKind", PersonalDataValue.Text(row.LinkKind)),
            ("priorCaseId", PersonalDataValue.Id(row.PriorCaseId)),
            ("correctionId", PersonalDataValue.Id(row.CorrectionId)),
            ("role", PersonalDataValue.Text(row.Role)),
            ("workdayDate", Day(row.WorkdayDate)),
            ("operationId", PersonalDataValue.Id(row.OperationId)),
            ("sourceCaseId", PersonalDataValue.Id(row.SourceCaseId)),
            ("provenance", PersonalDataValue.Text(row.Provenance)),
            ("reviewReasonCode", PersonalDataValue.Text(row.ReviewReasonCode)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    // The kinds of note whose text is delivered to the titular: the explanation of a close and the reason of an operation (PA-028-47).
    private static readonly string[] DeliveredNoteKinds = [AttendanceVocabulary.CaseResolutionNote, AttendanceVocabulary.OperationReasonNote];

    private static string ContentShown(TimesheetRecord row)
    {
        byte[] shown;
        try
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(new MemoryStream(row.ContentJson, writable: false), CompressionMode.Decompress))
            {
                gzip.CopyTo(output);
            }

            shown = output.ToArray();
        }
        catch (InvalidDataException)
        {
            throw ContentNotShown();
        }

        if (shown.Length == 0 || !SHA256.HashData(shown).AsSpan().SequenceEqual(row.ContentSha256))
        {
            throw ContentNotShown();
        }

        try
        {
            return StrictUtf8.GetString(shown);
        }
        catch (DecoderFallbackException)
        {
            throw ContentNotShown();
        }
    }

    private static InvalidOperationException ContentNotShown() => new(
        "A version of att.Timesheet keeps a content that is not the compressed UTF-8 of the hash it names (CK_Timesheet_ContentJson); the access delivers nothing as what was shown.");

    private static PersonalDataValue Hex(byte[]? bytes) => PersonalDataValue.Text(bytes is null ? null : Convert.ToHexStringLower(bytes));

    private static string DateId(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);

    private static PersonalDataValue Day(DateOnly day) => PersonalDataValue.Date(LocalDate.FromDateOnly(day));

    private static PersonalDataValue Day(DateOnly? day) => PersonalDataValue.Date(day is { } value ? LocalDate.FromDateOnly(value) : null);
}
