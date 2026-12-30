using System.Text.Json;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Domain.Requests;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Requests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>req</c> (BLK-F1-033 parts 33i-1e-2b, 33i-1e-3 and 33i-1e-4; 08 §4.10, "Solicitudes": the access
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
/// Of a request and its events (part 33i-1e-4), never delivered: the tenant and the worker, which the package names; who filed it, who created or changed
/// it, who acted in an event and on whose behalf, when it was not a user of the titular (a manager or HR who filed it for them, an approver), as of a
/// delegation (part 33i-1e-3); the manager whose delegate decided (<c>DelegatedFromEmployeeId</c>), never the titular (RN-201); its frozen route
/// (<c>RouteSnapshotJson</c>), which names who decides each level, and what an event carries (<c>PayloadJson</c>), whose shape is of the subtypes still to
/// come; the key of the client of someone else who filed it (<c>ClientRequestId</c>), part of their act; its version (<c>RowVersion</c>).
/// </para>
/// <para>
/// What is withheld is said by its mark, true only when there was something to withhold: <c>requesterWithheld</c> (someone else asked for the step),
/// <c>assigneeWithheld</c>, <c>decidedByWithheld</c>, <c>changesWithheld</c> and <c>summaryWithheld</c> of a step, <c>textWithheld</c> of a note,
/// <c>createdByWithheld</c> and <c>updatedByWithheld</c> of a delegation, <c>escalatedToWithheld</c> and <c>actorWithheld</c> of an escalation;
/// <c>requesterWithheld</c>, <c>routeWithheld</c>, <c>createdByWithheld</c> and <c>updatedByWithheld</c> of a request; <c>delegatedFromWithheld</c>,
/// <c>payloadWithheld</c> (false for a revocation that carries only the code of its reason, which <c>reasonCode</c> delivers), <c>actorWithheld</c> and
/// <c>onBehalfOfWithheld</c> of an event.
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
    /// comment, the instance and the revision of its frozen route (BLK-F2-004 part 4i-1; null in a step of 19h) and when it was created and changed. Who
    /// asked, when it was someone else, who decides and who decided it, its card and its changes are withheld, each with its mark.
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
            ("flowInstanceId", PersonalDataValue.Id(row.FlowInstanceId)),
            ("routeRevision", row.RouteRevision is { } revision ? PersonalDataValue.WholeNumber(revision) : PersonalDataValue.Null),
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

    /// <summary>
    /// A frozen route of a subject of the titular (06 ENT-ApprovalRouteSnapshot; BLK-F2-004 part 4i-1), by its id: its subject, its instance, its kind, the
    /// version of the route it came from, its revision and cause with the date of the cause, when the system recorded it and the type of its actor. The route
    /// itself names who decides each level (RN-200), so it is withheld whole, as the route of a request is; the steps of its subject say how it travelled.
    /// The message of the cause is a technical id of another module, withheld with its mark.
    /// </summary>
    /// <param name="row">The frozen route.</param>
    public static PersonalDataRecord Record(ApprovalRouteSnapshotRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("subjectModule", PersonalDataValue.Text(row.SubjectModule)),
            ("subjectType", PersonalDataValue.Text(row.SubjectType)),
            ("subjectId", PersonalDataValue.Id(row.SubjectId)),
            ("flowInstanceId", PersonalDataValue.Id(row.FlowInstanceId)),
            ("subjectKind", PersonalDataValue.Text(row.SubjectKind)),
            ("approvalRouteId", PersonalDataValue.Id(row.ApprovalRouteId)),
            ("routeVersion", row.RouteVersion is { } version ? PersonalDataValue.WholeNumber(version) : PersonalDataValue.Null),
            ("revision", PersonalDataValue.WholeNumber(row.Revision)),
            ("cause", PersonalDataValue.Text(row.Cause)),
            ("causeEffectiveDate", PersonalDataValue.Date(row.CauseEffectiveDate is { } date ? LocalDate.FromDateOnly(date) : null)),
            ("causeMessageWithheld", PersonalDataValue.Boolean(row.CauseMessageId is not null)),
            ("routeWithheld", PersonalDataValue.Boolean(true)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind)),
            ("actorWithheld", PersonalDataValue.Boolean(row.ActorUserId is not null || row.OnBehalfOfUserId is not null))));
    }

    /// <summary>
    /// A request of the titular (06 ENT-Request, RN-182..186), its beneficiary (<c>EmployeeId</c>), by its id, whatever its status: its type, where it came
    /// from, who filed it and the key of their client when it was the titular, its status, its two days, when it was submitted, resolved and when it
    /// expires, the level that is open, whether it had a route, its reason, the note of its text, and when it was created and changed, with who did it
    /// when it was the titular. Who filed, created or changed it when it was someone else, and its route, are withheld, each with its mark.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (part 33i-1e-4): the frozen route names who decides each level (RN-200), and its shape is of part 4i of BLK-F2-004
    /// (<c>PA-F2-004-2</c>), so it is withheld whole; the steps of its subject say how it travelled, each with its level and the kind of who decides it
    /// (<see cref="Record(ApprovalStep, bool)"/>). <c>routeWithheld</c> is true when there was a route: anything but the empty array a request without one
    /// keeps (BLK-F2-004 <c>SUPUESTO</c> 70). A route that does not read as JSON cannot say so, and the access fails closed.
    /// </remarks>
    /// <param name="row">The request.</param>
    /// <param name="users">The users of the titular, which say whether they filed, created or changed it.</param>
    /// <exception cref="InvalidOperationException">Its route does not read as JSON: the access fails closed (§16 of the note).</exception>
    public static PersonalDataRecord Record(RequestRecord row, IReadOnlyCollection<UserId> users)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(users);
        var route = Json(row.RouteSnapshotJson) ?? throw new InvalidOperationException(
            "The route of a request of req.Request does not read as JSON (RouteSnapshotJson, BLK-F2-004 part 4e-1); nothing is delivered.");
        var filedByTitular = users.Contains(row.RequesterUserId);
        var createdByTitular = row.CreatedByUserId is { } creator && users.Contains(creator);
        var updatedByTitular = row.UpdatedByUserId is { } updater && users.Contains(updater);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("requestType", PersonalDataValue.Text(row.RequestType)),
            ("origin", PersonalDataValue.Text(row.Origin)),
            ("requesterUserId", PersonalDataValue.Id(filedByTitular ? row.RequesterUserId.Value : null)),
            ("requesterWithheld", PersonalDataValue.Boolean(!filedByTitular)),
            ("clientRequestId", PersonalDataValue.Id(filedByTitular ? row.ClientRequestId : null)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("effectiveFrom", Day(row.EffectiveFrom)),
            ("effectiveTo", Day(row.EffectiveTo)),
            ("submittedAt", Utc(row.SubmittedAtUtc)),
            ("resolvedAt", Utc(row.ResolvedAtUtc)),
            ("expiresAt", Utc(row.ExpiresAtUtc)),
            ("currentLevel", PersonalDataValue.WholeNumber(row.CurrentLevel)),
            ("routeWithheld", PersonalDataValue.Boolean(route.ValueKind != JsonValueKind.Array || route.GetArrayLength() > 0)),
            ("reasonCode", PersonalDataValue.Text(row.ReasonCode)),
            ("noteId", PersonalDataValue.Id(row.NoteId)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("createdByUserId", PersonalDataValue.Id(createdByTitular ? row.CreatedByUserId!.Value.Value : null)),
            ("createdByWithheld", PersonalDataValue.Boolean(!createdByTitular && row.CreatedByUserId is not null)),
            ("updatedAt", Utc(row.UpdatedAtUtc)),
            ("updatedByUserId", PersonalDataValue.Id(updatedByTitular ? row.UpdatedByUserId!.Value.Value : null)),
            ("updatedByWithheld", PersonalDataValue.Boolean(!updatedByTitular && row.UpdatedByUserId is not null))));
    }

    /// <summary>
    /// An event of a request of the titular (06 ENT-RequestEvent; 03 §10), by its id: its request, what happened, its two statuses, the level an approver
    /// decided, the note of its comment, when it was recorded, the kind of its actor, whether the titular acted, and the user who acted and the one acted
    /// on behalf of when they are users of the titular, and the code of the reason of a revocation. Any other user, the manager whose delegate decided and
    /// any other thing the act carries are withheld, each with its mark.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>SUPUESTO</c> (part 33i-1e-4): what an act carries (<c>PayloadJson</c>; 06: "p. ej. hora autorizada distinta") is of its subtype (BLK-F2-005 and
    /// next), which may carry a time without its evidence (RN-007, D50) or the dates an approver proposed; so it is withheld, as the changes of a step
    /// (part 33i-1e-2b), and only read to know it is JSON: one that does not read fails closed.
    /// </para>
    /// <para>
    /// <c>SUPUESTO</c> 88 of the note of BLK-F2-004 (part 4e-2b): the reason of a revocation is the titular's to know (why their permission was taken
    /// away), and a code of a closed catalog, never free text; so a <c>Revoked</c> event whose payload is exactly <c>{"reasonCode":"…"}</c> of the
    /// catalog delivers it (<c>reasonCode</c>) and withholds nothing. Any other payload stays withheld with its mark.
    /// </para>
    /// </remarks>
    /// <param name="row">The event, of a request whose beneficiary is the titular.</param>
    /// <param name="users">The users of the titular, which say whether they acted or were acted on behalf of.</param>
    /// <exception cref="InvalidOperationException">What it carries does not read as JSON: the access fails closed (§16 of the note).</exception>
    public static PersonalDataRecord Record(RequestEventRecord row, IReadOnlyCollection<UserId> users)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(users);
        var payload = row.PayloadJson is { } text
            ? Json(text) ?? throw new InvalidOperationException(
                "What an event of req.RequestEvent carries does not read as JSON (PayloadJson, BLK-F2-004 part 4e-1); nothing is delivered.")
            : (JsonElement?)null;
        var reasonCode = RequestRevocationReasons.Of(row.EventType, payload);

        var titularActed = row.ActorUserId is { } actor && users.Contains(actor);
        var onBehalfOfTitular = row.OnBehalfOfUserId is { } principal && users.Contains(principal);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("requestId", PersonalDataValue.Id(row.RequestId)),
            ("eventType", PersonalDataValue.Text(row.EventType)),
            ("fromStatus", PersonalDataValue.Text(row.FromStatus)),
            ("toStatus", PersonalDataValue.Text(row.ToStatus)),
            ("level", row.Level is { } level ? PersonalDataValue.WholeNumber(level) : PersonalDataValue.Null),
            ("delegatedFromWithheld", PersonalDataValue.Boolean(row.DelegatedFromEmployeeId is not null)),
            ("payloadWithheld", PersonalDataValue.Boolean(row.PayloadJson is not null && reasonCode is null)),
            ("reasonCode", PersonalDataValue.Text(reasonCode)),
            ("noteId", PersonalDataValue.Id(row.NoteId)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind)),
            ("titularActed", PersonalDataValue.Boolean(titularActed)),
            ("actorUserId", PersonalDataValue.Id(titularActed ? row.ActorUserId!.Value.Value : null)),
            ("actorWithheld", PersonalDataValue.Boolean(!titularActed && row.ActorUserId is not null)),
            ("onBehalfOfUserId", PersonalDataValue.Id(onBehalfOfTitular ? row.OnBehalfOfUserId!.Value.Value : null)),
            ("onBehalfOfWithheld", PersonalDataValue.Boolean(!onBehalfOfTitular && row.OnBehalfOfUserId is not null))));
    }

    // A column of JSON as it is read before saying anything of it: one value, no comments, no trailing commas, no property twice in an object; null when
    // it does not read so (a damaged row, never delivered as something close to it).
    private static JsonElement? Json(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = false });
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Day(DateOnly day) => PersonalDataValue.Date(LocalDate.FromDateOnly(day));

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);

    private static PersonalDataValue Hex(byte[]? bytes) => PersonalDataValue.Text(bytes is null ? null : Convert.ToHexStringLower(bytes));
}
