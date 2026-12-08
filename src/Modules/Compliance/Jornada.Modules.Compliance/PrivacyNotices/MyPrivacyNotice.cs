using System.Buffers.Text;
using System.Data;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Domain.Privacy;
using Jornada.Modules.Compliance.Dpa;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Compliance.PrivacyNotices;

/// <summary>The privacy notice of the person (07: <c>GET /me/privacy-notice</c>).</summary>
/// <param name="Person">The caller.</param>
internal sealed record GetMyPrivacyNoticeQuery(UserId Person) : IQuery<MyPrivacyNoticeView>;

/// <summary>A version of a privacy notice the person can read, with its exact text (<c>GET /me/privacy-notice/versions/{versionId}/document</c>).</summary>
/// <param name="Person">The caller.</param>
/// <param name="VersionId">The version.</param>
internal sealed record GetMyPrivacyNoticeDocumentQuery(UserId Person, Guid VersionId) : IQuery<PrivacyNoticeDocument>;

/// <summary>The person saw the simplified notice in force (07: <c>POST /me/privacy-notice/acknowledge</c>, <c>PrivacyNoticeShown</c>).</summary>
/// <param name="Person">The caller.</param>
/// <param name="Reading">The version seen and the hash of its text.</param>
internal sealed record AcknowledgePrivacyNoticeCommand(UserId Person, NoticeReadingDraft? Reading) : ICommand<AcknowledgedNotice>;

/// <summary>The acknowledgement, and whether this request recorded it (201) or the person had already seen that version (200).</summary>
/// <param name="View">The acknowledgement.</param>
/// <param name="Created">Whether this request recorded it.</param>
internal sealed record AcknowledgedNotice(NoticeAcknowledgementView View, bool Created);

/// <summary>The consents of the person (07: <c>GET /me/consents</c>).</summary>
/// <param name="Person">The caller.</param>
internal sealed record GetMyConsentsQuery(UserId Person) : IQuery<MyConsentsView>;

/// <summary>The person grants or revokes a consent (07: <c>POST /me/consents/{purpose}/grant</c> and <c>/revoke</c>).</summary>
/// <param name="Person">The caller.</param>
/// <param name="Purpose">The purpose of the route, as sent.</param>
/// <param name="Action"><see cref="ConsentAction.Granted"/> or <see cref="ConsentAction.Revoked"/>.</param>
/// <param name="Reading">To grant, the version of the full notice read and the hash of its text; null to revoke.</param>
internal sealed record ChangeConsentCommand(UserId Person, string Purpose, ConsentAction Action, NoticeReadingDraft? Reading) : ICommand<ChangedConsent>;

/// <summary>The consent after the request, and whether this request recorded an event (201) or it was already in that state (200).</summary>
/// <param name="View">The consent.</param>
/// <param name="Created">Whether this request recorded an event.</param>
internal sealed record ChangedConsent(MyConsentView View, bool Created);

/// <summary>What the routes of the privacy of the person share: their notice, their consent events and the evidence of each one.</summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 20f-2): the notice of the person is the one of the employer of their labour relation in force today, as their agreement
/// (<see cref="MyAgreements.PlaceAsync"/>). Without a relation in force there is no notice to see and nothing to grant or revoke (404); their consents
/// can still be read.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 20f-2): the versions seen count only within the notice of that employer: a person transferred to another employer sees the notice of the
/// new one as the first time (the responsible of the data changed).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 20f-2): 06 ENT-ConsentEvent has no column for the IP. As RF-ADM-014 asks for the evidence of RF-ADM-013, the IP of each event is in
/// its audit entry, kept for a year (SEC-045), and the event keeps who, the trusted time and the hash of what was read.
/// </para>
/// </remarks>
internal static class MyPrivacyNotices
{
    /// <summary>The actions of 06 ENT-AuditEntry.</summary>
    public const string PrivacyNoticeAcknowledged = nameof(PrivacyNoticeAcknowledged);

    public const string ConsentGranted = nameof(ConsentGranted);

    public const string ConsentRevoked = nameof(ConsentRevoked);

    /// <summary>The entity of the audit log of an event.</summary>
    public const string ConsentEntity = nameof(ConsentEvent);

