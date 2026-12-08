using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Compliance.Auditing;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.Modules.Compliance.Dpa;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Compliance.Agreements;

/// <summary>The agreement of the person (07: <c>GET /me/agreement</c>).</summary>
/// <param name="Person">The caller.</param>
internal sealed record GetMyAgreementQuery(UserId Person) : IQuery<MyAgreementView>;

/// <summary>The person accepts or declines the version of the agreement pending for them (07: <c>POST /me/agreement/accept</c> and <c>/decline</c>).</summary>
/// <param name="Person">The caller.</param>
/// <param name="Action">What they do.</param>
/// <param name="Answer">The version shown and the hash of its text.</param>
internal sealed record AnswerAgreementCommand(UserId Person, AgreementAction Action, AgreementAnswerDraft Answer) : ICommand<AgreementActView>;

/// <summary>A version of the agreement the person accepted or has pending, with its exact text (07: <c>GET /me/agreement/versions/{versionId}/document</c>).</summary>
/// <param name="Person">The caller.</param>
/// <param name="VersionId">The version.</param>
internal sealed record GetMyAgreementDocumentQuery(UserId Person, Guid VersionId) : IQuery<AgreementDocument>;

/// <summary>What the routes of the person share: who they are in the tenant, the agreement of their employer and their acts.</summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 20f-1): the agreement of the person is the one of the employer of their labour relation in force today in the zone of reference of
/// the country, the one hired last when they have several at once (<see cref="IOrganizationQueries.GetEmployersInForceAsync"/>): 07 has one
/// <c>/me/agreement</c>, and a person with two employers at once answers the agreement of the newest one first. Without a relation in force today (not hired
/// yet or terminated), there is no agreement to answer (404); what they accepted can still be downloaded.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 20f-1): the standing is calculated from their acts and the versions when it is read, as the projection keeps it
/// (<see cref="AgreementStandings.Of"/>): right after a publication the person already sees the version pending, before the projection follows it.
/// </para>
/// </remarks>
internal static class MyAgreements
{
    /// <summary>The action of 06 ENT-AuditEntry for an acceptance of the person.</summary>
    public const string AgreementAccepted = nameof(AgreementAccepted);

    /// <summary>The action of 06 ENT-AuditEntry for a decline of the person.</summary>
    public const string AgreementDeclined = nameof(AgreementDeclined);

    /// <summary>
    /// 07 §1.3: the <c>contentSha256</c> sent is not that of the version (what the person read is not what would be recorded), as
    /// <c>CorrectionContentMismatch</c> and <c>DpaContentMismatch</c>.
    /// </summary>
    public const string AgreementContentMismatch = nameof(AgreementContentMismatch);

    /// <summary>The entity of the audit log of an act.</summary>
    public const string AcceptanceEntity = nameof(AgreementAcceptance);

    /// <summary>The kind of actor of an act of the person (06 §1.4 block <c>[E]</c>; the check of <c>compl.AgreementAcceptance</c>).</summary>
    public const string UserActor = "User";

    public static Error NoRelation() =>
        Error.NotFound(ErrorCodes.NotFound, "No tienes una relación laboral vigente en esta organización, así que no hay convenio que consultar.");

    public static Error VersionNotFound() => Error.NotFound(ErrorCodes.NotFound, "La versión del convenio no existe.");

