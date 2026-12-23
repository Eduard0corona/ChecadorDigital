using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>
/// The body of <c>POST /timesheet-objection-cases/{caseId}/resolve</c> (07 API-Timesheets: "con <c>resolutionCode = NoChangeNeeded</c> y explicación").
/// </summary>
/// <param name="ResolutionCode"><c>CorrectionsResolved</c> or <c>NoChangeNeeded</c> (06 <c>ResolutionCode</c>).</param>
/// <param name="Explanation">Why nothing is corrected: required with <c>NoChangeNeeded</c>, at most 1,000 characters; never sent with the other code.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ObjectionCaseResolutionRequest(string? ResolutionCode, string? Explanation);

/// <summary>What a transition of a case wrote (07 gives no body: <c>SUPUESTO</c> of the note, §10).</summary>
/// <param name="ObjectionCaseId">The case.</param>
/// <param name="EventId">Its row of <c>att.AttendanceEvent</c>.</param>
/// <param name="FromStatus">The status it had.</param>
/// <param name="Status">The status it has now: <c>InProgress</c> or <c>Resolved</c>.</param>
/// <param name="RecordedAt">When, by the trusted clock of the server (RFC 3339 UTC with milliseconds).</param>
/// <param name="ResolutionCode">How it closed; null for an assignment.</param>
internal sealed record ObjectionCaseTransition(Guid ObjectionCaseId, Guid EventId, string FromStatus, string Status, string RecordedAt, string? ResolutionCode);

/// <summary>HR takes a case of objection, or takes it over from another person of HR (07 <c>/assign</c>; RN-188).</summary>
/// <param name="Person">The authenticated person: the case is assigned to them.</param>
/// <param name="Scope">Their scope for <c>Timesheet.Manage</c>.</param>
/// <param name="ObjectionCaseId">The case.</param>
internal sealed record AssignObjectionCaseCommand(UserId Person, EmployeeScope Scope, Guid ObjectionCaseId) : ICommand<ObjectionCaseTransition>;

/// <summary>HR closes a case of objection (07 <c>/resolve</c>; RN-188, D29).</summary>
/// <param name="Person">The authenticated person.</param>
/// <param name="Scope">Their scope for <c>Timesheet.Manage</c>.</param>
/// <param name="ObjectionCaseId">The case.</param>
/// <param name="ResolutionCode">The code, as it came in the body.</param>
/// <param name="Explanation">The explanation, as it came in the body.</param>
internal sealed record ResolveObjectionCaseCommand(UserId Person, EmployeeScope Scope, Guid ObjectionCaseId, string? ResolutionCode, string? Explanation)
    : ICommand<ObjectionCaseTransition>;

/// <summary>The shape of a close: a known code, and the explanation only with <c>NoChangeNeeded</c>; never the text in the messages.</summary>
internal sealed class ResolveObjectionCaseValidator : IValidator<ResolveObjectionCaseCommand>
{
    public IReadOnlyList<Error> Validate(ResolveObjectionCaseCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!Enum.TryParse<TimesheetCaseResolution>(instance.ResolutionCode, ignoreCase: false, out var code)
            || !string.Equals(code.ToString(), instance.ResolutionCode, StringComparison.Ordinal))
        {
            return [TimesheetAnswers.Invalid(ObjectionCaseTransitions.CodeField, "El código debe ser CorrectionsResolved o NoChangeNeeded.")];
        }

        var text = instance.Explanation;
        return code switch
        {
            TimesheetCaseResolution.CorrectionsResolved when text is not null =>
                [TimesheetAnswers.Invalid(ObjectionCaseTransitions.ExplanationField, "La explicación va solo con NoChangeNeeded.")],
            TimesheetCaseResolution.NoChangeNeeded when string.IsNullOrWhiteSpace(text) => [ObjectionCaseTransitions.ExplanationMissing()],
            TimesheetCaseResolution.NoChangeNeeded when text!.Length > AttendanceVocabulary.AttendanceNoteMaxLength =>
                [TimesheetAnswers.Invalid(ObjectionCaseTransitions.ExplanationField, "La explicación tiene más de 1,000 caracteres.")],
            TimesheetCaseResolution.NoChangeNeeded when !ObjectionCaseTransitions.IsWellFormed(text) =>
                [TimesheetAnswers.Invalid(ObjectionCaseTransitions.ExplanationField, "La explicación tiene caracteres que no son válidos.")],
            _ => [],
        };
    }
}

