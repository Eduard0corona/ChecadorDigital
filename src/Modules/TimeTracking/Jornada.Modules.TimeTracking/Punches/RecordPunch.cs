using System.Net;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Platform.Contracts.Geography;
using Jornada.Modules.Platform.Contracts.Network;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// Records an online web punch of the person (05 §7.1, BLK-F1-006). The official time is the receipt by the server (RN-007), the key of idempotency is the
/// <c>clientPunchId</c> of the client, unique per tenant (RN-023).
/// </summary>
/// <param name="Person">The authenticated person; the worker is their employee record (<see cref="ITenantMembers.GetEmployeeAsync"/>).</param>
/// <param name="Submission">The request.</param>
/// <param name="Network">The address of the client and the <i>user-agent</i> of the browser (RF-MAR-016 CA1, SEC-020).</param>
internal sealed record RecordPunchCommand(UserId Person, PunchSubmission Submission, ClientNetwork Network) : ICommand<PunchOutcome>;

/// <summary>
/// What a web punch came to, each with the instant of the server when it answered. The three are a successful result, so what they keep commits with the
/// command: the endpoint answers an attempt and a conflict as <c>409</c>.
/// </summary>
internal abstract record PunchOutcome(Instant ServerInstant)
{
    /// <summary>A punch, as 07 answers it: a new one, or the original of a repeated key (RN-023 a).</summary>
    internal sealed record Recorded(PunchSummary Punch, bool Duplicate, Instant ServerInstant) : PunchOutcome(ServerInstant);

    /// <summary>
    /// An attributable attempt kept as a <c>PunchAttempt</c> instead of a punch (RF-MAR-001 CA3, RN-144): a new one, or the original of a repeated key.
    /// <paramref name="Message"/> tells the worker why and what to do (09 F-02).
    /// </summary>
    internal sealed record Attempted(PunchAttempt Attempt, string Message, Instant ServerInstant) : PunchOutcome(ServerInstant);

    /// <summary>The key was used by another worker, device or content (RN-023 b): kept as a <c>RejectedSubmission</c>, without a datum of the original.</summary>
    internal sealed record Conflicted(Instant ServerInstant) : PunchOutcome(ServerInstant);
}

/// <summary>The shape of the request (07 §4, <c>PunchEnvelope</c> of the web); never the values in the messages.</summary>
internal sealed class RecordPunchValidator : IValidator<RecordPunchCommand>
{
    public IReadOnlyList<Error> Validate(RecordPunchCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        var submission = instance.Submission;
        if (submission.Signature is not null)
        {
            errors.Add(Invalid("signature", "Este canal solo registra marcajes web sin firma; el sobre firmado de la app y del kiosco todavía no se recibe."));
        }

        // Null when the body leaves it out, whatever the type says (System.Text.Json does not enforce the annotations).
        if (submission.Envelope is not { } envelope)
        {
            errors.Add(Invalid("envelope", "Falta el sobre del marcaje."));
            return errors;
        }

        if (envelope.V != 1)
        {
            errors.Add(Invalid("envelope.v", "La versión del sobre no es válida."));
        }

        if (envelope.ClientPunchId == Guid.Empty)
        {
            errors.Add(Invalid("envelope.clientPunchId", "Falta el identificador del marcaje."));
        }

        if (envelope.Type is null || !PunchVocabulary.PunchTypes.Contains(envelope.Type, StringComparer.Ordinal))
        {
            errors.Add(Invalid("envelope.type", "El tipo de marcaje no es válido."));
        }

        if (envelope.BreakType is not null
            && (envelope.Type != PunchVocabulary.BreakStart || !PunchVocabulary.BreakTypes.Contains(envelope.BreakType, StringComparer.Ordinal)))
        {
            errors.Add(Invalid("envelope.breakType", "El tipo de pausa solo va en un inicio de pausa y debe ser uno de los del catálogo."));
        }

        if (WallClock(envelope.Time?.DeviceWallClock) is null)
        {
            errors.Add(Invalid(
                "envelope.time.deviceWallClock",
                "La hora del dispositivo debe ser una fecha y hora RFC 3339 con milisegundos y su desplazamiento, como 2027-01-15T09:02:30.000-06:00."));
        }

        if (envelope.CaptureTz is not { Length: > 0 and <= PunchVocabulary.TimeZoneMaxLength } zone || JornadaTzdb.Provider.GetZoneOrNull(zone) is null)
        {
            errors.Add(Invalid("envelope.captureTz", "La zona horaria debe ser un identificador IANA."));
        }

        // ASCII printable only: the column is varchar (06: vc(32)), and a character outside its code page would be stored changed, so the retry of the
        // same envelope would no longer match it (RN-023 a).
        if (envelope.AppVersion is { } appVersion
            && (appVersion.Length is 0 or > PunchVocabulary.AppVersionMaxLength || !appVersion.All(static c => c is >= ' ' and <= '~')))
        {
            errors.Add(Invalid("envelope.appVersion", "La versión del cliente debe tener de 1 a 32 caracteres ASCII imprimibles."));
        }

        if (envelope.Comment is { } comment && CommentError(comment) is { } commentError)
        {
            errors.Add(Invalid("envelope.comment", commentError));
        }

        // 07 LocationEvidence; the messages say what the field takes, never what came (PRV-015).
        if (envelope.Evidence?.Location is { } location)
        {
            _ = Reading(location, out var invalid);
            errors.AddRange(invalid.Select(static field => Invalid($"envelope.evidence.location.{field}", LocationMessages[field])));
        }

        return errors;
    }

