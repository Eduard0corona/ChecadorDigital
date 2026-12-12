using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Compliance.Auditing;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Dpa;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Compliance.Agreements;

/// <summary>
/// HR registers that a worker accepted the version of the agreement pending for them on paper, by a clause of the collective labour contract or by the
/// internal regulation (07: <c>POST /employees/{employeeId}/agreement-acceptances</c>, "HR"; RN-189).
/// </summary>
/// <param name="Person">The caller, who registers it.</param>
/// <param name="Scope">The scope of the caller for <c>Agreement.RecordAcceptance</c>.</param>
/// <param name="EmployeeId">The worker who accepted.</param>
/// <param name="Draft">The version, the channel, the reference of the evidence and the hash of the text accepted.</param>
internal sealed record RecordAgreementAcceptanceCommand(UserId Person, EmployeeScope Scope, Guid EmployeeId, AgreementAcceptanceDraft Draft)
    : ICommand<AgreementActView>;

/// <summary>What the registration of HR shares with its validator.</summary>
internal static class AgreementAcceptances
{
    /// <summary>The action of 06 ENT-AuditEntry for an acceptance registered by HR.</summary>
    public const string AgreementAcceptanceRecorded = nameof(AgreementAcceptanceRecorded);

    /// <summary>The length of <c>ExternalReference</c> (06 ENT-AgreementAcceptance: <c>nvc(200)</c>).</summary>
    public const int ReferenceLength = 200;

    private static readonly AgreementChannel[] RegisteredByHr = [AgreementChannel.Paper, AgreementChannel.Cct, AgreementChannel.InternalRegulation];

    public static Error EmployeeNotFound() => Error.NotFound(ErrorCodes.NotFound, "El trabajador no existe o no está a tu alcance.");

