using System.Buffers;
using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>The body of <c>POST /me/timesheets/{timesheetId}/acknowledge</c> (07 API-Timesheets): "Estoy de acuerdo" with the version seen.</summary>
/// <param name="ContentSha256">The <c>contentSha256</c> of the version the worker saw, in base64url without padding.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TimesheetAcknowledgementRequest(string? ContentSha256);

/// <summary>
/// The body of <c>POST /me/timesheets/{timesheetId}/object</c> (07 API-Timesheets): the version seen and the days objected, at least one.
/// </summary>
/// <param name="ContentSha256">The <c>contentSha256</c> of the version the worker saw.</param>
/// <param name="Days">The days objected: a date of the week each; a date sent twice is objected once.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TimesheetObjectionRequest(string? ContentSha256, IReadOnlyList<TimesheetObjectedDay?>? Days);

/// <summary>
/// A day of an objection: its date. <c>SUPUESTO</c> (<c>PA-028-5</c>, <c>PA-028-19</c>): 07 shows <c>reasonCode</c>, <c>comment</c> and <c>punchId</c> by
/// example, but 03 and 06 have no catalogue of the reason, 06 has no column for it nor for the punch, and the store of the notes of <c>att</c> that would
/// keep the comment does not exist yet. A day that sends them is refused (400, as any member the body does not know) instead of dropped in silence, as
/// <c>POST /corrections</c> refuses <c>objectionCaseId</c> until its part exists.
/// </summary>
/// <param name="Date">The date objected (<c>2027-03-09</c>).</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TimesheetObjectedDay(string? Date);

/// <summary>The answer of <c>acknowledge</c>: the version and its status.</summary>
/// <param name="TimesheetId">The version answered.</param>
/// <param name="Status">Its status now: <c>Acknowledged</c>.</param>
internal sealed record TimesheetAcknowledgement(Guid TimesheetId, string Status);

/// <summary>The answer of <c>object</c> (07: <c>{"timesheetId","status":"Objected","objectionCaseId","objectedDays"}</c>).</summary>
/// <param name="TimesheetId">The version objected.</param>
/// <param name="Status">Its status now: <c>Objected</c>.</param>
/// <param name="ObjectionCaseId">The one case for HR it opened (D29).</param>
/// <param name="ObjectedDays">How many distinct dates the case carries.</param>
internal sealed record TimesheetObjection(Guid TimesheetId, string Status, Guid ObjectionCaseId, int ObjectedDays);

/// <summary>The worker says "Estoy de acuerdo" with a version of their weekly summary (RN-188; BLK-F1-028 part 28e-1).</summary>
/// <param name="Person">The authenticated person: the worker is their employee record, never a parameter.</param>
/// <param name="TimesheetId">The version.</param>
/// <param name="ContentSha256">The hash of the version seen, as it came in the body.</param>
internal sealed record AcknowledgeTimesheetCommand(UserId Person, Guid TimesheetId, string? ContentSha256) : ICommand<TimesheetAcknowledgement>;

/// <summary>The worker objects to some days of a version of their weekly summary (RN-188, D29; BLK-F1-028 part 28e-1).</summary>
/// <param name="Person">The authenticated person.</param>
/// <param name="TimesheetId">The version.</param>
/// <param name="ContentSha256">The hash of the version seen.</param>
/// <param name="Days">The days objected, as they came in the body.</param>
internal sealed record ObjectTimesheetCommand(UserId Person, Guid TimesheetId, string? ContentSha256, IReadOnlyList<TimesheetObjectedDay?>? Days)
    : ICommand<TimesheetObjection>;

/// <summary>The shape of an agreement: the hash in its only form.</summary>
internal sealed class AcknowledgeTimesheetValidator : IValidator<AcknowledgeTimesheetCommand>
{
    public IReadOnlyList<Error> Validate(AcknowledgeTimesheetCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return TimesheetAnswers.ContentErrors(instance.ContentSha256);
    }
}