    /// <summary>
    /// The <c>contentSha256</c> sent is not that of the version (409): what the person read is not what would be recorded. <c>SUPUESTO</c> (part 20f-2): 07
    /// has no code for it; it follows <c>AgreementContentMismatch</c>.
    /// </summary>
    public const string PrivacyNoticeContentMismatch = nameof(PrivacyNoticeContentMismatch);

    /// <summary>
    /// The employer has no full notice in force, so there is nothing to consent to (409). <c>SUPUESTO</c> (part 20f-2): 07 has no code for it.
    /// </summary>
    public const string PrivacyNoticeNotPublished = nameof(PrivacyNoticeNotPublished);

    /// <summary>
    /// Another change of the consents of the same person waited too long (409). <c>SUPUESTO</c> (part 20f-2): 07 has no code for it; it follows
    /// <c>ScheduleAssignmentsBusy</c>.
    /// </summary>
    public const string ConsentsBusy = nameof(ConsentsBusy);

    /// <summary>How long a change waits for another one of the same person.</summary>
    public const int LockTimeoutMilliseconds = 10_000;

    public static readonly string NoticeShown = nameof(ConsentPurpose.PrivacyNoticeShown);

    public static readonly string Shown = nameof(ConsentAction.Shown);

    public static readonly string FullKind = nameof(PrivacyNoticeKind.Full);

    public static readonly string SimplifiedKind = nameof(PrivacyNoticeKind.Simplified);

    public static readonly string InForce = nameof(DocumentVersionStatus.Published);

    /// <summary>The purposes of <see cref="Consents.Revocable"/> as the column keeps them.</summary>
    public static readonly IReadOnlyList<string> RevocablePurposes = [.. Consents.Revocable.Select(static purpose => purpose.ToString())];

    public static Error NoRelation() =>
        Error.NotFound(ErrorCodes.NotFound, "No tienes una relación laboral vigente en esta organización, así que no hay aviso de privacidad que consultar.");

    public static Error Busy() =>
        Error.Conflict(ConsentsBusy, "Otro cambio de tus consentimientos está en curso: vuelve a consultarlos e intenta de nuevo.");

    public static Error ContentMismatch() =>
        Error.Conflict(PrivacyNoticeContentMismatch, "El aviso que leíste no es el de esta versión: vuelve a consultarlo.");

    /// <summary>The notice of the employer, or null when it has none.</summary>
    public static Task<PrivacyNotice?> NoticeAsync(ComplianceDbContext context, Guid employer, CancellationToken cancellationToken) =>
        context.PrivacyNotices.AsNoTracking().SingleOrDefaultAsync(notice => notice.EmployerId == employer, cancellationToken);