    /// <summary>The reading of <paramref name="location"/> (<see cref="LocationReading.Parse"/>), or null with the fields that do not follow 07.</summary>
    internal static LocationReading? Reading(LocationEvidence location, out IReadOnlyList<string> invalid) =>
        LocationReading.Parse(location.Lat, location.Lon, location.AccuracyM, location.FixAt, location.Mocked, location.Approximate, out invalid);

    private static readonly Dictionary<string, string> LocationMessages = new(StringComparer.Ordinal)
    {
        ["lat"] = "La latitud debe ser un texto de hasta 2 dígitos, un punto y de 1 a 7 decimales, entre -90 y 90.",
        ["lon"] = "La longitud debe ser un texto de hasta 3 dígitos, un punto y de 1 a 7 decimales, entre -180 y 180.",
        ["accuracyM"] = "La precisión va de 0 a 100,000 metros.",
        ["fixAt"] = "La hora de la lectura debe ser un instante UTC con milisegundos, como 2027-01-15T15:01:55.000Z.",
    };

    /// <summary>
    /// What is wrong with the comment of the envelope (07: <c>maxLength: 280</c>), or null. Its 280 are UTF-16 code units, as the note of the worker counts
    /// its 1,000 (an emoji outside the basic plane counts two). A blank comment is refused instead of stored: a note keeps a text (06), and a client without a
    /// comment leaves it out or sends null. A lone surrogate has no UTF-8, so its commitment could not prove the text the note keeps.
    /// </summary>
    private static string? CommentError(string comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
        {
            return "El comentario está en blanco: escríbelo o quítalo.";
        }

        if (comment.Length > PunchNoteKinds.CommentMaxLength)
        {
            return "El comentario tiene más de 280 caracteres.";
        }

        return PunchNotes.IsWellFormed(comment) ? null : "El comentario tiene caracteres que no son válidos.";
    }

    /// <summary>
    /// The wall clock of the device in the one text form the column gives back (06: dto with milliseconds), or null otherwise: exactly three digits of
    /// fraction and the offset as <c>±HH:mm</c> (<c>2027-01-15T09:02:30.000-06:00</c>, as 07 writes it), and that parses and formats back to the same text.
    /// So each stored value stands for exactly one text of the envelope, and comparing the column compares the envelope (RN-023): a <c>Z</c> for
    /// <c>+00:00</c>, a <c>-00:00</c> or a fraction of another length are refused instead of stored as a value that would match a different text.
    /// The offset goes up to ±14:00 (a <see cref="DateTimeOffset"/>; RFC 3339 admits ±18:00) and the local year from 2 to 9998, so the instant always fits
    /// in a <see cref="DateTimeOffset"/>, in SQL Server and in NodaTime, and nothing here can throw.
    /// </summary>
    internal static DateTimeOffset? WallClock(string? text)
    {
        if (text is null || WallClockText.Parse(text) is not { Success: true } parsed || WallClockText.Format(parsed.Value) != text)
        {
            return null;
        }

        var value = parsed.Value;
        return Math.Abs(value.Offset.Seconds) > MaxOffsetSeconds || value.Year is < 2 or > 9998 ? null : value.ToDateTimeOffset();
    }

    /// <summary>
    /// The text a stored wall clock came from: <see cref="WallClock"/> accepts only the text this gives back, so it is the text of the envelope (the
    /// <c>deviceWallClock</c> of the entry <c>PunchRecorded</c>, 06 §5.3).
    /// </summary>
    internal static string FormatWallClock(DateTimeOffset value) => WallClockText.Format(OffsetDateTime.FromDateTimeOffset(value));

    private static readonly OffsetDateTimePattern WallClockText = OffsetDateTimePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fffo<+HH:mm>");

