using Jornada.Application;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// Records an online web punch of the person (10 BLK-F0-012: "en línea sin verificación"). The official time is the receipt by the server (RN-007), the
/// key of idempotency is the <c>clientPunchId</c> of the client, unique per tenant (RN-023). BLK-F1-006 replaces it with the pipeline of 05 §7.1.
/// </summary>
/// <param name="Person">The authenticated person, who is the worker until BLK-F1-002 (see <see cref="Punch.EmployeeId"/>).</param>
/// <param name="Submission">The request.</param>
internal sealed record RecordPunchCommand(UserId Person, PunchSubmission Submission) : ICommand<RecordedPunch>;

/// <summary>The punch, whether it is the original one of a repeated key (RN-023 a), and the instant of the server when it answered.</summary>
internal sealed record RecordedPunch(Punch Punch, bool Duplicate, Instant ServerInstant);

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
            errors.Add(Invalid("envelope.time.deviceWallClock", "La hora del dispositivo debe ser una fecha y hora RFC 3339 con su desplazamiento."));
        }

        if (envelope.CaptureTz is not { Length: > 0 and <= PunchVocabulary.TimeZoneMaxLength } zone || DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone) is null)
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

        return errors;
    }

    /// <summary>
    /// The wall clock of the device, to the millisecond that the column keeps (06: dto), or null when it is not RFC 3339 with an offset or falls outside
    /// what a <see cref="DateTimeOffset"/> and SQL Server store. RFC 3339 admits offsets up to ±18:00 and a <see cref="DateTimeOffset"/> only ±14:00; and a
    /// local time of the years 1 or 9999 can fall outside them in UTC (or outside the instants of NodaTime). With an offset of at most ±14:00 and a local
    /// year from 2 to 9998, the instant always fits, so nothing here can throw.
    /// </summary>
    internal static DateTimeOffset? WallClock(string? text)
    {
        if (text is null || OffsetDateTimePattern.Rfc3339.Parse(text) is not { Success: true } parsed)
        {
            return null;
        }

        var value = parsed.Value;
        if (Math.Abs(value.Offset.Seconds) > MaxOffsetSeconds || value.Year is < 2 or > 9998)
        {
            return null;
        }

        var wallClock = value.ToDateTimeOffset();
        return wallClock.AddTicks(-(wallClock.Ticks % TimeSpan.TicksPerMillisecond));
    }

    private const int MaxOffsetSeconds = 14 * 3600;

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Saves the punch, or answers the original of a repeated key (RN-023): the same worker, the same device (none on the web) and the same envelope give the
/// original punch; any difference gives <c>ClientPunchIdConflict</c> without a single datum of the original, and nothing is recorded.
/// </summary>
internal sealed class RecordPunchHandler(TimeTrackingDbContext context, IClock clock, TimeProvider timeProvider) : ICommandHandler<RecordPunchCommand, RecordedPunch>
{
    /// <summary>07 §1.3: the key was used by another worker, device or content.</summary>
    public const string ClientPunchIdConflict = "ClientPunchIdConflict";

    // SQL Server errors of a duplicate key: 2601 of a unique index (UQ_Punch_TenantId_ClientPunchId), 2627 of a unique constraint.
    private const int DuplicateIndexKey = 2601;
    private const int DuplicateConstraintKey = 2627;

    public async Task<Result<RecordedPunch>> Handle(RecordPunchCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var envelope = command.Submission.Envelope!;

        // RN-007: online, the official time is the receipt by the server, to the millisecond the column keeps; the clock of the browser is only kept.
        var now = clock.GetCurrentInstant();
        var receivedAt = new DateTime(now.ToDateTimeUtc().Ticks - (now.ToDateTimeUtc().Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
        var candidate = new Punch
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            EmployeeId = EmployeeId.From(command.Person.Value),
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
        };

        if (await FindAsync(envelope.ClientPunchId, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return Replay(existing, candidate, now);
        }

        context.Punches.Add(candidate);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: DuplicateIndexKey or DuplicateConstraintKey })
        {
            // Another request inserted the same key between the lookup and the insert. EF rolled back to its savepoint, so the transaction goes on; the read
            // waits for the other one to commit. If it rolled back instead there is nothing to answer with, and the client retries the same key.
            context.Entry(candidate).State = EntityState.Detached;
            var winner = await FindAsync(envelope.ClientPunchId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The punch that took the same key is gone: the client retries it.", exception);
            return Replay(winner, candidate, now);
        }

        return new RecordedPunch(candidate, Duplicate: false, now);
    }

    private Task<Punch?> FindAsync(Guid clientPunchId, CancellationToken cancellationToken) =>
        context.Punches.AsNoTracking().SingleOrDefaultAsync(punch => punch.ClientPunchId == clientPunchId, cancellationToken);

    private static Result<RecordedPunch> Replay(Punch existing, Punch candidate, Instant now) =>
        SameEnvelope(existing, candidate)
            ? new RecordedPunch(existing, Duplicate: true, now)
            : Error.Conflict(ClientPunchIdConflict, "El identificador del marcaje ya se usó con otro contenido; no se registró ningún marcaje.");

    /// <summary>
    /// RN-023: the worker, the device and the envelope. The web envelope has no device and no signature, and it is exactly the columns it fills, so comparing
    /// them compares the envelope. BLK-F1-006 compares <c>EnvelopeSha256</c>, the SHA-256 of its JCS (BLK-F1-003).
    /// </summary>
    private static bool SameEnvelope(Punch existing, Punch candidate) =>
        existing.EmployeeId == candidate.EmployeeId
        && existing.Channel == candidate.Channel
        && existing.PunchType == candidate.PunchType
        && existing.BreakType == candidate.BreakType
        && existing.DeviceWallClock is { } stored && candidate.DeviceWallClock is { } sent && stored.EqualsExact(sent)
        && existing.CaptureTimeZone == candidate.CaptureTimeZone
        && existing.AppVersion == candidate.AppVersion;
}