/// <summary>The assignment of a case: one event <c>Assigned</c>, the case <c>InProgress</c> with the person who took it, together or nothing.</summary>
internal sealed class AssignObjectionCaseHandler(ObjectionCaseTransitions transitions) : ICommandHandler<AssignObjectionCaseCommand, ObjectionCaseTransition>
{
    public Task<Result<ObjectionCaseTransition>> Handle(AssignObjectionCaseCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return transitions.ApplyAsync(command.Person, command.Scope, command.ObjectionCaseId, resolution: null, explanation: null, cancellationToken);
    }
}

/// <summary>The close of a case: one event named by its code, with <c>NoChangeNeeded</c> its note, and the case <c>Resolved</c>, together or nothing.</summary>
internal sealed class ResolveObjectionCaseHandler(ObjectionCaseTransitions transitions) : ICommandHandler<ResolveObjectionCaseCommand, ObjectionCaseTransition>
{
    public Task<Result<ObjectionCaseTransition>> Handle(ResolveObjectionCaseCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var code = Enum.Parse<TimesheetCaseResolution>(command.ResolutionCode ?? throw new InvalidOperationException("The validator admitted a close without its code."));
        return transitions.ApplyAsync(command.Person, command.Scope, command.ObjectionCaseId, code, command.Explanation, cancellationToken);
    }
}