    /// <summary>
    /// Takes, until the end of the transaction of the command, the lock of the consent events of the person: two requests at once would both read the same
    /// state and both record it. Returns null with the lock held, or <see cref="Busy"/> when the wait ran out.
    /// </summary>
    public static async Task<Error?> LockAsync(ComplianceDbContext context, EmployeeId employee, CancellationToken cancellationToken)
    {
        var resource = $"compl.ConsentEvent/{employee.Value:N}";
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {LockTimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (timeout, cancellation, deadlock victim, bad call) does not, and the command touches nothing.
        return result.Value is int granted && granted >= 0 ? null : Busy();
    }

    /// <summary>
    /// The grants and revocations of the person on the versions of <paramref name="notice"/>, the notice of the employer of their relation in force, in the
    /// order of their chain; none without a notice.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (part 20f-2): a consent is given to the responsible of the data, the employer whose notice it refers to (LFPDPPP art. 15 fr. III,
    /// PRV-006). A person transferred to another employer of the tenant starts with nothing granted before it, as they see its notice again; what they
    /// granted to the first one stays in their record and in its chain. 06 ENT-ConsentEvent has no <c>EmployerId</c>: the employer is the one of the notice
    /// of the version. So, once transferred, revoking before the new employer does not end a grant given to the first one, and back with the first one with
    /// a new relation that grant counts again with its original date (an open question for the owner).
    /// </remarks>
    public static Task<List<ConsentEvent>> ConsentEventsAsync(ComplianceDbContext context, EmployeeId employee, Guid? notice, CancellationToken cancellationToken)
    {
        if (notice is not { } id)
        {
            return Task.FromResult(new List<ConsentEvent>());
        }

        return context.ConsentEvents.AsNoTracking()
            .Where(row => row.EmployeeId == employee
                && RevocablePurposes.Contains(row.Purpose)
                && context.PrivacyNoticeVersions.Any(version => version.Id == row.PrivacyNoticeVersionId && version.PrivacyNoticeId == id))
            .OrderBy(static row => row.LedgerSeq)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// The events as the domain reads them, each with its place in the chain (<c>LedgerSeq</c>), so the state is the one <see cref="Consent"/> shows: the
    /// same millisecond, or a later event with an earlier time, keeps the order of the chain.
    /// </summary>
    public static List<ConsentFact> Facts(IEnumerable<ConsentEvent> events) =>
    [
        .. events.Select(static row => new ConsentFact(
            Enum.Parse<ConsentPurpose>(row.Purpose), Enum.Parse<ConsentAction>(row.Action), AgreementStandingRows.Instant(row.RecordedAtUtc), row.LedgerSeq)),
    ];

    /// <summary>The consent of <paramref name="purpose"/> after <paramref name="events"/>: its last grant or revocation.</summary>
    public static MyConsentView Consent(IEnumerable<ConsentEvent> events, ConsentPurpose purpose)
    {
        var name = purpose.ToString();
        var last = events.Where(row => row.Purpose == name).MaxBy(static row => row.LedgerSeq);
        return last is null
            ? new MyConsentView(name, Granted: false, ChangedAt: null, PrivacyNoticeVersionId: null)
            : new MyConsentView(name, last.Action == nameof(ConsentAction.Granted), AgreementRules.Instant(last.RecordedAtUtc), last.PrivacyNoticeVersionId);
    }

    /// <summary>
    /// The versions of <paramref name="notice"/> with only the columns the reads and the checks use: the text of a version (up to 200 000 characters) is read
    /// only to show it or download it.
    /// </summary>
    public static Task<List<NoticeVersionRow>> VersionsAsync(ComplianceDbContext context, Guid notice, CancellationToken cancellationToken) =>
        context.PrivacyNoticeVersions.AsNoTracking()
            .Where(version => version.PrivacyNoticeId == notice)
            .Select(static version => new NoticeVersionRow(
                version.Id, version.Kind, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc, version.PublishedByUserId, version.ContentSha256))
            .ToListAsync(cancellationToken);

    public static PublishedVersion Published(NoticeVersionRow version) =>
        new(version.Id, version.VersionNumber, Enum.Parse<DocumentVersionStatus>(version.Status), version.IsSubstantial, AgreementStandingRows.Instant(version.PublishedAtUtc));

    public static PrivacyNoticeVersionSummary Summary(NoticeVersionRow version) => PrivacyNoticeRules.Summary(
        version.Id, version.Kind, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc, version.PublishedByUserId, version.ContentSha256);

    public static PrivacyNoticeDocument Document(PrivacyNoticeVersion version) => new(
        version.Id,
        version.Kind,
        version.VersionNumber,
        version.IsSubstantial,
        AgreementRules.Instant(version.PublishedAtUtc),
        version.ContentMarkdown,
        AgreementRules.Hex(version.ContentSha256));

    public static NoticeAcknowledgementView Acknowledgement(ConsentEvent row, int versionNumber) =>
        new(row.Id, row.PrivacyNoticeVersionId ?? throw new InvalidOperationException("A PrivacyNoticeShown always has its version (CK_ConsentEvent_Shape)."), versionNumber, AgreementRules.Instant(row.RecordedAtUtc));

    /// <summary>A new event of the person on the web, with the trusted time to the millisecond (06 §1.4 block <c>[E]</c>).</summary>
    public static ConsentEvent Event(
        UserId person, EmployeeId employee, string purpose, string action, Guid versionId, byte[] contentSha256, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        EmployeeId = employee,
        Purpose = purpose,
        Action = action,
        PrivacyNoticeVersionId = versionId,
        ContentSha256 = [.. contentSha256],
        DeviceId = null,
        RecordedAtUtc = MyAgreements.Milliseconds(now),
        ActorUserId = person,
        ActorKind = MyAgreements.UserActor,
    };

    /// <summary>
    /// Chains the event in the chain of the worker as <c>ConsentRecorded</c> (06 §5.3: <c>purpose</c>, <c>action</c>, <c>noticeVersionId</c>,
    /// <c>contentSha256</c>; bytes in Base64Url) and adds it: both commit together or not at all (05 §5.5).
    /// </summary>
    public static async Task RecordAsync(
        ComplianceDbContext context, IIntegrityLedger ledger, ConsentEvent row, Guid employer, CancellationToken cancellationToken)
    {
        var entry = await ledger.AppendAsync(new LedgerFact(row.EmployeeId, employer, LedgerEntryTypes.ConsentRecorded, row.Id, Body(row)), cancellationToken)
            .ConfigureAwait(false);
        row.LedgerSeq = entry.Seq;
        context.ConsentEvents.Add(row);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static JsonObject Body(ConsentEvent row) => new()
    {
        ["purpose"] = row.Purpose,
        ["action"] = row.Action,
        ["noticeVersionId"] = row.PrivacyNoticeVersionId?.ToString("D"),
        ["contentSha256"] = Base64Url.EncodeToString(row.ContentSha256),
    };

    /// <summary>The version and the hash the person read are valid: the validator of both commands.</summary>
    public static void Reading(List<Error> errors, NoticeReadingDraft? reading)
    {
        if (reading is null)
        {
            errors.Add(PrivacyNoticeRules.Invalid("body", "Falta la versión del aviso que leíste."));
            return;
        }

        if (reading.VersionId is null)
        {
            errors.Add(PrivacyNoticeRules.Invalid("versionId", "Falta la versión del aviso que leíste."));
        }

        if (DpaRules.Hash(reading.ContentSha256) is null)
        {
            errors.Add(PrivacyNoticeRules.Invalid("contentSha256", "El hash del aviso que leíste son 64 caracteres hexadecimales."));
        }
    }
}

/// <summary>
/// The privacy notice of the employer of the person (UX-002): the simplified version in force with its exact text, the full one to download, the contact of
/// the data and whether they have to see it before any capture (PRV-005, PRV-007). A person who is not a worker of the tenant, or has no labour relation in
/// force today, gets 404; an employer without a notice, or without versions published, answers them as null with nothing to see.
/// </summary>
internal sealed class GetMyPrivacyNoticeHandler(ComplianceDbContext context, ITenantMembers members, IOrganizationQueries organization, TimeProvider timeProvider)
    : IQueryHandler<GetMyPrivacyNoticeQuery, MyPrivacyNoticeView>
{
    public async Task<Result<MyPrivacyNoticeView>> Handle(GetMyPrivacyNoticeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var now = Instant.FromDateTimeOffset(timeProvider.GetUtcNow());
        if (await MyAgreements.PlaceAsync(members, organization, query.Person, now, cancellationToken).ConfigureAwait(false) is not var (employee, employer))
        {
            return MyPrivacyNotices.NoRelation();
        }

        if (await MyPrivacyNotices.NoticeAsync(context, employer, cancellationToken).ConfigureAwait(false) is not { } notice)
        {
            return new MyPrivacyNoticeView(employer, null, null, null, null, MustAcknowledge: false, LastAcknowledged: null);
        }

        var versions = await MyPrivacyNotices.VersionsAsync(context, notice.Id, cancellationToken).ConfigureAwait(false);
        var simplified = versions.Where(static version => version.Kind == MyPrivacyNotices.SimplifiedKind).ToDictionary(static version => version.Id);
        var full = versions.SingleOrDefault(static version => version.Kind == MyPrivacyNotices.FullKind && version.Status == MyPrivacyNotices.InForce);

        var ids = simplified.Keys.ToList();
        var seen = await context.ConsentEvents.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.Purpose == MyPrivacyNotices.NoticeShown && ids.Contains(row.PrivacyNoticeVersionId!.Value))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var facts = seen.Select(row => new ConsentFact(
                ConsentPurpose.PrivacyNoticeShown,
                ConsentAction.Shown,
                AgreementStandingRows.Instant(row.RecordedAtUtc),
                row.LedgerSeq,
                simplified[row.PrivacyNoticeVersionId!.Value].VersionNumber))
            .ToList();
        var pending = Consents.NoticePending(facts, [.. simplified.Values.Select(MyPrivacyNotices.Published)]);
        var last = seen.OrderBy(row => simplified[row.PrivacyNoticeVersionId!.Value].VersionNumber).ThenBy(static row => row.LedgerSeq).LastOrDefault();

        // Only the simplified notice in force is shown with its text.
        var inForce = simplified.Values.SingleOrDefault(static version => version.Status == MyPrivacyNotices.InForce) is { } shown
            ? await context.PrivacyNoticeVersions.AsNoTracking().SingleAsync(version => version.Id == shown.Id, cancellationToken).ConfigureAwait(false)
            : null;
        return new MyPrivacyNoticeView(
            employer,
            notice.Id,
            notice.DataContact,
            inForce is null ? null : MyPrivacyNotices.Document(inForce),
            full is null ? null : MyPrivacyNotices.Summary(full),
            pending is not null,
            last is null ? null : MyPrivacyNotices.Acknowledgement(last, simplified[last.PrivacyNoticeVersionId!.Value].VersionNumber));
    }
}

/// <summary>
/// The exact text of a version of a privacy notice the person saw or consented on, of any of their employers, or of a version in force of the notice of their
/// employer now: what they can read and download "Leer aviso completo" (UX-002). Any other version, or one of another tenant, is 404.
/// </summary>
/// <remarks><c>SUPUESTO</c> (part 20f-2): the route is new against 07, which has the full notice as a link of <c>GET /me/privacy-notice</c>.</remarks>
internal sealed class GetMyPrivacyNoticeDocumentHandler(
    ComplianceDbContext context, ITenantMembers members, IOrganizationQueries organization, TimeProvider timeProvider)
    : IQueryHandler<GetMyPrivacyNoticeDocumentQuery, PrivacyNoticeDocument>
{
    public async Task<Result<PrivacyNoticeDocument>> Handle(GetMyPrivacyNoticeDocumentQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return PrivacyNoticeRules.VersionNotFound();
        }

        var version = await context.PrivacyNoticeVersions.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.VersionId, cancellationToken).ConfigureAwait(false);
        if (version is null)
        {
            return PrivacyNoticeRules.VersionNotFound();
        }

        if (await context.ConsentEvents.AsNoTracking().AnyAsync(row => row.EmployeeId == employee && row.PrivacyNoticeVersionId == version.Id, cancellationToken)
                .ConfigureAwait(false))
        {
            return MyPrivacyNotices.Document(version);
        }

        var now = Instant.FromDateTimeOffset(timeProvider.GetUtcNow());
        if (version.Status != MyPrivacyNotices.InForce
            || await MyAgreements.PlaceAsync(members, organization, query.Person, now, cancellationToken).ConfigureAwait(false) is not var (_, employer)
            || !await context.PrivacyNotices.AsNoTracking().AnyAsync(row => row.Id == version.PrivacyNoticeId && row.EmployerId == employer, cancellationToken).ConfigureAwait(false))
        {
            return PrivacyNoticeRules.VersionNotFound();
        }

        return MyPrivacyNotices.Document(version);
    }
}