    /// <summary>The channel HR registers, written exactly as its name; null for any other (the app and the web are for the person).</summary>
    public static AgreementChannel? ChannelOf(string? channel)
    {
        foreach (var candidate in RegisteredByHr)
        {
            if (string.Equals(candidate.ToString(), channel, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// The reference as it is kept: without spaces at the ends and in NFC, so the same text always has the same hash; null when it is blank, longer than
    /// <see cref="ReferenceLength"/> or has control characters (it goes in one line).
    /// </summary>
    public static string? Reference(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        var canonical = reference.Trim().Normalize(NormalizationForm.FormC);
        return canonical.Length <= ReferenceLength && !canonical.Any(char.IsControl) ? canonical : null;
    }
}

internal sealed class RecordAgreementAcceptanceValidator : IValidator<RecordAgreementAcceptanceCommand>
{
    public IReadOnlyList<Error> Validate(RecordAgreementAcceptanceCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var draft = instance.Draft;
        List<Error> errors = [];
        if (draft.VersionId is null)
        {
            errors.Add(AgreementRules.Invalid("versionId", "Falta la versión del convenio que aceptó el trabajador."));
        }

        if (AgreementAcceptances.ChannelOf(draft.Channel) is null)
        {
            errors.Add(AgreementRules.Invalid(
                "channel",
                "El canal es Paper (papel firmado), Cct (cláusula del contrato colectivo) o InternalRegulation (reglamento interior de trabajo). En la app "
                + "o en el portal acepta el propio trabajador."));
        }

        if (string.IsNullOrWhiteSpace(draft.ExternalReference))
        {
            errors.Add(AgreementRules.Invalid(
                "externalReference", "Falta la referencia: la cláusula del contrato colectivo o del reglamento, o el papel firmado y dónde se archiva."));
        }
        else if (AgreementAcceptances.Reference(draft.ExternalReference) is null)
        {
            errors.Add(AgreementRules.Invalid(
                "externalReference",
                string.Create(
                    CultureInfo.InvariantCulture, $"La referencia va en una sola línea y tiene a lo más {AgreementAcceptances.ReferenceLength} caracteres.")));
        }

        if (DpaRules.Hash(draft.ContentSha256) is null)
        {
            errors.Add(AgreementRules.Invalid("contentSha256", "El hash del convenio que aceptó el trabajador son 64 caracteres hexadecimales."));
        }

        return errors;
    }
}

/// <summary>
/// Records the acceptance that HR registers for a worker (RN-189: "Registrar aceptación en papel, CCT o RIT · RH · documento escaneado o referencia ·
/// <c>Accepted</c> (canal registrado)"), with the same evidence as an act of the person and in one transaction: the row of
/// <c>compl.AgreementAcceptance</c> with the channel and the reference, its entry <c>AgreementAccepted</c> in the chain of the worker, the row of the worker
/// in the projection, <see cref="AgreementAcceptedV1"/> in the outbox and the audit entry, whose IP and salt reproduce the commitment of the address of HR.
/// </summary>
/// <remarks>
/// <para>
/// It locks the row of the agreement (<c>UPDLOCK, HOLDLOCK</c>) before it reads the versions and the acts, as the act of the person and the projector do:
/// an act of the person, another registration, a publication or a retirement of the same agreement waits.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 20g): the scanned paper (<c>EvidenceAttachmentId</c>) waits for the attachments of BLK-F2-010 and the upload of files (9f-2), as
/// the evidence of a resolution (decision <c>PA-019-2</c> of the owner): until then every channel carries its reference in text
/// (<c>ExternalReference</c>, the clause of the CCT or the regulation, or the paper signed and where it is kept), kept in the append-only row as 06
/// ENT-AgreementAcceptance has it. Nothing of the reference enters the chain: <c>evidenceSha256</c> is the hash of the scan (06 §5.3) and stays null, since
/// the hash of a short free text that may name someone could be guessed from the chain and its WORM sheets (06 §5.3: free text only as commitments;
/// ADR-004), and a salted commitment needs its salt where the retention can suppress it, which <c>compl</c> does not have for this text (the notes of
/// TimeTracking do). The reference rests on the append-only row (<c>DENY UPDATE, DELETE</c> and its trigger) and on the audit entry, as a personal value.
/// When the attachments exist, the paper will carry its scan and its hash.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 20g): HR registers only the version pending for the worker (the rule of <see cref="AgreementStandings.Decide"/>) and sends the
/// hash of the text the paper carries (409 <c>AgreementContentMismatch</c> otherwise), as the person does: what is recorded is the exact text. The
/// acceptance counts from when it is registered (the trusted time of the server); 06 has no date of signature, which would let a record be dated back.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 20g): the worker must have a labour relation in force today with the employer of the agreement (409
/// <c>InvalidStateTransition</c> otherwise): with several employers at once, HR registers the agreement of each one. A worker who does not exist or is out
/// of the scope of the caller is 404, as one of another tenant.
/// </para>
/// </remarks>
internal sealed class RecordAgreementAcceptanceHandler(
    ComplianceDbContext context,
    IOrganizationQueries organization,
    IEmployeeScopeFilter scopeFilter,
    AgreementStandingProjector projector,
    IIntegrityLedger ledger,
    IOutbox outbox,
    IAuditTrail audit,
    IAuditActorAccessor actor,
    TimeProvider timeProvider)
    : ICommandHandler<RecordAgreementAcceptanceCommand, AgreementActView>
{
    public async Task<Result<AgreementActView>> Handle(RecordAgreementAcceptanceCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var seen = DpaRules.Hash(draft.ContentSha256) ?? throw new InvalidOperationException("The validator admitted a registration without a valid contentSha256.");
        var versionId = draft.VersionId ?? throw new InvalidOperationException("The validator admitted a registration without a version.");
        var channel = AgreementAcceptances.ChannelOf(draft.Channel) ?? throw new InvalidOperationException("The validator admitted a channel of the person.");
        var reference = AgreementAcceptances.Reference(draft.ExternalReference)
            ?? throw new InvalidOperationException("The validator admitted a registration without a valid reference.");
        if (command.EmployeeId == Guid.Empty)
        {
            return AgreementAcceptances.EmployeeNotFound();
        }

        var employee = EmployeeId.From(command.EmployeeId);
        if (!await organization.EmployeeExistsAsync(employee, cancellationToken).ConfigureAwait(false)
            || !await scopeFilter.ContainsAsync(command.Scope, employee, cancellationToken).ConfigureAwait(false))
        {
            return AgreementAcceptances.EmployeeNotFound();
        }

        var agreementId = await context.AgreementVersions.AsNoTracking().Where(version => version.Id == versionId).Select(static version => (Guid?)version.AgreementId)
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
        var now = timeProvider.GetUtcNow();
        var employers = await organization.GetEmployersInForceAsync(employee, Instant.FromDateTimeOffset(now), cancellationToken).ConfigureAwait(false);
        if (!employers.Contains(agreement.EmployerId))
        {
            return Error.Conflict(
                AgreementRules.InvalidStateTransition, "El trabajador no tiene una relación laboral vigente con la razón social de este convenio.");
        }

        // Only the columns the standing and the evidence read: the text of a version is not loaded to register an acceptance.
        var versions = await context.AgreementVersions.AsNoTracking()
            .Where(version => version.AgreementId == agreement.Id)
            .Select(static version => new { version.Id, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc, version.ContentSha256 })
            .ToDictionaryAsync(static version => version.Id, cancellationToken)
            .ConfigureAwait(false);
        var version = versions[versionId];
        var ids = versions.Keys.ToList();
        var rows = await context.AgreementAcceptances.AsNoTracking()
            .Where(act => act.EmployeeId == employee && ids.Contains(act.AgreementVersionId))
            .Select(static act => new { act.AgreementVersionId, act.Action, act.RecordedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<AgreementAct> acts =
        [
            .. rows.Select(row => new AgreementAct(
                row.AgreementVersionId, versions[row.AgreementVersionId].VersionNumber, Enum.Parse<AgreementAction>(row.Action), AgreementStandingRows.Instant(row.RecordedAtUtc))),
        ];
        List<PublishedVersion> published =
        [
            .. versions.Values.Select(static row => new PublishedVersion(
                row.Id, row.VersionNumber, Enum.Parse<DocumentVersionStatus>(row.Status), row.IsSubstantial, AgreementStandingRows.Instant(row.PublishedAtUtc))),
        ];
        var before = AgreementStandings.Of(acts, published);
        switch (AgreementStandings.Decide(before, AgreementAction.Accepted, channel, versionId))
        {
            case AgreementRefusal.None:
                break;
            case AgreementRefusal.NothingPending:
                return Error.Conflict(AgreementRules.InvalidStateTransition, "El trabajador no tiene una versión del convenio por aceptar.");
            case AgreementRefusal.NotThePendingVersion:
                return Error.Conflict(
                    AgreementRules.InvalidStateTransition,
                    "Esa no es la versión del convenio que el trabajador tiene pendiente: registra la versión vigente que firmó.");
            default:
                throw new InvalidOperationException("HR registers only acceptances, through its own channels: no other refusal applies.");
        }

        if (!CryptographicOperations.FixedTimeEquals(seen, version.ContentSha256))
        {
            return Error.Conflict(
                MyAgreements.AgreementContentMismatch, "El convenio que firmó el trabajador no es el de esta versión: el hash no coincide con su texto.");
        }

        var recordedAt = MyAgreements.Milliseconds(now);
        var salt = RandomNumberGenerator.GetBytes(AuditTrail.IpSaltLength);
        var act = new AgreementAcceptance
        {
            Id = Guid.CreateVersion7(now),
            EmployeeId = employee,
            AgreementVersionId = version.Id,
            Action = nameof(AgreementAction.Accepted),
            Channel = channel.ToString(),
            ContentSha256 = [.. version.ContentSha256],
            DeviceId = null,
            IpCommitment = actor.Current.IpAddress is { } address ? AuditTrail.Commit(salt, address) : null,
            ReauthAtUtc = null,
            EvidenceAttachmentId = null,
            ExternalReference = reference,
            RecordedAtUtc = recordedAt,
            ActorUserId = command.Person,
            ActorKind = MyAgreements.UserActor,
        };

        // 05 §5.5: the act and its entry in the chain of the worker commit together or not at all.
        var entry = await ledger.AppendAsync(
                new LedgerFact(employee, agreement.EmployerId, LedgerEntryTypes.AgreementAccepted, act.Id, AnswerAgreementHandler.Body(act)), cancellationToken)
            .ConfigureAwait(false);
        act.LedgerSeq = entry.Seq;
        context.AgreementAcceptances.Add(act);
        var after = AgreementStandings.Of([.. acts, new AgreementAct(version.Id, version.VersionNumber, AgreementAction.Accepted, AgreementStandingRows.Instant(recordedAt))], published);
        await projector.WriteAsync(employee, agreement.EmployerId, after, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(new AgreementAcceptedV1(version.Id, agreement.Id, agreement.EmployerId, employee.Value, AgreementActionCode.Accepted));

        // IAuditTrail: last, after the fact chained for the worker, with the salt of the commitment of the act (RN-161). The reference is free text written
        // by HR, so it goes as a personal value (only its digest), as any text that could name someone.
        await audit.RecordAsync(
            new AuditRecord(AgreementAcceptances.AgreementAcceptanceRecorded, MyAgreements.AcceptanceEntity, act.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("employeeId", null, AgreementRules.Text(employee.Value.ToString("D"))),
                    AuditChange.Plain("agreementVersionId", null, AgreementRules.Text(version.Id.ToString("D"))),
                    AuditChange.Plain("versionNumber", null, JsonValue.Create(version.VersionNumber)),
                    AuditChange.Plain("channel", null, AgreementRules.Text(act.Channel)),
                    AuditChange.Plain("contentSha256", null, AgreementRules.Text(AgreementRules.Hex(version.ContentSha256))),
                    AuditChange.Personal("externalReference", null, reference),
                    AuditChange.Plain("status", AgreementRules.Text(before.Status.ToString()), AgreementRules.Text(after.Status.ToString())),
                ],
                IpSalt = salt,
            },
            cancellationToken).ConfigureAwait(false);
        return new AgreementActView(
            act.Id, version.Id, version.VersionNumber, act.Action, act.Channel, AgreementRules.Instant(recordedAt), after.Status.ToString());
    }
}