/// <summary>The shape of an objection: the hash, and from one to seven days, each with a date (never the date itself in the messages).</summary>
internal sealed class ObjectTimesheetValidator : IValidator<ObjectTimesheetCommand>
{
    public IReadOnlyList<Error> Validate(ObjectTimesheetCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [.. TimesheetAnswers.ContentErrors(instance.ContentSha256)];
        if (instance.Days is not { Count: > 0 } days)
        {
            errors.Add(TimesheetAnswers.Invalid(TimesheetAnswers.DaysField, "Marca al menos un día que objetas."));
        }
        else if (days.Count > TimesheetWeek.DayCount)
        {
            // SEC-043: a week has seven dates, so a longer list is refused before it is read.
            errors.Add(TimesheetAnswers.Invalid(TimesheetAnswers.DaysField, "Una semana tiene siete días: marca a lo más siete."));
        }
        else if (days.Any(static day => TimesheetAnswers.DateOf(day?.Date) is null))
        {
            errors.Add(TimesheetAnswers.Invalid(TimesheetAnswers.DaysField, "Cada día lleva su fecha como aaaa-mm-dd."));
        }

        return errors;
    }
}

/// <summary>
/// The agreement of the worker with a version (07 <c>POST /me/timesheets/{timesheetId}/acknowledge</c>): the row of the answer, its entry
/// <c>TimesheetAcknowledged</c>, the status <c>Acknowledged</c>, <see cref="TimesheetRespondedV1"/> and the entry of the audit log commit together, or nothing.
/// </summary>
internal sealed class AcknowledgeTimesheetHandler(TimesheetAnswers answers) : ICommandHandler<AcknowledgeTimesheetCommand, TimesheetAcknowledgement>
{
    public async Task<Result<TimesheetAcknowledgement>> Handle(AcknowledgeTimesheetCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var result = await answers.AnswerAsync(command.Person, command.TimesheetId, command.ContentSha256, objected: null, cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? result.Error! : new TimesheetAcknowledgement(command.TimesheetId, result.Value.Status);
    }
}

/// <summary>
/// The objection of the worker to some days of a version (07 <c>POST /me/timesheets/{timesheetId}/object</c>; D29): the row of the answer with the dates,
/// its entry <c>TimesheetAcknowledged</c>, the status <c>Objected</c>, the one case for HR (<c>Open</c>, with every date objected; it never creates
/// corrections), <see cref="TimesheetRespondedV1"/>, <see cref="TimesheetObjectionCaseOpenedV1"/> and the entry of the audit log commit together, or nothing.
/// </summary>
internal sealed class ObjectTimesheetHandler(TimesheetAnswers answers) : ICommandHandler<ObjectTimesheetCommand, TimesheetObjection>
{
    public async Task<Result<TimesheetObjection>> Handle(ObjectTimesheetCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var dates = (command.Days ?? throw new InvalidOperationException("The validator admitted an objection without its days."))
            .Select(static day => TimesheetAnswers.DateOf(day?.Date) ?? throw new InvalidOperationException("The validator admitted a day without its date."))
            .ToList();
        var result = await answers.AnswerAsync(command.Person, command.TimesheetId, command.ContentSha256, dates, cancellationToken).ConfigureAwait(false);
        return result.IsFailure
            ? result.Error!
            : new TimesheetObjection(command.TimesheetId, result.Value.Status, result.Value.CaseId!.Value, result.Value.ObjectedDays);
    }
}

/// <summary>What an answer of the worker wrote.</summary>
/// <param name="Status">The status of the version now.</param>
/// <param name="CaseId">The case an objection opened; null for an agreement.</param>
/// <param name="ObjectedDays">How many distinct dates were objected; 0 for an agreement.</param>
internal sealed record TimesheetAnswerOutcome(string Status, Guid? CaseId, int ObjectedDays);

/// <summary>
/// The answer of the worker to a version of their weekly summary (RN-188, D14, D29; BLK-F1-028 part 28e-1), in the transaction of the command, decided only
/// by <see cref="TimesheetMachine"/> and <see cref="TimesheetObjectionCases"/>.
/// </summary>
/// <remarks>
/// <para>
/// It reads the version among those of the worker of the person (another worker's, or one that does not exist, is 404: the answer never says it exists),
/// then takes the lock of the week (<see cref="TimesheetLocks.Week"/>), the one the issuing and the end of a term take, so a new version, the end of the term
/// and the answer take turns: whichever comes second reads what the first wrote. Then it reads the version again, tracked, and decides with the trusted
/// clock. A version superseded or another hash is <c>409 TimesheetContentMismatch</c>; one already answered, or whose term ended, is
/// <c>422 InvalidStateTransition</c> (07 API-Timesheets), even while <c>TimesheetDeadlineJob</c> has not written its <c>NoResponse</c>.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> both refusals of the machine with <see cref="TimesheetVerdict.InvalidStateTransition"/> (answered already, term ended) are 422, as 07
/// API-Timesheets writes for the term: the machine gives one verdict for both, and the catalogue of 07 §1.3 (409 for that code) is to be reconciled.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the evidence is the one of the acceptance of a correction (RN-161): the user of the worker, the hash seen, the trusted time and the
/// commitment to the address of the request (<c>IpCommitment</c>) with the salt of the entry of the audit log, which keeps the address for a year. The web
/// carries no device, so <c>DeviceId</c> is null in the row and in the body; the app will send its own once it answers summaries (D60).
/// </para>
/// </remarks>
internal sealed class TimesheetAnswers(
    AttendanceDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IOrganizationQueries organization,
    IIntegrityLedger ledger,
    IOutbox outbox,
    IAuditTrail audit,
    IAuditActorAccessor actor,
    IClock clock)
{
    /// <summary>The name of the hash in the bodies.</summary>
    public const string ContentField = "contentSha256";

    /// <summary>The name of the days in the body of an objection.</summary>
    public const string DaysField = "days";

    /// <summary>07 §1.3: an answer to a version superseded or over another hash.</summary>
    public const string ContentMismatch = "TimesheetContentMismatch";

    /// <summary>07 §1.3 and API-Timesheets: the version was already answered or its term ended.</summary>
    public const string InvalidStateTransition = "InvalidStateTransition";

    /// <summary>The lock of the week did not come within its wait: nothing was written and the same request can be sent again.</summary>
    public const string Busy = "TimesheetBusy";

    /// <summary>The action of 06 ENT-AuditEntry for an agreement of the worker.</summary>
    public const string AcknowledgedAction = "TimesheetAcknowledged";

    /// <summary>The action of 06 ENT-AuditEntry for an objection of the worker.</summary>
    public const string ObjectedAction = "TimesheetObjected";

    /// <summary>The kind of entity of those entries: the version (06 ENT-Timesheet).</summary>
    public const string AuditedEntity = "Timesheet";

    /// <summary>The length of the salt of the commitment to the address: the one of the entry of the audit log (05 §5.2).</summary>
    private const int IpSaltLength = 32;

    private static readonly LocalDatePattern DatePattern = LocalDatePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd");

    /// <summary>A field of the body that breaks its shape (400 <c>ValidationFailed</c>).</summary>
    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    /// <summary>The errors of the <c>contentSha256</c> of an answer: present, and 32 bytes in base64url without padding in their one form.</summary>
    public static IReadOnlyList<Error> ContentErrors(string? text) =>
        string.IsNullOrWhiteSpace(text) ? [Invalid(ContentField, "Indica el contentSha256 de la versión del resumen que respondes.")]
        : Sha256Of(text) is null ? [Invalid(ContentField, "Debe ser un SHA-256 en base64url sin relleno, como lo dio el resumen.")]
        : [];

    /// <summary>The 32 bytes of <paramref name="text"/>; null unless it is their base64url without padding, in the one form an encoder writes.</summary>
    public static byte[]? Sha256Of(string? text)
    {
        if (text is not { Length: 43 })
        {
            return null;
        }

        var bytes = new byte[SHA256.HashSizeInBytes];
        return Base64Url.DecodeFromChars(text, bytes, out var consumed, out var written) == OperationStatus.Done
            && consumed == text.Length && written == bytes.Length
            && string.Equals(Base64Url.EncodeToString(bytes), text, StringComparison.Ordinal)
                ? bytes
                : null;
    }

    /// <summary>A date as <c>2027-03-09</c>, in its only form; null otherwise.</summary>
    public static LocalDate? DateOf(string? text) =>
        text is not null && DatePattern.Parse(text) is { Success: true } parsed && DatePattern.Format(parsed.Value) == text ? parsed.Value : null;

    /// <summary>Answers the version: an agreement when <paramref name="objected"/> is null, an objection of those dates otherwise.</summary>
    public async Task<Result<TimesheetAnswerOutcome>> AnswerAsync(
        UserId person, Guid timesheetId, string? contentSha256, IReadOnlyList<LocalDate>? objected, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A weekly summary is of one tenant: the command runs with its tenant in scope.");
        var seen = Sha256Of(contentSha256) ?? throw new InvalidOperationException("The validator admitted an answer without a valid contentSha256.");
        if (await members.GetEmployeeAsync(person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return NotFound();
        }

        var weekStart = await context.Timesheets.AsNoTracking()
            .Where(row => row.Id == timesheetId && row.EmployeeId == employee)
            .Select(static row => (DateOnly?)row.WeekStart)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (weekStart is not { } start)
        {
            return NotFound();
        }

        var monday = LocalDate.FromDateOnly(start);
        if (!await TimesheetLocks.AcquireAsync(context, TimesheetLocks.Week(tenant, employee, monday), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(Busy, "Otro cambio de tu resumen de esa semana estaba en curso. Inténtalo de nuevo.");
        }

        var version = await context.Timesheets.SingleAsync(row => row.Id == timesheetId, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        // The stored week was checked against RN-006 when it was issued: a week that starts on its own first date reads its seven dates without the catalogue.
        var week = TimesheetWeek.Of(monday, monday.DayOfWeek);
        var due = Instant.FromDateTimeUtc(DateTime.SpecifyKind(version.ResponseDueAtUtc, DateTimeKind.Utc));
        var state = new TimesheetVersionState(week, Enum.Parse<TimesheetStatus>(version.Status), version.ContentSha256, due);
        var decision = objected is null
            ? TimesheetMachine.Acknowledge(state, TimesheetActors.Employee, seen, now)
            : TimesheetMachine.Object(state, TimesheetActors.Employee, seen, objected, now);
        if (decision.Transition is not { Response: { } response } row)
        {
            return Refused(decision.Verdict);
        }

        var employer = await TimesheetLedger.EmployerAsync(organization, employee, week, cancellationToken).ConfigureAwait(false);
        var answerId = Guid.CreateVersion7(now.ToDateTimeOffset());
        var dates = response == TimesheetResponse.Objected ? TimesheetObjectionCases.Open(decision).ObjectedDates : null;
        var body = TimesheetLedger.AcknowledgedBody(version.Id, monday, version.Version, response, version.ContentSha256, dates, deviceId: null);
        var entry = await ledger.AppendAsync(new LedgerFact(employee, employer, LedgerEntryTypes.TimesheetAcknowledged, answerId, body), cancellationToken)
            .ConfigureAwait(false);

        var recordedAt = WorkdayRecords.Utc(now);
        var salt = RandomNumberGenerator.GetBytes(IpSaltLength);
        var datesJson = dates is null ? null : JsonSerializer.Serialize(dates.Select(date => DatePattern.Format(date)));
        version.Status = row.To.ToString();
        version.UpdatedAtUtc = recordedAt;
        version.UpdatedByUserId = person;
        context.TimesheetAcknowledgements.Add(new TimesheetAcknowledgementRecord
        {
            Id = answerId,
            TimesheetId = version.Id,
            EmployeeId = employee,
            Response = response.ToString(),
            ContentSha256 = version.ContentSha256,
            ObjectedDatesJson = datesJson,
            DeviceId = null,
            IpCommitment = actor.Current.IpAddress is { } address ? IpCommitment(salt, address) : null,
            LedgerSeq = entry.Seq,
            RecordedAtUtc = recordedAt,
            ActorUserId = person,
            ActorKind = AttendanceVocabulary.UserActor,
        });

        Guid? caseId = null;
        if (dates is not null)
        {
            caseId = Guid.CreateVersion7(now.ToDateTimeOffset());
            context.ObjectionCases.Add(new TimesheetObjectionCaseRecord
            {
                Id = caseId.Value,
                TimesheetId = version.Id,
                EmployeeId = employee,
                WeekStart = start,
                ObjectedDatesJson = datesJson!,
                Status = nameof(TimesheetObjectionCaseStatus.Open),
                CreatedAtUtc = recordedAt,
                CreatedByUserId = person,
            });
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        outbox.Add(new TimesheetRespondedV1(version.Id, employee, monday, Enum.Parse<TimesheetResponseCode>(response.ToString())));
        if (caseId is { } opened)
        {
            outbox.Add(new TimesheetObjectionCaseOpenedV1(opened, version.Id, employee, monday));
        }

        // IAuditTrail: last, after the facts chained for the worker, with the salt of the commitment of the answer (as the acceptance of a correction).
        await audit.RecordAsync(
            new AuditRecord(response == TimesheetResponse.Objected ? ObjectedAction : AcknowledgedAction, AuditedEntity, version.Id.ToString("D"))
            {
                Changes = [AuditChange.Plain("Status", row.From.ToString(), row.To.ToString())],
                IpSalt = salt,
            },
            cancellationToken).ConfigureAwait(false);
        return new TimesheetAnswerOutcome(row.To.ToString(), caseId, dates?.Count ?? 0);
    }

    private static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay un resumen semanal tuyo con ese id.");

    private static Error Refused(TimesheetVerdict verdict) => verdict switch
    {
        TimesheetVerdict.ContentMismatch => Error.Conflict(
            ContentMismatch, "El resumen que viste ya no es la versión vigente, o cambió: consulta la versión vigente antes de responder."),
        TimesheetVerdict.InvalidStateTransition => Error.BusinessRule(
            InvalidStateTransition, "Este resumen ya tiene respuesta o su plazo para responder ya venció."),
        TimesheetVerdict.NoDateObjected => Invalid(DaysField, "Marca al menos un día que objetas."),
        TimesheetVerdict.DateOutsideWeek => Invalid(DaysField, "Cada día que objetas debe ser de la semana del resumen."),
        _ => throw new InvalidOperationException($"The worker of the summary answers it: the machine cannot refuse it as {verdict}."),
    };

    // HMAC-SHA256(salt, UTF-8 of the canonical text of the address) (ADR-004, 05 §5.2): the commitment the entry of the audit log computes from the same salt,
    // with its canonical form (an IPv4 mapped in IPv6 is the IPv4, and IPv6 has no zone), so the address it keeps for a year verifies both.
    private static byte[] IpCommitment(byte[] salt, IPAddress address)
    {
        var canonical = address.IsIPv4MappedToIPv6 ? address.MapToIPv4()
            : address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId != 0 ? new IPAddress(address.GetAddressBytes())
            : address;
        return HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(canonical.ToString()));
    }
}