internal sealed class AcknowledgePrivacyNoticeValidator : IValidator<AcknowledgePrivacyNoticeCommand>
{
    public IReadOnlyList<Error> Validate(AcknowledgePrivacyNoticeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        MyPrivacyNotices.Reading(errors, instance.Reading);
        return errors;
    }
}

/// <summary>
/// Records that the person saw the simplified notice in force (PRV-005, UX-002 "Entendido"): the event <c>PrivacyNoticeShown</c> with the version and the
/// hash of its text, its entry <c>ConsentRecorded</c> in the chain of the worker and the audit entry with the IP. Nothing is accepted: the record of the
/// workday does not rest on consent (08 S-04).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 20f-2): the version must be the simplified one in force (409 <c>InvalidStateTransition</c> otherwise) and its hash the one sent (409
/// <c>PrivacyNoticeContentMismatch</c>); a version of a notice that is not that of the employer of the person is 404. A version already seen answers 200 with
/// its event and records nothing; one in force not seen is recorded even if nothing was pending (a minor version the person reads after its notification).
/// </remarks>
internal sealed class AcknowledgePrivacyNoticeHandler(
    ComplianceDbContext context,
    ITenantMembers members,
    IOrganizationQueries organization,
    IIntegrityLedger ledger,
    IAuditTrail audit,
    TimeProvider timeProvider)
    : ICommandHandler<AcknowledgePrivacyNoticeCommand, AcknowledgedNotice>
{
    public async Task<Result<AcknowledgedNotice>> Handle(AcknowledgePrivacyNoticeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var reading = command.Reading ?? throw new InvalidOperationException("The validator admitted an acknowledgement without a body.");
        var seen = DpaRules.Hash(reading.ContentSha256) ?? throw new InvalidOperationException("The validator admitted an acknowledgement without a valid contentSha256.");
        var versionId = reading.VersionId ?? throw new InvalidOperationException("The validator admitted an acknowledgement without a version.");
        var now = timeProvider.GetUtcNow();
        if (await MyAgreements.PlaceAsync(members, organization, command.Person, Instant.FromDateTimeOffset(now), cancellationToken).ConfigureAwait(false)
            is not var (employee, employer))
        {
            return MyPrivacyNotices.NoRelation();
        }

        var notice = await MyPrivacyNotices.NoticeAsync(context, employer, cancellationToken).ConfigureAwait(false);
        var version = notice is null
            ? null
            : await context.PrivacyNoticeVersions.AsNoTracking().SingleOrDefaultAsync(row => row.Id == versionId && row.PrivacyNoticeId == notice.Id, cancellationToken)
                .ConfigureAwait(false);
        if (version is null)
        {
            return PrivacyNoticeRules.VersionNotFound();
        }

        if (version.Kind != MyPrivacyNotices.SimplifiedKind || version.Status != MyPrivacyNotices.InForce)
        {
            return Error.Conflict(
                AgreementRules.InvalidStateTransition, "Esa no es la versión vigente del aviso de privacidad simplificado: vuelve a consultarlo antes de continuar.");
        }

        if (!CryptographicOperations.FixedTimeEquals(seen, version.ContentSha256))
        {
            return MyPrivacyNotices.ContentMismatch();
        }

        if (await MyPrivacyNotices.LockAsync(context, employee, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var existing = await context.ConsentEvents.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.Purpose == MyPrivacyNotices.NoticeShown && row.PrivacyNoticeVersionId == version.Id)
            .OrderBy(static row => row.LedgerSeq)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return new AcknowledgedNotice(MyPrivacyNotices.Acknowledgement(existing, version.VersionNumber), Created: false);
        }

        var row = MyPrivacyNotices.Event(command.Person, employee, MyPrivacyNotices.NoticeShown, MyPrivacyNotices.Shown, version.Id, version.ContentSha256, now);
        await MyPrivacyNotices.RecordAsync(context, ledger, row, employer, cancellationToken).ConfigureAwait(false);

        // IAuditTrail: last, after the fact chained for the worker; it keeps the IP of the person for a year (SEC-045).
        await audit.RecordAsync(
            new AuditRecord(MyPrivacyNotices.PrivacyNoticeAcknowledged, MyPrivacyNotices.ConsentEntity, row.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("privacyNoticeVersionId", null, AgreementRules.Text(version.Id.ToString("D"))),
                    AuditChange.Plain("versionNumber", null, JsonValue.Create(version.VersionNumber)),
                    AuditChange.Plain("contentSha256", null, AgreementRules.Text(AgreementRules.Hex(version.ContentSha256))),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return new AcknowledgedNotice(MyPrivacyNotices.Acknowledgement(row, version.VersionNumber), Created: true);
    }
}

/// <summary>
/// The consents of the person before the employer of their relation in force, granted or not, with the last time each one changed (RF-ADM-014). A person who
/// is not a worker of the tenant, or has no labour relation in force today, gets 404, as for the notice; an employer without a notice has nothing granted.
/// </summary>
internal sealed class GetMyConsentsHandler(ComplianceDbContext context, ITenantMembers members, IOrganizationQueries organization, TimeProvider timeProvider)
    : IQueryHandler<GetMyConsentsQuery, MyConsentsView>
{
    public async Task<Result<MyConsentsView>> Handle(GetMyConsentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var now = Instant.FromDateTimeOffset(timeProvider.GetUtcNow());
        if (await MyAgreements.PlaceAsync(members, organization, query.Person, now, cancellationToken).ConfigureAwait(false) is not var (employee, employer))
        {
            return MyPrivacyNotices.NoRelation();
        }

        var notice = await MyPrivacyNotices.NoticeAsync(context, employer, cancellationToken).ConfigureAwait(false);
        var events = await MyPrivacyNotices.ConsentEventsAsync(context, employee, notice?.Id, cancellationToken).ConfigureAwait(false);
        return new MyConsentsView([.. Consents.Revocable.Select(purpose => MyPrivacyNotices.Consent(events, purpose))]);
    }
}

internal sealed class ChangeConsentValidator : IValidator<ChangeConsentCommand>
{
    public IReadOnlyList<Error> Validate(ChangeConsentCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (!MyPrivacyNotices.RevocablePurposes.Contains(instance.Purpose, StringComparer.Ordinal))
        {
            errors.Add(PrivacyNoticeRules.Invalid(
                "purpose",
                instance.Purpose == nameof(ConsentPurpose.Biometric)
                    ? "El consentimiento biométrico llega en la Fase 2: hoy solo puedes otorgar o revocar Location y Communications."
                    : "Solo puedes otorgar o revocar Location (ubicación informativa) y Communications (comunicaciones)."));
        }

        if (instance.Action == ConsentAction.Granted)
        {
            MyPrivacyNotices.Reading(errors, instance.Reading);
        }

        return errors;
    }
}

/// <summary>
/// Grants or revokes a consent of the person, separate and revocable (RF-ADM-014, PRV-006): the event with the version of the full notice it refers to and the
/// hash of its text, its entry <c>ConsentRecorded</c> in the chain of the worker and the audit entry with the IP, in one transaction.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 20f-2): granting refers to the full notice in force of the employer of the person, the one that says the purposes that need consent
/// (art. 15 fr. III): its version and hash come in the body, as in the acknowledgement (409 <c>PrivacyNoticeNotPublished</c> without one, 409
/// <c>InvalidStateTransition</c> for another version, 409 <c>PrivacyNoticeContentMismatch</c> for another hash). Revoking never asks for a body nor waits for
/// a notice: it refers to the version and the hash of the grant it ends.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 20f-2): a consent already in the state asked records nothing and answers 200 with its state (<see cref="Consents.Decide"/>); a new
/// version of the full notice does not revoke nor ask again for the consents granted.
/// </para>
/// </remarks>
internal sealed class ChangeConsentHandler(
    ComplianceDbContext context,
    ITenantMembers members,
    IOrganizationQueries organization,
    IIntegrityLedger ledger,
    IAuditTrail audit,
    TimeProvider timeProvider)
    : ICommandHandler<ChangeConsentCommand, ChangedConsent>
{
    public async Task<Result<ChangedConsent>> Handle(ChangeConsentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var purpose = Enum.Parse<ConsentPurpose>(command.Purpose);
        var now = timeProvider.GetUtcNow();
        if (await MyAgreements.PlaceAsync(members, organization, command.Person, Instant.FromDateTimeOffset(now), cancellationToken).ConfigureAwait(false)
            is not var (employee, employer))
        {
            return MyPrivacyNotices.NoRelation();
        }

        var notice = await MyPrivacyNotices.NoticeAsync(context, employer, cancellationToken).ConfigureAwait(false);
        NoticeVersionRow? read = null;
        if (command.Action == ConsentAction.Granted)
        {
            var reading = await ReadAsync(notice, command.Reading, cancellationToken).ConfigureAwait(false);
            if (reading.Error is { } refused)
            {
                return refused;
            }

            read = reading.Value;
        }

        if (await MyPrivacyNotices.LockAsync(context, employee, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var events = await MyPrivacyNotices.ConsentEventsAsync(context, employee, notice?.Id, cancellationToken).ConfigureAwait(false);
        var before = MyPrivacyNotices.Consent(events, purpose);
        switch (Consents.Decide(MyPrivacyNotices.Facts(events), purpose, command.Action))
        {
            case ConsentDecision.Unchanged:
                return new ChangedConsent(before, Created: false);
            case ConsentDecision.Record:
                break;
            default:
                throw new InvalidOperationException("The validator admitted a purpose that cannot be granted or revoked.");
        }

        // A revocation ends the last grant: it is recorded against what was consented to.
        var (versionId, contentSha256) = read is not null
            ? (read.Id, read.ContentSha256)
            : events.Where(row => row.Purpose == command.Purpose && row.Action == nameof(ConsentAction.Granted)).MaxBy(static row => row.LedgerSeq) is { } grant
                ? (grant.PrivacyNoticeVersionId ?? throw new InvalidOperationException("A grant always refers to its version of the full notice."), grant.ContentSha256)
                : throw new InvalidOperationException("A consent granted has a grant to revoke.");
        var row = MyPrivacyNotices.Event(command.Person, employee, command.Purpose, command.Action.ToString(), versionId, contentSha256, now);
        await MyPrivacyNotices.RecordAsync(context, ledger, row, employer, cancellationToken).ConfigureAwait(false);
        var after = MyPrivacyNotices.Consent([.. events, row], purpose);

        // IAuditTrail: last, after the fact chained for the worker; it keeps the IP of the person for a year (SEC-045).
        await audit.RecordAsync(
            new AuditRecord(
                command.Action == ConsentAction.Granted ? MyPrivacyNotices.ConsentGranted : MyPrivacyNotices.ConsentRevoked, MyPrivacyNotices.ConsentEntity, row.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("purpose", null, AgreementRules.Text(command.Purpose)),
                    AuditChange.Plain("privacyNoticeVersionId", null, AgreementRules.Text(versionId.ToString("D"))),
                    AuditChange.Plain("contentSha256", null, AgreementRules.Text(AgreementRules.Hex(contentSha256))),
                    AuditChange.Plain("granted", JsonValue.Create(before.Granted), JsonValue.Create(after.Granted)),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return new ChangedConsent(after, Created: true);
    }

    /// <summary>The version of the full notice in force of the employer the person read, checked against what they sent.</summary>
    private async Task<Result<NoticeVersionRow>> ReadAsync(PrivacyNotice? notice, NoticeReadingDraft? reading, CancellationToken cancellationToken)
    {
        var draft = reading ?? throw new InvalidOperationException("The validator admitted a grant without a body.");
        var seen = DpaRules.Hash(draft.ContentSha256) ?? throw new InvalidOperationException("The validator admitted a grant without a valid contentSha256.");
        var versionId = draft.VersionId ?? throw new InvalidOperationException("The validator admitted a grant without a version.");
        var versions = notice is null ? [] : await MyPrivacyNotices.VersionsAsync(context, notice.Id, cancellationToken).ConfigureAwait(false);
        if (!versions.Any(static row => row.Kind == MyPrivacyNotices.FullKind && row.Status == MyPrivacyNotices.InForce))
        {
            return Error.Conflict(
                MyPrivacyNotices.PrivacyNoticeNotPublished, "Tu empresa aún no publica su aviso de privacidad integral: podrás otorgar consentimientos cuando lo haga.");
        }

        if (versions.SingleOrDefault(row => row.Id == versionId) is not { } version)
        {
            return PrivacyNoticeRules.VersionNotFound();
        }

        if (version.Kind != MyPrivacyNotices.FullKind || version.Status != MyPrivacyNotices.InForce)
        {
            return Error.Conflict(
                AgreementRules.InvalidStateTransition, "Esa no es la versión vigente del aviso de privacidad integral: vuelve a consultarlo antes de otorgar el consentimiento.");
        }

        return CryptographicOperations.FixedTimeEquals(seen, version.ContentSha256) ? version : MyPrivacyNotices.ContentMismatch();
    }
}

/// <summary>The columns of a version of a privacy notice that the reads and the checks of the person use: never its text, which only its document reads.</summary>
internal sealed record NoticeVersionRow(
    Guid Id, string Kind, int VersionNumber, string Status, bool IsSubstantial, DateTime PublishedAtUtc, UserId PublishedByUserId, byte[] ContentSha256);