    /// <summary>The employer of the agreement of the person now, or null when they are not a worker of the tenant or have no relation in force today.</summary>
    public static async Task<(EmployeeId Employee, Guid Employer)?> PlaceAsync(
        ITenantMembers members, IOrganizationQueries organization, UserId person, Instant now, CancellationToken cancellationToken)
    {
        if (await members.GetEmployeeAsync(person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return null;
        }

        var employers = await organization.GetEmployersInForceAsync(employee, now, cancellationToken).ConfigureAwait(false);
        return employers.Count == 0 ? null : (employee, employers[0]);
    }

    /// <summary>The acts of the person on the versions of an agreement, as the domain reads them.</summary>
    public static async Task<List<(AgreementAct Act, AgreementAcceptance Row)>> ActsAsync(
        ComplianceDbContext context, EmployeeId employee, IReadOnlyDictionary<Guid, TimeRecordingAgreementVersion> versions, CancellationToken cancellationToken)
    {
        var ids = versions.Keys.ToList();
        var rows = await context.AgreementAcceptances.AsNoTracking()
            .Where(act => act.EmployeeId == employee && ids.Contains(act.AgreementVersionId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(row => (Act(row, versions[row.AgreementVersionId].VersionNumber), row))];
    }

    public static AgreementAct Act(AgreementAcceptance row, int versionNumber) =>
        new(row.AgreementVersionId, versionNumber, Enum.Parse<AgreementAction>(row.Action), AgreementStandingRows.Instant(row.RecordedAtUtc));

    public static AgreementDocument Document(TimeRecordingAgreementVersion version) => new(
        version.Id, version.VersionNumber, version.IsSubstantial, AgreementRules.Instant(version.PublishedAtUtc), version.ContentMarkdown, AgreementRules.Hex(version.ContentSha256));

    /// <summary>The instant of the server to the millisecond, as <c>datetime2(3)</c> keeps it: what is recorded is what is answered.</summary>
    public static DateTime Milliseconds(DateTimeOffset now) =>
        new(now.UtcDateTime.Ticks - (now.UtcDateTime.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
}

/// <summary>
/// The agreement of the employer of the person, their standing, the version they accepted last and the one pending with its exact text (UX-003). A person
/// who is not a worker of the tenant, or has no labour relation in force today, gets 404.
/// </summary>
internal sealed class GetMyAgreementHandler(ComplianceDbContext context, ITenantMembers members, IOrganizationQueries organization, TimeProvider timeProvider)
    : IQueryHandler<GetMyAgreementQuery, MyAgreementView>
{
    public async Task<Result<MyAgreementView>> Handle(GetMyAgreementQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var now = Instant.FromDateTimeOffset(timeProvider.GetUtcNow());
        if (await MyAgreements.PlaceAsync(members, organization, query.Person, now, cancellationToken).ConfigureAwait(false) is not var (employee, employer))
        {
            return MyAgreements.NoRelation();
        }

        var agreement = await context.Agreements.AsNoTracking().SingleOrDefaultAsync(row => row.EmployerId == employer, cancellationToken).ConfigureAwait(false);
        if (agreement is null)
        {
            return new MyAgreementView(employer, null, null, nameof(EmployeeAgreementStatus.WithoutAgreement), null, null);
        }

        var versions = await context.AgreementVersions.AsNoTracking().Where(version => version.AgreementId == agreement.Id)
            .ToDictionaryAsync(static version => version.Id, cancellationToken)
            .ConfigureAwait(false);
        var acts = await MyAgreements.ActsAsync(context, employee, versions, cancellationToken).ConfigureAwait(false);
        var standing = AgreementStandings.Of([.. acts.Select(static act => act.Act)], [.. versions.Values.Select(AgreementStandingRows.Published)]);

        MyAcceptedVersion? accepted = null;
        if (standing.AcceptedVersion is { } acceptedId)
        {
            var row = acts.Where(act => act.Act.Action == AgreementAction.Accepted && act.Act.VersionId == acceptedId).MaxBy(static act => act.Act.At).Row;
            var version = versions[acceptedId];
            accepted = new MyAcceptedVersion(
                version.Id, version.VersionNumber, AgreementRules.Instant(row.RecordedAtUtc), row.Channel, AgreementRules.Hex(version.ContentSha256));
        }

        var pending = standing.PendingVersion is { } shown ? MyAgreements.Document(versions[shown.Id]) : null;
        return new MyAgreementView(employer, agreement.Id, agreement.Title, standing.Status.ToString(), accepted, pending);
    }
}

internal sealed class AnswerAgreementValidator : IValidator<AnswerAgreementCommand>
{
    public IReadOnlyList<Error> Validate(AnswerAgreementCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Answer.VersionId is null)
        {
            errors.Add(AgreementRules.Invalid("versionId", "Falta la versión del convenio que leíste."));
        }

        if (DpaRules.Hash(instance.Answer.ContentSha256) is null)
        {
            errors.Add(AgreementRules.Invalid("contentSha256", "El hash del convenio que leíste son 64 caracteres hexadecimales."));
        }

        return errors;
    }
}

/// <summary>
/// Records the act of the person on the version pending (RN-189, D15) with the evidence of RN-161: who, the trusted time, the IP committed with HMAC
/// (ADR-004; the audit entry keeps the IP for a year with the same salt) and the hash of the exact text accepted. In one transaction: the row of
/// <c>compl.AgreementAcceptance</c>, its entry <c>AgreementAccepted</c> in the chain of the worker (the decline too, with <c>body.action</c>), the row of the
/// person in the projection, <see cref="AgreementAcceptedV1"/> in the outbox and the audit entry.
/// </summary>
/// <remarks>
/// <para>
/// It locks the row of the agreement (<c>UPDLOCK, HOLDLOCK</c>) before it reads the versions and the acts, as the projector does: a publication, a retirement
/// or another act on the same agreement waits, so the standing decided is the one written.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 20f-1): the channel is <c>Web</c>, with no device (the app comes with BLK-F1-012 and will send its device). No reauthentication is
/// asked: 03 has no key of policy for the agreement as it has <c>Correction.reauth_on_accept</c> (UX-003: "si la política la exige"), so
/// <c>ReauthAtUtc</c> stays null.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 20f-1): the version shown must be the one pending (409 <c>InvalidStateTransition</c> otherwise) and its hash the one sent (409
/// <c>AgreementContentMismatch</c>); a version of an agreement that is not that of the person is 404, as one of another tenant.
/// </para>
/// </remarks>
internal sealed class AnswerAgreementHandler(
    ComplianceDbContext context,
    ITenantMembers members,
    IOrganizationQueries organization,
    AgreementStandingProjector projector,
    IIntegrityLedger ledger,
    IOutbox outbox,
    IAuditTrail audit,
    IAuditActorAccessor actor,
    TimeProvider timeProvider)
    : ICommandHandler<AnswerAgreementCommand, AgreementActView>
{
    private static readonly string Channel = nameof(AgreementChannel.Web);

    public async Task<Result<AgreementActView>> Handle(AnswerAgreementCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var seen = DpaRules.Hash(command.Answer.ContentSha256) ?? throw new InvalidOperationException("The validator admitted an answer without a valid contentSha256.");
        var versionId = command.Answer.VersionId ?? throw new InvalidOperationException("The validator admitted an answer without a version.");
        var now = timeProvider.GetUtcNow();
        if (await MyAgreements.PlaceAsync(members, organization, command.Person, Instant.FromDateTimeOffset(now), cancellationToken).ConfigureAwait(false)
            is not var (employee, employer))
        {
            return MyAgreements.NoRelation();
        }

        var agreementId = await context.Agreements.AsNoTracking().Where(row => row.EmployerId == employer).Select(static row => (Guid?)row.Id)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (agreementId is null)
        {
            return MyAgreements.VersionNotFound();
        }

        var agreement = await context.Agreements
            .FromSql($"SELECT * FROM [compl].[TimeRecordingAgreement] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {agreementId.Value}")
            .AsNoTracking()
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        var versions = await context.AgreementVersions.AsNoTracking().Where(version => version.AgreementId == agreement.Id)
            .ToDictionaryAsync(static version => version.Id, cancellationToken)
            .ConfigureAwait(false);
        if (!versions.TryGetValue(versionId, out var version))
        {
            return MyAgreements.VersionNotFound();
        }

        var acts = (await MyAgreements.ActsAsync(context, employee, versions, cancellationToken).ConfigureAwait(false)).Select(static act => act.Act).ToList();
        var published = versions.Values.Select(AgreementStandingRows.Published).ToList();
        var before = AgreementStandings.Of(acts, published);
        switch (AgreementStandings.Decide(before, command.Action, AgreementChannel.Web, versionId))
        {
            case AgreementRefusal.None:
                break;
            case AgreementRefusal.NothingPending:
                return Error.Conflict(AgreementRules.InvalidStateTransition, "No tienes una versión del convenio por responder.");
            case AgreementRefusal.NotThePendingVersion:
                return Error.Conflict(
                    AgreementRules.InvalidStateTransition, "Esa no es la versión del convenio que tienes pendiente: vuelve a consultar la vigente antes de responder.");
            case AgreementRefusal.AlreadyDeclined:
                return Error.Conflict(AgreementRules.InvalidStateTransition, "Ya declinaste esta versión del convenio. Puedes aceptarla cuando quieras.");
            default:
                throw new InvalidOperationException("The person answers by themselves on the web: every act of theirs fits the channel.");
        }

        if (!CryptographicOperations.FixedTimeEquals(seen, version.ContentSha256))
        {
            return Error.Conflict(
                MyAgreements.AgreementContentMismatch, "El convenio que leíste no es el de esta versión: vuelve a consultarlo antes de responder.");
        }

        var recordedAt = MyAgreements.Milliseconds(now);
        var salt = RandomNumberGenerator.GetBytes(AuditTrail.IpSaltLength);
        var act = new AgreementAcceptance
        {
            Id = Guid.CreateVersion7(now),
            EmployeeId = employee,
            AgreementVersionId = version.Id,
            Action = command.Action.ToString(),
            Channel = Channel,
            ContentSha256 = [.. version.ContentSha256],
            DeviceId = null,
            IpCommitment = actor.Current.IpAddress is { } address ? AuditTrail.Commit(salt, address) : null,
            ReauthAtUtc = null,
            RecordedAtUtc = recordedAt,
            ActorUserId = command.Person,
            ActorKind = MyAgreements.UserActor,
        };

        // 05 §5.5: the act and its entry in the chain of the worker commit together or not at all.
        var entry = await ledger.AppendAsync(new LedgerFact(employee, employer, LedgerEntryTypes.AgreementAccepted, act.Id, Body(act)), cancellationToken)
            .ConfigureAwait(false);
        act.LedgerSeq = entry.Seq;
        context.AgreementAcceptances.Add(act);
        var after = AgreementStandings.Of([.. acts, MyAgreements.Act(act, version.VersionNumber)], published);
        await projector.WriteAsync(employee, employer, after, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(new AgreementAcceptedV1(
            version.Id,
            agreement.Id,
            employer,
            employee.Value,
            command.Action == AgreementAction.Accepted ? AgreementActionCode.Accepted : AgreementActionCode.Declined));

        // IAuditTrail: last, after the fact chained for the worker, with the salt of the commitment of the act (RN-161).
        await audit.RecordAsync(
            new AuditRecord(
                command.Action == AgreementAction.Accepted ? MyAgreements.AgreementAccepted : MyAgreements.AgreementDeclined,
                MyAgreements.AcceptanceEntity,
                act.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("agreementVersionId", null, AgreementRules.Text(version.Id.ToString("D"))),
                    AuditChange.Plain("versionNumber", null, JsonValue.Create(version.VersionNumber)),
                    AuditChange.Plain("channel", null, AgreementRules.Text(Channel)),
                    AuditChange.Plain("contentSha256", null, AgreementRules.Text(AgreementRules.Hex(version.ContentSha256))),
                    AuditChange.Plain("status", AgreementRules.Text(before.Status.ToString()), AgreementRules.Text(after.Status.ToString())),
                ],
                IpSalt = salt,
            },
            cancellationToken).ConfigureAwait(false);
        return new AgreementActView(
            act.Id, version.Id, version.VersionNumber, act.Action, act.Channel, AgreementRules.Instant(recordedAt), after.Status.ToString());
    }

    /// <summary>
    /// The body of <c>AgreementAccepted</c> (06 §5.3): <c>agreementVersionId</c>, <c>action</c>, <c>channel</c>, <c>contentSha256</c>, <c>evidenceSha256</c>
    /// (the hash of the scanned paper, null until the attachments of BLK-F2-010 exist), <c>deviceId</c> and <c>ipCommitment</c>; bytes in Base64Url.
    /// </summary>
    /// <remarks>
    /// The reference that HR writes (<c>ExternalReference</c>) is free text and never enters the chain, not even as its hash, which could be guessed: see
    /// the <c>SUPUESTO</c> of <see cref="RecordAgreementAcceptanceHandler"/>.
    /// </remarks>
    internal static JsonObject Body(AgreementAcceptance act) => new()
    {
        ["agreementVersionId"] = act.AgreementVersionId.ToString("D"),
        ["action"] = act.Action,
        ["channel"] = act.Channel,
        ["contentSha256"] = Base64Url.EncodeToString(act.ContentSha256),
        ["evidenceSha256"] = null,
        ["deviceId"] = act.DeviceId?.ToString("D"),
        ["ipCommitment"] = act.IpCommitment is { } commitment ? Base64Url.EncodeToString(commitment) : null,
    };
}

/// <summary>
/// The exact text of a version the person accepted, by any channel and of any of their employers, or of the one pending for them now: what they can
/// download "cuando quieras" (UX-003, RF-ADM-013). Any other version, or one of another tenant, is 404.
/// </summary>
internal sealed class GetMyAgreementDocumentHandler(ComplianceDbContext context, ITenantMembers members, IOrganizationQueries organization, TimeProvider timeProvider)
    : IQueryHandler<GetMyAgreementDocumentQuery, AgreementDocument>
{
    private static readonly string Accepted = nameof(AgreementAction.Accepted);

    public async Task<Result<AgreementDocument>> Handle(GetMyAgreementDocumentQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return MyAgreements.VersionNotFound();
        }

        var version = await context.AgreementVersions.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.VersionId, cancellationToken).ConfigureAwait(false);
        if (version is null)
        {
            return MyAgreements.VersionNotFound();
        }

        if (await context.AgreementAcceptances.AsNoTracking()
                .AnyAsync(act => act.EmployeeId == employee && act.AgreementVersionId == version.Id && act.Action == Accepted, cancellationToken)
                .ConfigureAwait(false))
        {
            return MyAgreements.Document(version);
        }

        var now = Instant.FromDateTimeOffset(timeProvider.GetUtcNow());
        if (await MyAgreements.PlaceAsync(members, organization, query.Person, now, cancellationToken).ConfigureAwait(false) is not var (_, employer)
            || !await context.Agreements.AsNoTracking().AnyAsync(row => row.Id == version.AgreementId && row.EmployerId == employer, cancellationToken).ConfigureAwait(false))
        {
            return MyAgreements.VersionNotFound();
        }

        var versions = await context.AgreementVersions.AsNoTracking().Where(row => row.AgreementId == version.AgreementId)
            .ToDictionaryAsync(static row => row.Id, cancellationToken)
            .ConfigureAwait(false);
        var acts = await MyAgreements.ActsAsync(context, employee, versions, cancellationToken).ConfigureAwait(false);
        var standing = AgreementStandings.Of([.. acts.Select(static act => act.Act)], [.. versions.Values.Select(AgreementStandingRows.Published)]);
        return standing.PendingVersion?.Id == version.Id ? MyAgreements.Document(version) : MyAgreements.VersionNotFound();
    }
}