/// <summary>
/// The transitions HR makes on a case of objection (RN-188, D29; BLK-F1-028 part 28f-1b-2), in the transaction of the command, decided only by
/// <see cref="TimesheetObjectionCases"/>: each writes one row of <c>att.AttendanceEvent</c> with the person, the trusted time and the statuses (03 §10,
/// <c>PA-028-40</c>), and a close as <c>NoChangeNeeded</c> its explanation in <c>att.AttendanceNote</c> (<c>PA-028-15</c>, option a).
/// </summary>
/// <remarks>
/// <para>
/// A case of a worker out of the scope today, out of it on every date of the week of the case (D63 DD-1, <see cref="TimesheetWeekReach"/>), of another
/// tenant or that does not exist is the same 404 (07 §2.3). Then it takes the lock of the week of the worker (<see cref="TimesheetLocks.Week"/>), so two
/// transitions of the case take turns, reads the case again, tracked, and decides with what the one before wrote; the <c>RowVersion</c> of the case backs
/// the lock. HR who is the worker who objected is 403 <c>ConflictOfInterest</c>; a transition the machine does not allow is 409
/// <c>InvalidStateTransition</c> (07 §1.3).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> <c>/assign</c> assigns the case to whoever calls it: HR takes it, or takes it over (another <c>Assigned</c>); 07 has no body for it and
/// the machine checks who acts, not someone else. Any person of HR in reach closes it, not only who took it: the event says who did.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (<c>PA-028-10</c>, <c>PA-028-55</c>): 07 and RN-188 close as <c>CorrectionsResolved</c> only over linked corrections, and the link is part
/// 28f-2 (<c>POST /corrections</c> still refuses <c>objectionCaseId</c>, and no writer sets <c>ObjectionCaseId</c>). So no case has linked corrections today,
/// the machine is asked with none, and <c>CorrectionsResolved</c> is 409 until that part reads them here.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> no integration event (07 §5.2 lists none for these transitions) and no entry in the chain (06 §5.3 lists none): the append-only event
/// is the evidence. Each transition is also an entry of the audit log (RF-ADM-017: "resoluciones"), <c>ObjectionCaseAssigned</c> or
/// <c>ObjectionCaseResolved</c> with its status and code, as the resolution of a correction (<c>PA-028-53</c>). The explanation never reaches a log nor the
/// audit log: it is free text, which goes to the note (06 ENT-AuditEntry).
/// </para>
/// </remarks>
internal sealed class ObjectionCaseTransitions(
    AttendanceDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    IReportStructure structure,
    IAuditTrail audit,
    IClock clock)
{
    /// <summary>The action of 06 ENT-AuditEntry when HR takes a case.</summary>
    public const string AssignedAction = "ObjectionCaseAssigned";

    /// <summary>The action of 06 ENT-AuditEntry when HR closes a case.</summary>
    public const string ResolvedAction = "ObjectionCaseResolved";

    /// <summary>The entity of 06 ENT-AuditEntry of both.</summary>
    public const string AuditedEntity = "TimesheetObjectionCase";

    /// <summary>The name of the code in the body.</summary>
    public const string CodeField = "resolutionCode";

    /// <summary>The name of the explanation in the body.</summary>
    public const string ExplanationField = "explanation";

    /// <summary>07 §1.3: HR who acts is the worker who objected.</summary>
    public const string ConflictOfInterest = "ConflictOfInterest";

    /// <summary>The length of the salt of the commitment of a note (06: b32).</summary>
    private const int SaltLength = 32;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary><c>NoChangeNeeded</c> without its explanation (07: "con explicación"; <c>PA-028-15</c>).</summary>
    public static Error ExplanationMissing() =>
        TimesheetAnswers.Invalid(ExplanationField, "Explica por qué el registro no necesita cambios: es obligatorio para cerrar sin correcciones.");

    /// <summary>Whether the text has a UTF-8 form (no lone surrogate), so its commitment proves it.</summary>
    public static bool IsWellFormed(string text)
    {
        try
        {
            _ = StrictUtf8.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>Takes the case when <paramref name="resolution"/> is null, closes it with that code otherwise.</summary>
    public async Task<Result<ObjectionCaseTransition>> ApplyAsync(
        UserId person, EmployeeScope scope, Guid caseId, TimesheetCaseResolution? resolution, string? explanation, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A case is of one tenant: the command runs with its tenant in scope.");
        var found = await context.ObjectionCases.AsNoTracking()
            .Where(row => row.Id == caseId)
            .Select(static row => new { row.EmployeeId, row.WeekStart })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (found is null
            || !await scope.IncludesAsync(found.EmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false)
            || !await (await TimesheetWeekReach.OfAsync(scope, scopeFilter, structure, organization, cancellationToken).ConfigureAwait(false))
                .ReachesAsync(found.EmployeeId, found.WeekStart, cancellationToken)
                .ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay un caso de objeción con ese id a tu alcance.");
        }

        var actors = TimesheetCaseActors.Hr
            | (await members.GetEmployeeAsync(person, cancellationToken).ConfigureAwait(false) == found.EmployeeId
                ? TimesheetCaseActors.AffectedEmployee
                : TimesheetCaseActors.None);
        if (!await TimesheetLocks.AcquireAsync(context, TimesheetLocks.Week(tenant, found.EmployeeId, LocalDate.FromDateOnly(found.WeekStart)), cancellationToken)
                .ConfigureAwait(false))
        {
            return Error.Conflict(TimesheetAnswers.Busy, "Otro cambio del resumen o del caso de esa semana estaba en curso. Inténtalo de nuevo.");
        }

        var objection = await context.ObjectionCases.SingleAsync(row => row.Id == caseId, cancellationToken).ConfigureAwait(false);
        var from = Enum.Parse<TimesheetObjectionCaseStatus>(objection.Status);
        var verdict = resolution is { } code
            ? TimesheetObjectionCases.Resolve(from, actors, code, [], explained: !string.IsNullOrWhiteSpace(explanation))
            : TimesheetObjectionCases.Assign(from, actors);
        if (verdict != TimesheetCaseVerdict.Allowed)
        {
            return Refused(verdict);
        }

        var now = clock.GetCurrentInstant();
        var recordedAt = WorkdayRecords.Utc(now);
        var to = resolution is null ? TimesheetObjectionCaseStatus.InProgress : TimesheetObjectionCaseStatus.Resolved;
        var transition = new AttendanceEventRecord
        {
            Id = Guid.CreateVersion7(now.ToDateTimeOffset()),
            SubjectType = AttendanceVocabulary.TimesheetObjectionCaseSubject,
            SubjectId = objection.Id,
            EmployeeId = objection.EmployeeId,
            EventType = resolution?.ToString() ?? AttendanceVocabulary.CaseAssigned,
            FromStatus = from.ToString(),
            ToStatus = to.ToString(),
            RecordedAtUtc = recordedAt,
            ActorUserId = person,
            ActorKind = AttendanceVocabulary.UserActor,
            OnBehalfOfUserId = null,
        };
        if (resolution == TimesheetCaseResolution.NoChangeNeeded)
        {
            var text = explanation ?? throw new InvalidOperationException("The machine allowed NoChangeNeeded without its explanation.");
            var salt = RandomNumberGenerator.GetBytes(SaltLength);
            var note = new AttendanceNoteRecord
            {
                Id = Guid.CreateVersion7(now.ToDateTimeOffset()),
                EmployeeId = objection.EmployeeId,
                Kind = AttendanceVocabulary.CaseResolutionNote,
                SubjectId = objection.Id,
                Text = text,
                Salt = salt,
                Commitment = HMACSHA256.HashData(salt, StrictUtf8.GetBytes(text)),
                AuthorUserId = person,
                CreatedAtUtc = recordedAt,

                // SUPUESTO (PA-028-51): R-LAB, as every other note (time.PunchNote, req.RequestNote): null until the end of the relation fixes it.
                RetainUntilUtc = null,
            };
            context.AttendanceNotes.Add(note);
            transition.NoteId = note.Id;
        }

        context.AttendanceEvents.Add(transition);
        objection.Status = to.ToString();
        if (resolution is { } closed)
        {
            objection.ResolvedAtUtc = recordedAt;
            objection.ResolutionCode = closed.ToString();
        }
        else
        {
            objection.AssignedToUserId = person;
        }

        objection.UpdatedAtUtc = recordedAt;
        objection.UpdatedByUserId = person;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // IAuditTrail: last, in the same transaction; the status and the code, never the explanation (free text goes to the note).
        await audit.RecordAsync(
            new AuditRecord(resolution is null ? AssignedAction : ResolvedAction, AuditedEntity, objection.Id.ToString("D"))
            {
                Changes = resolution is { } audited
                    ? [AuditChange.Plain("Status", from.ToString(), to.ToString()), AuditChange.Plain("ResolutionCode", null, audited.ToString())]
                    : [AuditChange.Plain("Status", from.ToString(), to.ToString())],
            },
            cancellationToken).ConfigureAwait(false);
        return new ObjectionCaseTransition(objection.Id, transition.Id, from.ToString(), to.ToString(), TimesheetReads.Text(recordedAt), resolution?.ToString());
    }

    private static Error Refused(TimesheetCaseVerdict verdict) => verdict switch
    {
        TimesheetCaseVerdict.ConflictOfInterest => Error.Forbidden(ConflictOfInterest, "No puedes tomar ni cerrar el caso de tu propia objeción."),
        TimesheetCaseVerdict.InvalidStateTransition => Error.Conflict(
            TimesheetAnswers.InvalidStateTransition, "El caso no está en un estado desde el que se pueda hacer eso: se cierra solo después de tomarlo, y uno cerrado ya no cambia."),
        TimesheetCaseVerdict.CorrectionsNotFinal => Error.Conflict(
            TimesheetAnswers.InvalidStateTransition, "Una corrección ligada al caso todavía espera respuesta o una resolución de RH."),
        TimesheetCaseVerdict.NoCorrectionApplied => Error.Conflict(
            TimesheetAnswers.InvalidStateTransition, "Ninguna corrección ligada al caso cambió el registro: ciérralo como NoChangeNeeded con una explicación."),
        TimesheetCaseVerdict.CorrectionsApplied => Error.Conflict(
            TimesheetAnswers.InvalidStateTransition, "Una corrección ligada al caso cambió el registro: ciérralo como CorrectionsResolved."),
        TimesheetCaseVerdict.ExplanationMissing => ExplanationMissing(),
        _ => throw new InvalidOperationException($"HR in reach acts on the case: the machine cannot refuse it as {verdict}."),
    };
}
