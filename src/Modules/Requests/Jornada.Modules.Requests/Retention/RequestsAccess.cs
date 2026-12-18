using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Persistence;
using NodaTime;

namespace Jornada.Modules.Requests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>req</c> (BLK-F1-033 part 33i-1e-2b; 08 §4.10, "Solicitudes": the access "Procede"): every
/// column of the row as it is stored, except what is not the titular's.
/// </summary>
/// <remarks>
/// <para>
/// Never delivered: the tenant and the worker of the titular, which the package names; who decides a step (<c>AssigneeEmployeeId</c>,
/// <c>AssigneeUserId</c>, <c>DelegatedFromEmployeeId</c>), who decided it (<c>DecidedByUserId</c>) and who wrote a note (<c>AuthorUserId</c>): another
/// person, their manager, HR or a delegate (RN-200 to RN-202), as the actor of the audit log (part 33i-1e-2a); who created or changed a row
/// (<c>CreatedByUserId</c>, <c>UpdatedByUserId</c>; <see cref="DataCategory.Audit"/>); the version of a step (<c>RowVersion</c>); the salt of a note, the
/// secret of its commitment. Of who decides, the kind of the route is delivered (<c>assigneeKind</c>: their direct manager, the manager above, HR of their
/// scope, a user the route names), as the category of the recipient of a notice (part 33i-1d-2a): it says how the request travelled, not who decided it.
/// </para>
/// <para>
/// What is withheld is said by its mark, true only when there was something to withhold: <c>requesterWithheld</c> (someone else asked for the step),
/// <c>assigneeWithheld</c>, <c>decidedByWithheld</c>, <c>changesWithheld</c> and <c>summaryWithheld</c> of a step, <c>textWithheld</c> of a note.
/// </para>
/// <para>
/// The card of the inbox (<c>SummaryJson</c>) and the changes of an approval (<c>DecisionPayloadJson</c>) copy values of the subject of the step, which its
/// own store delivers with the evidence of each time (the correction and its counterproposal in <c>time.PunchCorrection</c>, part 33i-1b-2: a proposed time
/// is an <c>UnanchoredEstimate</c>). As JSON they would carry a time without its evidence (RN-007, D50), and the card of a type of subject still to come may
/// carry the free text of someone else, so the step names its subject (<c>subjectModule</c>, <c>subjectType</c>, <c>subjectId</c>) and withholds both (the
/// open question 91 of the note).
/// </para>
/// <para>
/// Each value is the stored one: the instants in UTC to the millisecond, the levels as whole numbers, the ids as ids, the commitment of a note as its
/// lower-case hexadecimal text. Nothing of it reaches a log.
/// </para>
/// </remarks>
internal static class RequestsAccess
{
    // The notes whose text the norm addresses to the worker who asked for the step: the comment of the decision of the approver (RN-187, RF-INC-006: "con un
    // comentario para que el trabajador sepa a qué atenerse"; 09 F-11: "el trabajador ve el comentario"), as CorrectionResponse in time.PunchNote (part
    // 33i-1b-2). Every other kind written by someone else is withheld until it is decided.
    private static readonly HashSet<string> AnswerKinds = new(StringComparer.Ordinal) { RequestsVocabulary.DecisionComment };

    /// <summary>
    /// A step of the approval of a subject of the titular (06 ENT-ApprovalStep), by its id, whatever its status: its subject, who asked for it when it was
    /// the titular, its level, the kind of who decides it, its status and when it is due, how many times it escalated, when it was decided, the note of its
    /// comment and when it was created and changed. Who asked, when it was someone else, who decides and who decided it, its card and its changes are
    /// withheld, each with its mark.
    /// </summary>
    /// <param name="row">The step.</param>
    /// <param name="requestedByTitular">Whether a user of the titular asked for it.</param>
    public static PersonalDataRecord Record(ApprovalStep row, bool requestedByTitular)
    {
        ArgumentNullException.ThrowIfNull(row);
        var assigned = row.AssigneeEmployeeId is not null || row.AssigneeUserId is not null || row.DelegatedFromEmployeeId is not null;
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("subjectModule", PersonalDataValue.Text(row.SubjectModule)),
            ("subjectType", PersonalDataValue.Text(row.SubjectType)),
            ("subjectId", PersonalDataValue.Id(row.SubjectId)),
            ("requesterUserId", PersonalDataValue.Id(requestedByTitular ? row.RequesterUserId.Value : null)),
            ("requesterWithheld", PersonalDataValue.Boolean(!requestedByTitular)),
            ("level", PersonalDataValue.WholeNumber(row.Level)),
            ("assigneeKind", PersonalDataValue.Text(row.AssigneeKind)),
            ("assigneeWithheld", PersonalDataValue.Boolean(assigned)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("dueAt", Utc(row.DueAtUtc)),
            ("escalationLevel", PersonalDataValue.WholeNumber(row.EscalationLevel)),
            ("decidedAt", Utc(row.DecidedAtUtc)),
            ("decidedByWithheld", PersonalDataValue.Boolean(row.DecidedByUserId is not null)),
            ("changesWithheld", PersonalDataValue.Boolean(row.DecisionPayloadJson is not null)),
            ("summaryWithheld", PersonalDataValue.Boolean(!string.IsNullOrEmpty(row.SummaryJson))),
            ("noteId", PersonalDataValue.Id(row.NoteId)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>
    /// A note about a step of the titular (06 ENT-RequestNote, "como <c>time.PunchNote</c>"), by its id: its kind, the step it is about, its commitment, its
    /// text when the titular wrote it or when it answers a step the titular asked for (<see cref="AnswerKinds"/>), when it was written and when the retention
    /// suppresses or suppressed it. Any other text is withheld, and <c>textWithheld</c> says so (true only when there is a text); a suppressed note has no
    /// text to deliver. Never its salt, nor who wrote it.
    /// </summary>
    /// <param name="row">The note.</param>
    /// <param name="writtenByTitular">Whether a user of the titular wrote it.</param>
    /// <param name="answersTitular">Whether it is about a step a user of the titular asked for.</param>
    public static PersonalDataRecord Record(RequestNote row, bool writtenByTitular, bool answersTitular)
    {
        ArgumentNullException.ThrowIfNull(row);
        var delivered = writtenByTitular || (answersTitular && AnswerKinds.Contains(row.Kind));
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

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);

    private static PersonalDataValue Hex(byte[]? bytes) => PersonalDataValue.Text(bytes is null ? null : Convert.ToHexStringLower(bytes));
}