    private const int MaxOffsetSeconds = 14 * 3600;

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// The online punch path of 05 §7.1 for the web channel. A repeated key answers its original (RN-023), a punch or an attempt: the same worker, the same
/// device (none on the web) and the same envelope (<c>EnvelopeSha256</c>, the SHA-256 of its JCS) give the original; any difference gives
/// <c>ClientPunchIdConflict</c> without a single datum of the original, keeps the submission as a <c>RejectedSubmission</c> (RN-023 b, TST-094) and records
/// nothing else. Otherwise, in one transaction:
/// <list type="number">
/// <item>the locks of the key and of the worker (<see cref="PunchLocks"/>), and then the trusted time: the receipt by the server (RN-007);</item>
/// <item>the context of the day (<see cref="PunchDays"/>): employer, work site, mode, rule, zone, schedule and the values of the policies. A worker without
/// a labour relation in force gets an attempt <c>InactiveEmployment</c> (RN-144, RF-MAR-001 CA3), and one whose rule does not offer the browser in the
/// mode of the day an attempt <c>ChannelNotAllowed</c> (RF-VER-010, RN-141): the <c>PunchAttempt</c>, its entry <c>PunchAttemptRecorded</c> and the event
/// <c>PunchAttemptRecordedV1</c>, answered as <c>PunchNotRecorded</c> with its <c>attemptId</c>. A person without an employee record has no chain to keep
/// an attempt in: <c>PunchNotRecorded</c> without one;</item>
/// <item>the evaluators of the methods of the rule (<see cref="IMethodEvaluator"/>: <c>WebIp</c> from BLK-F1-007, <see cref="WebIpEvaluator"/>, and
/// <c>FreeLocation</c> from BLK-F1-010, <see cref="FreeLocationEvaluator"/>) and the result of the rule (<see cref="PunchVerification"/>). The reading of
/// the location of the envelope is used only when the rule asks for a location (RF-VER-001); otherwise it is dropped;</item>
/// <item>the synchronous signals: near duplicate (RN-023), sequence (RN-022, with the open workday of RN-005), clock skew (RN-008), an anonymizer behind an
/// address that failed <c>WebIp</c> (RF-VER-009 CA2, F12, with the local base of <see cref="IAnonymizerNetworks"/>), a simulated, coarse or approximate
/// location (RN-143, BLK-F1-010), and those of the registered detectors
/// (<see cref="IRiskSignalDetector"/>);</item>
/// <item>the initial status (RN-144): <c>Valid</c> or <c>UnderReview</c>, never discarded (D18);</item>
/// <item>the entry <c>PunchRecorded</c> of the chain of the worker, the canonical <c>Punch</c> with its <c>LedgerSeq</c>, its <c>PunchView</c>, the
/// <c>PunchNote</c> of its comment when the envelope has one (only its commitment is in the punch and in the entry), the <c>PunchNetwork</c> with the
/// address of the client, the <i>user-agent</i> and whether the address is of an anonymizer when the proxies said who called (RF-MAR-016 CA1; only the commitment of the address is in the punch and
/// in the entry, with the range it matched when the rule asked for <c>WebIp</c>), the <c>PunchLocation</c> with the reading encrypted when the rule asked
/// for a location (only its commitment is in the punch and in the entry; the punch keeps its municipality, whose zone is the zone of the capture: RN-001),
/// the <c>EmployeePunchState</c> of the worker, and the events
/// <c>PunchRecordedV1</c> and <c>WorkdayInputsChangedV1</c>. An attempt and a rejected submission do not keep the comment: only
/// the hash of their envelope, which covers it.</item>
/// </list>
/// </summary>
internal sealed class RecordPunchHandler(
    TimeTrackingDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IOrganizationQueries organization,
    ISchedulingQueries scheduling,
    IIntegrityLedger ledger,
    ICanonicalJson canonicalJson,
    IOutbox outbox,
    IAnonymizerNetworks anonymizers,
    IMunicipalityLocator municipalities,
    IFieldEncryptor encryptor,
    IEnumerable<IMethodEvaluator> evaluators,
    IEnumerable<IRiskSignalDetector> detectors,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<RecordPunchCommand, PunchOutcome>
{
    /// <summary>07 §1.3: the key was used by another worker, device or content.</summary>
    public const string ClientPunchIdConflict = PunchVocabulary.ClientPunchIdConflict;

    /// <summary>
    /// 07 §1.3 and §4 (<c>409 PunchNotRecorded</c> with its <c>reason</c> and its <c>attemptId</c>): attributable, but not a punch. <c>SUPUESTO:</c> without
    /// <c>attemptId</c> for a person without an employee record, which has no chain to keep the attempt in.
    /// </summary>
    public const string PunchNotRecorded = "PunchNotRecorded";

    /// <summary>07 §4: the name of the extension with the id of the attempt.</summary>
    public const string AttemptIdExtension = "attemptId";

    /// <summary>07 §4: no employee record, or no labour relation in force on the day of the punch (RF-MAR-001 CA3, RF-ADM-015 CA1).</summary>
    public const string InactiveEmployment = "InactiveEmployment";

    /// <summary>07 §4: the rule of verification, in the work mode of the day, does not offer this channel (RN-141, RF-VER-010 CA1).</summary>
    public const string ChannelNotAllowed = "ChannelNotAllowed";

    /// <summary>
    /// <c>SUPUESTO:</c> another punch with the same key or of the same worker held its lock for <see cref="PunchLocks.TimeoutMilliseconds"/>. Nothing is
    /// recorded, and the client sends the same envelope again (RN-023 answers it if the other one recorded it).
    /// </summary>
    public const string PunchBusy = "PunchBusy";

    public async Task<Result<PunchOutcome>> Handle(RecordPunchCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var envelope = command.Submission.Envelope!;

        if (await members.GetEmployeeAsync(command.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return Error.Conflict(PunchNotRecorded, InactiveMessage).WithReason(InactiveEmployment);
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A punch is of one tenant: the command runs with its tenant in scope.");
        if (!await PunchLocks.AcquireAsync(context, PunchLocks.Key(tenant, envelope.ClientPunchId), cancellationToken).ConfigureAwait(false)
            || !await PunchLocks.AcquireAsync(context, PunchLocks.Worker(tenant, employee), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(PunchBusy, "Tu marcaje no se registró porque otro marcaje tuyo se estaba registrando. Inténtalo de nuevo.");
        }

        // RN-007: online, the official time is the receipt by the server, to the millisecond the column keeps; the clock of the browser is only kept. It is
        // read with the locks held, so the punches of a worker are recorded in the order of their times.
        var now = clock.GetCurrentInstant();
        var receivedAt = new DateTime(now.ToDateTimeUtc().Ticks - (now.ToDateTimeUtc().Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
        var trustedAt = Instant.FromDateTimeUtc(receivedAt);
        var punch = new Punch
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            EmployeeId = employee,
            ClientPunchId = envelope.ClientPunchId,
            PunchType = envelope.Type!,
            BreakType = envelope.BreakType,
            Channel = PunchVocabulary.WebChannel,
            CapturedOffline = false,
            TrustedOccurredAtUtc = receivedAt,
            TrustedTimeSource = PunchVocabulary.ServerReceipt,
            ReceivedAtUtc = receivedAt,
            DeviceWallClock = RecordPunchValidator.WallClock(envelope.Time!.DeviceWallClock),
            TimeEvidenceStatus = PunchVocabulary.ServerObserved,
            CaptureTimeZone = envelope.CaptureTz!,
            RecordedByUserId = command.Person,
            AppVersion = envelope.AppVersion,
            RecordedAtUtc = receivedAt,
            EnvelopeSha256 = canonicalJson.Sha256(PunchLedger.WebEnvelope(envelope)),
        };

        // A retry answers the original even when the relation ended since (RN-023): the punch was recorded while it was in force. The lock of the key makes a
        // concurrent request with the same key wait here until the first one commits, so it finds it instead of chaining a second entry.
        if (await context.Punches.AsNoTracking().SingleOrDefaultAsync(row => row.ClientPunchId == envelope.ClientPunchId, cancellationToken).ConfigureAwait(false)
            is { } existing)
        {
            return SameEnvelope(existing, punch)
                ? new PunchOutcome.Recorded(await OriginalAsync(existing, cancellationToken).ConfigureAwait(false), Duplicate: true, now)
                : await RejectAsync(punch, now, cancellationToken).ConfigureAwait(false);
        }

        // The same for an attempt (06 ENT-PunchAttempt: "idempotente igual que Punch"): the retry answers the attempt, even if the worker could punch now.
        if (await context.PunchAttempts.AsNoTracking().SingleOrDefaultAsync(row => row.ClientPunchId == envelope.ClientPunchId, cancellationToken).ConfigureAwait(false)
            is { } attempted)
        {
            return attempted.EmployeeId == punch.EmployeeId && attempted.Channel == punch.Channel
                   && attempted.EnvelopeSha256.AsSpan().SequenceEqual(punch.EnvelopeSha256)
                ? new PunchOutcome.Attempted(attempted, await MessageOfAsync(attempted, cancellationToken).ConfigureAwait(false), now)
                : await RejectAsync(punch, now, cancellationToken).ConfigureAwait(false);
        }

        if (await PunchDays.ReadAsync(organization, scheduling, employee, trustedAt, cancellationToken).ConfigureAwait(false) is not { } day)
        {
            // Every worker has a relation from their hire; were there none, there is no employer to chain the attempt under, and nothing is kept.
            return await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false) is { } placements
                   && AttemptEmployer.Of(placements, trustedAt) is { } employer
                ? await AttemptAsync(punch, AttemptReason.InactiveEmployment, employer, InactiveMessage, now, cancellationToken).ConfigureAwait(false)
                : Error.Conflict(PunchNotRecorded, InactiveMessage).WithReason(InactiveEmployment);
        }

        // RN-141: the rule of the mode of the day decides the channels (RF-VER-010 CA2: the remote Monday of a hybrid worker, then the on-site Tuesday).
        if (!day.Allows(PunchChannel.Web))
        {
            return await AttemptAsync(
                punch, AttemptReason.ChannelNotAllowed, day.Where.EmployerId, ChannelMessage(day.Mode, day.Channels), now, cancellationToken).ConfigureAwait(false);
        }

        var state = await context.EmployeePunchStates.SingleOrDefaultAsync(row => row.EmployeeId == employee, cancellationToken).ConfigureAwait(false);

        // F12 (05 §7.6): whether the address is of a cloud, hosting, VPN or relay provider, from the local base (no call outside); the network of the punch
        // keeps it, and with an address that fails WebIp it is the signal AnonymizerIp (RF-VER-009 CA2).
        var anonymizer = command.Network.Address is { } client && await anonymizers.IsAnonymizerAsync(client, cancellationToken).ConfigureAwait(false);
        var reading = envelope.Evidence?.Location is { } sent ? RecordPunchValidator.Reading(sent, out _) : null;
        var path = await EvaluateAsync(
                employee,
                PunchCodes.TypeOf(punch.PunchType),
                trustedAt,
                punch.DeviceWallClock,
                day,
                state,
                command.Network.Address,
                anonymizer,
                reading,
                cancellationToken)
            .ConfigureAwait(false);

        punch.EmployerId = day.Where.EmployerId;
        punch.WorkSiteId = day.Where.WorkSiteId;
        punch.Folio = Folio.Of(punch.Id);
        punch.ClockSkewSeconds = SyncDetectors.ClockSkewSeconds(path.Facts.DeviceWallClock, trustedAt);
        punch.SyncDelaySeconds = 0;
        punch.IsCaptureTimeZoneInferred = false;
        punch.ReferenceTimeZone = day.ReferenceZone;
        punch.WorkMode = day.Mode.ToString();
        punch.VerificationOutcome = path.Verification.Outcome.ToString();
        punch.MethodResultsJson = path.Verification.Json(path.Geofence);
        punch.InitialStatus = path.Decision.Status.ToString();
        punch.InitialRiskScore = checked((short)path.Decision.RiskScore);
        punch.JustificationRequired = path.Decision.JustificationRequired;

        // 05 §13.3: the comment lives apart from the punch, in a note the retention can suppress; the punch and its entry keep only its commitment.
        var comment = envelope.Comment is { } text
            ? PunchNotes.New(PunchNoteKinds.PunchComment, employee, punch.Id, text, command.Person, receivedAt, timeProvider)
            : null;
        punch.CommentCommitment = comment?.Commitment;

        // 05 §7.6: the address in clear lives apart from the punch, in a row the retention deletes after a year (R-IP); the punch and its entry keep its
        // commitment, and the range it matched when the rule asked for WebIp.
        PunchNetwork? network = null;
        if (command.Network.Address is { } address)
        {
            network = PunchNetworks.New(punch.Id, address, command.Network.UserAgent, anonymizer, receivedAt);
            punch.IpCommitment = PunchNetworks.Commitment(network.IpSalt, address);
        }

        punch.AllowedIpRangeId = path.IpCheck?.RangeId;

        // BLK-F1-010 part 10d-2 (05 §7.2, D34): what the geofences said when the rule asked for one, with the version evaluated and the distance at 100 m
        // that stays once the reading is suppressed; the one at 10 m, for the reviewer, lives with the reading.
        punch.GeofenceResult = path.Geofence?.Result;
        punch.GeofenceVersionId = path.Geofence?.GeofenceVersionId;
        punch.GeofenceDistanceM = path.Geofence?.RecordDistanceM;

        // BLK-F1-010 part 10d-1 (05 §5.3, §7.2; D34): the reading the rule asked for lives encrypted apart from the punch, in a row the retention deletes
        // at 90 days with its salt; the punch and its entry keep its commitment, and the punch the municipality it falls in, from the local base (nothing
        // leaves the database). RN-001: where the coordinates fall in a municipality, its zone is the zone of the capture, instead of the browser's.
        PunchLocation? location = null;
        MunicipalityReference? municipality = null;
        if (path.Location is { } kept)
        {
            municipality = await municipalities.LocateAsync(kept.Latitude, kept.Longitude, cancellationToken).ConfigureAwait(false);
            if (municipality is not null)
            {
                punch.MunicipalityCode = municipality.Code;
                punch.CaptureTimeZone = municipality.TimeZone;
            }

            (location, punch.LocationCommitment) = await PunchLocations.NewAsync(encryptor, punch.Id, kept, receivedAt, cancellationToken).ConfigureAwait(false);
            location.DistanceToGeofenceM = path.Geofence?.ReviewerDistanceM;
        }

        // 05 §5.5: the entry first, so the punch carries its seq; the entry, the punch and everything below commit together or not at all.
        var receipt = await ledger.AppendAsync(
            new LedgerFact(employee, day.Where.EmployerId, LedgerEntryTypes.PunchRecorded, punch.Id, PunchLedger.PunchRecordedBody(punch, path.Verification, path.Signals, path.IpCheck)),
            cancellationToken).ConfigureAwait(false);
        punch.LedgerSeq = receipt.Seq;
        context.Punches.Add(punch);

        // BLK-F1-018 part 18a (06 ENT-RiskSignal, 05 §7.1 step 8): each signal of the path, with the severity and the weight that made the initial status,
        // in the same transaction; the entry PunchRecorded names them, so they have no entry of their own.
        context.RiskSignals.AddRange(path.Signals.Select(signal => RiskSignalVocabulary.SyncRow(punch, signal, Guid.CreateVersion7(timeProvider.GetUtcNow()))));
        if (comment is not null)
        {
            context.PunchNotes.Add(comment);
        }

        if (network is not null)
        {
            context.PunchNetworks.Add(network);
        }

        if (location is not null)
        {
            context.PunchLocations.Add(location);
        }

        var view = context.PunchViews.Add(ViewOf(punch, path)).Entity;
        Advance(state ?? context.EmployeePunchStates.Add(new EmployeePunchState { EmployeeId = employee }).Entity, punch, path);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(new PunchRecordedV1(
            punch.Id, employee, PunchCodes.CodeOf(path.Facts.Type), trustedAt, PunchCodes.CodeOf(path.Decision.Status), PunchChannelCode.Web, Offline: false));

        // SUPUESTO: the calculation assigns the punch to its workday (RN-004), which can be the day before (a night shift) or the day after (an early entry),
        // so the three days around the local date may change.
        outbox.Add(new WorkdayInputsChangedV1(employee, day.Where.Date.PlusDays(-1), day.Where.Date.PlusDays(1), WorkdayInputsChange.PunchRecorded));
        return new PunchOutcome.Recorded(PunchViews.Summary(new StoredPunch(punch, view), day.Where.WorkSiteName, receipt.Fingerprint, municipality?.Label), Duplicate: false, now);
    }

    /// <summary>
    /// Keeps an attributable attempt instead of the punch (RF-MAR-001 CA3, RN-144; never discarded, D18): its entry <c>PunchAttemptRecorded</c> in the chain
    /// of the worker under <paramref name="employer"/>, the <c>PunchAttempt</c> with its <c>LedgerSeq</c>, and the event <c>PunchAttemptRecordedV1</c>.
    /// The state of the worker does not move: an attempt is not in the sequence (RN-022).
    /// </summary>
    private async Task<PunchOutcome> AttemptAsync(
        Punch punch, AttemptReason reason, Guid employer, string message, Instant now, CancellationToken cancellationToken)
    {
        var attempt = new PunchAttempt
        {
            Id = punch.Id,
            EmployeeId = punch.EmployeeId,
            ClientPunchId = punch.ClientPunchId,
            PunchType = punch.PunchType,
            Channel = punch.Channel,
            TrustedOccurredAtUtc = punch.TrustedOccurredAtUtc,
            Reason = reason.ToString(),
            EnvelopeSha256 = punch.EnvelopeSha256!,
            RecordedAtUtc = punch.RecordedAtUtc,
            ActorUserId = punch.RecordedByUserId,
            ActorKind = PunchVocabulary.UserActor,
        };
        var receipt = await ledger.AppendAsync(
            new LedgerFact(punch.EmployeeId, employer, LedgerEntryTypes.PunchAttemptRecorded, attempt.Id, PunchLedger.PunchAttemptRecordedBody(attempt)),
            cancellationToken).ConfigureAwait(false);
        attempt.LedgerSeq = receipt.Seq;
        context.PunchAttempts.Add(attempt);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        outbox.Add(new PunchAttemptRecordedV1(attempt.Id, attempt.EmployeeId, PunchCodes.CodeOf(reason)));
        return new PunchOutcome.Attempted(attempt, message, now);
    }

    /// <summary>
    /// Keeps a submission whose key was used by another worker, device or content (RN-023 b, TST-094): the worker it claims, its key and the hash of its
    /// envelope, nothing of the original, and nothing in any chain.
    /// </summary>
    private async Task<PunchOutcome> RejectAsync(Punch punch, Instant now, CancellationToken cancellationToken)
    {
        context.RejectedSubmissions.Add(new RejectedSubmission
        {
            Id = punch.Id,
            ReceivedAtUtc = punch.ReceivedAtUtc,
            Reason = PunchVocabulary.ClientPunchIdConflict,
            ClaimedEmployeeId = punch.EmployeeId,
            ClientPunchId = punch.ClientPunchId,
            EnvelopeSha256 = punch.EnvelopeSha256,
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new PunchOutcome.Conflicted(now);
    }

    /// <summary>
    /// What the worker is told again for the retry of an attempt: the same as the first time, with the day read at the time of the attempt for a channel the
    /// rule did not offer (or why in general, if that day is no longer read).
    /// </summary>
    private async Task<string> MessageOfAsync(PunchAttempt attempt, CancellationToken cancellationToken)
    {
        if (attempt.Reason != ChannelNotAllowed)
        {
            return InactiveMessage;
        }

        var at = Instant.FromDateTimeUtc(DateTime.SpecifyKind(attempt.TrustedOccurredAtUtc, DateTimeKind.Utc));
        return await PunchDays.ReadAsync(organization, scheduling, attempt.EmployeeId, at, cancellationToken).ConfigureAwait(false) is { } day
            ? ChannelMessage(day.Mode, day.Channels)
            : "Tu marcaje no se registró: tu regla de verificación no permitía marcar desde la web ese día.";
    }

    /// <summary>
    /// Steps 5 to 7 of 05 §7.1: where the punch arrives in the sequence of the worker, the methods of its rule, its signals and its initial status.
    /// </summary>
    private async Task<PunchPath> EvaluateAsync(
        EmployeeId employee,
        PunchType type,
        Instant trustedAt,
        DateTimeOffset? deviceWallClock,
        PunchDay day,
        EmployeePunchState? state,
        IPAddress? clientAddress,
        bool anonymizer,
        LocationReading? reading,
        CancellationToken cancellationToken)
    {
        var policies = day.Where.Policies;
        var stored = state is null ? WorkState.Off : Enum.Parse<WorkState>(state.WorkState);
        var expiresAt = state?.OpenWorkdayExpiresAtUtc is { } closes ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(closes, DateTimeKind.Utc)) : (Instant?)null;
        var last = state is null
            ? (LastPunch?)null
            : new LastPunch(PunchCodes.TypeOf(state.LastPunchType), Instant.FromDateTimeUtc(DateTime.SpecifyKind(state.LastTrustedOccurredAtUtc, DateTimeKind.Utc)));

        // RN-005: past the instant its open workday closes, the worker is out of any workday, whatever the last punch was.
        var arrival = OpenWorkday.Arrival(stored, expiresAt, trustedAt);
        var nearDuplicate = SyncDetectors.NearDuplicate(last, type, trustedAt, policies.DuplicateWindow);
        var step = PunchSequence.Step(arrival, type, nearDuplicate is not null);
        var clock = deviceWallClock is { } value ? OffsetDateTime.FromDateTimeOffset(value) : (OffsetDateTime?)null;

        // RF-VER-001 ("si la regla no exige ubicación, no se pide") and PRV-015: a reading is kept, evaluated and signalled only when the rule of the day asks
        // for a location; otherwise the path drops it, and only the hash of the envelope covers it.
        var required = day.Where.VerificationRule.Definition.For(day.Mode, PunchCodes.RuleTypeOf(type));
        var location = required.Methods.Contains(VerificationMethod.Geofence) || required.Methods.Contains(VerificationMethod.FreeLocation) ? reading : null;
        var facts = new PunchFacts(employee, PunchChannel.Web, type, trustedAt, clock, day, last, arrival, clientAddress, location);

        Dictionary<VerificationMethod, MethodOutcome> evaluated = [];
        IpCheck? ipCheck = null;
        GeofenceOutcome? geofence = null;
        foreach (var evaluator in evaluators.Where(evaluator => required.Methods.Contains(evaluator.Method)))
        {
            var evaluation = await evaluator.EvaluateAsync(facts, cancellationToken).ConfigureAwait(false);
            evaluated[evaluator.Method] = evaluation.Outcome;
            ipCheck ??= evaluation.Ip;
            geofence ??= evaluation.Geofence;
        }

        var verification = PunchVerification.Of(required, evaluated);
        // One row per code (RiskSignals.OnePerCode): the rows, the score and the entry of the chain name the same signals.
        var signals = RiskSignals.OnePerCode(
        [
            .. new[]
                {
                    nearDuplicate,
                    SyncDetectors.OutOfSequence(step.Verdict),
                    SyncDetectors.ClockSkewExceeded(clock, trustedAt, policies.ClockSkewThreshold),
                    SyncDetectors.AnonymizerIp(anonymizer, ipCheck),
                    SyncDetectors.MockLocationDetected(location),
                    SyncDetectors.LowLocationAccuracy(location, policies.MaxAccuracyM),
                    SyncDetectors.ApproximateLocationOnly(location),
                }
                .OfType<RiskSignal>(),
            .. detectors.SelectMany(detector => detector.Detect(facts)),
        ]);

        // No reject and the employment in force: those left the path before as attempts, so the decision is a punch.
        var decision = InitialStatus.Decide(
            reject: null,
            employmentInForce: true,
            verification.Outcome,
            pendingOverdue: false,
            signals,
            new ReviewThresholds(PunchCodes.SeverityOf(policies.ReviewMinSeverity), policies.RiskScoreThreshold, JustificationOnHigh: false));
        return decision is PunchDecision.Record record
            ? new PunchPath(facts, step, expiresAt, verification, ipCheck, geofence, location, signals, record)
            : throw new InvalidOperationException("Without a reject and with the employment in force, RN-144 records a punch.");
    }

    /// <summary>
    /// The view of a new punch (06 ENT-PunchView): its original values, its initial status, and no workday until the calculation assigns it. The reason of an
    /// initial status "en revisión" is its category (<see cref="ReviewCategory"/>), which the worker sees (RN-143); a valid punch has none.
    /// </summary>
    private static PunchView ViewOf(Punch punch, PunchPath path) => new()
    {
        PunchId = punch.Id,
        EmployeeId = punch.EmployeeId,
        OriginalOccurredAtUtc = punch.TrustedOccurredAtUtc,
        EffectiveOccurredAtUtc = punch.TrustedOccurredAtUtc,
        EffectivePunchType = punch.PunchType,
        WorkdayDate = null,
        CurrentStatus = path.Decision.Status.ToString(),
        StatusReasonCode = path.Decision.Status == PunchStatus.UnderReview
            ? ReviewCategory.Of(path.Verification, pendingOverdue: false, path.Signals).ToString()
            : null,
        RiskScore = checked((short)path.Decision.RiskScore),
        MaxSeverity = path.Decision.MaxSeverity?.ToString(),
        IsCorrected = false,
        IsDisputed = false,
        HasEvidence = false,
        UpdatedAtUtc = punch.RecordedAtUtc,
    };

    /// <summary>
    /// The state of the worker after the punch (RN-022, RN-005): it is the last punch, the sequence goes where the step of RN-022 says (a punch out of
    /// sequence leaves it where it was), and the open workday closes when <see cref="OpenWorkday.After"/> says.
    /// </summary>
    private static void Advance(EmployeePunchState state, Punch punch, PunchPath path)
    {
        var closes = OpenWorkday.After(
            path.Facts.Arrival,
            path.Step,
            path.ExpiresAt,
            path.Facts.TrustedAt,
            path.Facts.Day.ScheduledEnd,
            new OpenWorkdayRules(path.Facts.Day.Where.Policies.MissingClockOutGrace, path.Facts.Day.Where.Policies.OpenWorkdayMax));
        state.LastPunchId = punch.Id;
        state.LastPunchType = punch.PunchType;
        state.LastTrustedOccurredAtUtc = punch.TrustedOccurredAtUtc;
        state.WorkState = path.Step.Next.ToString();
        state.OpenWorkdayExpiresAtUtc = closes?.ToDateTimeUtc();
        state.UpdatedAtUtc = punch.RecordedAtUtc;
    }

    /// <summary>What a worker without a labour relation in force sees (09 F-02).</summary>
    internal const string InactiveMessage = "Tu marcaje no se registró: tu cuenta no está activa. Habla con RH.";

    /// <summary>
    /// What the worker sees when the browser is not a channel of the day, and where they punch instead (09 F-02: "En tu centro se registra en el kiosco de
    /// la entrada"). A mode always has one channel at least (5b), so there is always somewhere to go.
    /// </summary>
    internal static string ChannelMessage(RuleWorkMode mode, IReadOnlyList<PunchChannel> channels)
    {
        var where = mode switch
        {
            RuleWorkMode.OnSite => "en tu centro",
            RuleWorkMode.Remote => "en teletrabajo",
            _ => "en campo",
        };
        string[] ways =
        [
            .. channels.Where(static channel => channel != PunchChannel.Web).Order().Select(static channel => channel switch
            {
                PunchChannel.App => "desde la app",
                PunchChannel.Kiosk => "en el kiosco",
                _ => "con tu supervisor",
            }),
        ];
        var how = ways.Length switch
        {
            0 => "por otro medio",
            1 => ways[0],
            _ => string.Join(", ", ways[..^1]) + " o " + ways[^1],
        };
        return $"Tu marcaje no se registró: {where} se marca {how}, no desde la web.";
    }

    /// <summary>
    /// RN-023: the worker, the device and the envelope. The web envelope has no device; a canonical punch keeps the hash of its envelope.
    /// <c>SUPUESTO:</c> a provisional row of the walking skeleton (BLK-F0-012) keeps no hash, has no view and no entry of the chain, so it cannot be
    /// answered as 07 asks (folio, status, fingerprint), and a key it holds is a conflict. No environment holds one (the skeleton was never deployed).
    /// </summary>
    private static bool SameEnvelope(Punch existing, Punch candidate) =>
        existing.EmployeeId == candidate.EmployeeId
        && existing.Channel == candidate.Channel
        && existing.EnvelopeSha256 is { } stored
        && stored.AsSpan().SequenceEqual(candidate.EnvelopeSha256);

    /// <summary>The original of a repeated key, as 07 answers it: with its status in force, the name of its work site and its fingerprint.</summary>
    private async Task<PunchSummary> OriginalAsync(Punch existing, CancellationToken cancellationToken)
    {
        var view = await context.PunchViews.AsNoTracking().SingleAsync(row => row.PunchId == existing.Id, cancellationToken).ConfigureAwait(false);
        return (await PunchViews.ReadAsync([new StoredPunch(existing, view)], organization, municipalities, ledger, cancellationToken).ConfigureAwait(false))[0];
    }

    /// <summary>
    /// Where the punch arrived, what its rule gave (with the check of the address when the rule asked for <c>WebIp</c>, and what the geofences said when it
    /// asked for <c>Geofence</c>), the reading of the location it keeps (when the rule asked for one), its signals, and its initial status.
    /// </summary>
    private sealed record PunchPath(
        PunchFacts Facts,
        SequenceStep Step,
        Instant? ExpiresAt,
        PunchVerification Verification,
        IpCheck? IpCheck,
        GeofenceOutcome? Geofence,
        LocationReading? Location,
        IReadOnlyCollection<RiskSignal> Signals,
        PunchDecision.Record Decision);
}
