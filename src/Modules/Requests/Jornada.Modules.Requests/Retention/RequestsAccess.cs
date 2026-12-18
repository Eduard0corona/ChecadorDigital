using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Requests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>req</c> (BLK-F1-033 parts 33i-1e-2b and 33i-1e-3; 08 §4.10, "Solicitudes": the access
/// "Procede"): every column of the row as it is stored, except what is not the titular's.
/// </summary>
/// <remarks>
/// <para>
/// Never delivered: the tenant and the worker of the titular, which the package names; who decides a step (<c>AssigneeEmployeeId</c>,
/// <c>AssigneeUserId</c>, <c>DelegatedFromEmployeeId</c>), who decided it (<c>DecidedByUserId</c>), where it escalated (<c>EscalatedToEmployeeId</c>,
/// <c>EscalatedToUserId</c>) and who wrote a note (<c>AuthorUserId</c>): another person, their manager, HR or a delegate (RN-200 to RN-203), as the actor of
/// the audit log (part 33i-1e-2a); who created or changed a step (<c>CreatedByUserId</c>, <c>UpdatedByUserId</c>; <see cref="DataCategory.Audit"/>), and of
/// a delegation only when it was someone else (part 33i-1e-3); the version of a step or a delegation (<c>RowVersion</c>); the salt of a note, the secret of
/// its commitment. Of who decides, the kind of the route is delivered (<c>assigneeKind</c>: their direct manager, the manager above, HR of their scope, a
/// user the route names), as the category of the recipient of a notice (part 33i-1d-2a): it says how the request travelled, not who decided it. Of a
/// delegation, the other person is delivered by their id: they are its counterpart (part 33i-1e-3).
/// </para>
/// <para>
/// What is withheld is said by its mark, true only when there was something to withhold: <c>requesterWithheld</c> (someone else asked for the step),
/// <c>assigneeWithheld</c>, <c>decidedByWithheld</c>, <c>changesWithheld</c> and <c>summaryWithheld</c> of a step, <c>textWithheld</c> of a note,
/// <c>createdByWithheld</c> and <c>updatedByWithheld</c> of a delegation, <c>escalatedToWithheld</c> and <c>actorWithheld</c> of an escalation.
/// </para>
/// <para>
/// The card of the inbox (<c>SummaryJson</c>) and the changes of an approval (<c>DecisionPayloadJson</c>) copy values of the subject of the step, which its
/// own store delivers with the evidence of each time (the correction and its counterproposal in <c>time.PunchCorrection</c>, part 33i-1b-2: a proposed time
/// is an <c>UnanchoredEstimate</c>). As JSON they would carry a time without its evidence (RN-007, D50), and the card of a type of subject still to come may
/// carry the free text of someone else, so the step names its subject (<c>subjectModule</c>, <c>subjectType</c>, <c>subjectId</c>) and withholds both (the
/// open question 91 of the note).
/// </para>
/// <para>
/// Each value is the stored one: the instants in UTC to the millisecond, the days as dates, the levels as whole numbers, the ids as ids, the commitment of
/// a note as its lower-case hexadecimal text, the kinds of a delegation as their canonical JSON text. Nothing of it reaches a log.
/// </para>
/// </remarks>
internal static class RequestsAccess
{
    // The notes whose text the norm addresses to the worker who asked for the step: the comment of the decision of the approver (RN-187, RF-INC-006: "con un
    // comentario para que el trabajador sepa a qué atenerse"; 09 F-11: "el trabajador ve el comentario"), as CorrectionResponse in time.PunchNote (part
    // 33i-1b-2). Every other kind written by someone else is withheld until it is decided.
    private static readonly HashSet<string> AnswerKinds = new(StringComparer.Ordinal) { RequestsVocabulary.DecisionComment };

    /// <summary>The titular gives their steps to the other person of a delegation (RN-202, "delegante").</summary>
    internal const string DelegatorRole = "Delegator";

    /// <summary>The titular decides the steps of the other person of a delegation (RN-202, "delegado").</summary>
    internal const string DelegateRole = "Delegate";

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

    /// <summary>
    /// A delegation where the titular delegates or is the delegate (06 ENT-ApprovalDelegation, RN-202), by its id: the role of the titular in it and the id
    /// of the other person, its two days, the kinds it covers (their canonical text), whether it moves the pending steps, whether it is the default one, its
    /// status, and when it was created and changed. Who created or changed it only when it was the titular, as the actor of the audit log (part 33i-1e-2a);
    /// otherwise withheld, each with its mark.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (part 33i-1e-3): the other person is the counterpart of a relation of the titular, as the manager of <c>org.ManagerAssignment</c>
    /// (part 33i-1c-1): who they gave their steps to, or whose steps they decide (RN-202: "por delegación de X"); so their id is delivered, only the id.
    /// </remarks>
    /// <param name="row">The delegation.</param>
    /// <param name="worker">The worker of the titular: its delegator or its delegate.</param>
    /// <param name="users">The users of the titular, which say whether they created or changed it.</param>
    /// <exception cref="ArgumentException">The titular is neither the delegator nor the delegate.</exception>
    /// <exception cref="InvalidOperationException">Its kinds are not their canonical text: the access fails closed (§16 of the note).</exception>
    public static PersonalDataRecord Record(ApprovalDelegationRecord row, EmployeeId worker, IReadOnlyCollection<UserId> users)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(users);
        var delegates = row.DelegatorEmployeeId == worker;
        if (!delegates && row.DelegateEmployeeId != worker)
        {
            throw new ArgumentException("The delegation is not of the titular: they neither delegate nor are its delegate.", nameof(row));
        }

        // The text only SubjectKindsJson.Write gives (BLK-F2-004 part 4b, SUPUESTO 32): any other is a damaged row, which is never delivered as something
        // close to it; the access fails and the export retries and fails as a handler that breaks the contract.
        if (SubjectKindsJson.Read(row.SubjectKindsJson) is null)
        {
            throw new InvalidOperationException(
                "The kinds of a delegation of req.ApprovalDelegation are not their canonical text (SubjectKindsJson, BLK-F2-004 part 4b); nothing is delivered.");
        }

        var createdByTitular = row.CreatedByUserId is { } creator && users.Contains(creator);
        var updatedByTitular = row.UpdatedByUserId is { } updater && users.Contains(updater);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("role", PersonalDataValue.Text(delegates ? DelegatorRole : DelegateRole)),
            ("counterpartEmployeeId", PersonalDataValue.Id((delegates ? row.DelegateEmployeeId : row.DelegatorEmployeeId).Value)),
            ("startDate", Day(row.StartDate)),
            ("endDate", Day(row.EndDate)),
            ("subjectKinds", PersonalDataValue.Text(row.SubjectKindsJson)),
            ("reassignPending", PersonalDataValue.Boolean(row.ReassignPending)),
            ("isDefault", PersonalDataValue.Boolean(row.IsDefault)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("createdByUserId", PersonalDataValue.Id(createdByTitular ? row.CreatedByUserId!.Value.Value : null)),
            ("createdByWithheld", PersonalDataValue.Boolean(!createdByTitular && row.CreatedByUserId is not null)),
            ("updatedAt", Utc(row.UpdatedAtUtc)),
            ("updatedByUserId", PersonalDataValue.Id(updatedByTitular ? row.UpdatedByUserId!.Value.Value : null)),
            ("updatedByWithheld", PersonalDataValue.Boolean(!updatedByTitular && row.UpdatedByUserId is not null))));
    }

    /// <summary>
    /// An escalation of a step of the titular (06 ENT-ApprovalEscalation, RN-203), by its id: the step and which of its escalations it is, when the system
    /// recorded it and the type of its actor. Where it went (<c>EscalatedToEmployeeId</c>, <c>EscalatedToUserId</c>: the manager of a manager, a user)
    /// is withheld, as who decides a step (part 33i-1e-2b), and so would be a user of its actor (<c>ActorUserId</c>, <c>OnBehalfOfUserId</c>), which only
    /// the system ever is (<c>CK_ApprovalEscalation_Actor</c>); each with its mark. With neither id, it went to HR of the scope, a pool (BLK-F2-004
    /// <c>SUPUESTO</c> 28), and nothing is withheld.
    /// </summary>
    /// <param name="row">The escalation.</param>
    public static PersonalDataRecord Record(ApprovalEscalationRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("approvalStepId", PersonalDataValue.Id(row.ApprovalStepId)),
            ("escalationLevel", PersonalDataValue.WholeNumber(row.EscalationLevel)),
            ("escalatedToWithheld", PersonalDataValue.Boolean(row.EscalatedToEmployeeId is not null || row.EscalatedToUserId is not null)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind)),
            ("actorWithheld", PersonalDataValue.Boolean(row.ActorUserId is not null || row.OnBehalfOfUserId is not null))));
    }

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Day(DateOnly day) => PersonalDataValue.Date(LocalDate.FromDateOnly(day));

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);

    private static PersonalDataValue Hex(byte[]? bytes) => PersonalDataValue.Text(bytes is null ? null : Convert.ToHexStringLower(bytes));
}
