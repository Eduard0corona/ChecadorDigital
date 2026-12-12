using Jornada.Application;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.Modules.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Platform.PublicVerification;

/// <summary>
/// Takes the command <see cref="RegisterPublicVerificationV1"/> that Reporting writes when it completes an export (07 §5.2; BLK-F1-031 part 31d) and adds
/// its record to <c>plat.PublicVerificationRecord</c>, in the tenant of the message, with no expiry and no revocation. The record commits with the
/// delivery.
/// </summary>
/// <remarks>
/// <para>
/// Idempotent by code: a code that already has a record with the same data (tenant, folio, kind, SHA-256 of the manifest, name, rows and instant to the
/// millisecond) adds nothing, so a delivery that is repeated registers the document once. Two concurrent deliveries of the same code: the key refuses the
/// second, which is retried and then finds the first.
/// </para>
/// <para>
/// A record is never changed (06 ENT-PublicVerificationRecord, the third party verifies against it): a code that already has a record with other data, a
/// SHA-256 of a manifest or a folio that already has a record with another code, is a conflict. The record already there is kept as it is, nothing is
/// added, and the command is dropped with a <c>Critical</c> log, never retried (it never heals by itself): the document of the command does not verify
/// by its code, which is an incident to look into (<c>SUPUESTO</c> 66 of the note of BLK-F1-031). A command out of form (a code, a hash, a kind, a name or
/// a count that the registry cannot keep) is dropped too, with a warning. The logs carry only the reason, never the code, the folio or the name.
/// </para>
/// </remarks>
internal sealed partial class RegisterPublicVerificationConsumer(PlatformDbContext context, ILogger<RegisterPublicVerificationConsumer> logger)
    : IIntegrationEventConsumer<RegisterPublicVerificationV1>
{
    public async Task HandleAsync(RegisterPublicVerificationV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        if (!IsInForm(integrationEvent))
        {
            LogDropped(logger, DropReason.OutOfForm);
            return;
        }

        var row = Row(integrationEvent, eventContext.TenantId.Value);
        var sha256 = row.ManifestSha256;
        var taken = await context.PublicVerificationRecords
            .AsNoTracking()
            .Where(record => record.Code == row.Code || record.ManifestSha256 == sha256 || record.ExportJobId == row.ExportJobId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (taken.Count == 0)
        {
            context.PublicVerificationRecords.Add(row);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (taken.Find(record => string.Equals(record.Code, row.Code, StringComparison.Ordinal)) is { } same)
        {
            if (!SameRecord(same, row))
            {
                LogConflict(logger, DropReason.CodeTaken);
            }

            // Otherwise the record of this command, registered by an earlier delivery.
            return;
        }

        LogConflict(logger, taken.Exists(record => record.ManifestSha256.AsSpan().SequenceEqual(sha256)) ? DropReason.ManifestTaken : DropReason.FolioTaken);
    }

    /// <summary>Whether the registry can keep the command as it is (06 ENT-PublicVerificationRecord and <c>PlatformDbContext</c>).</summary>
    internal static bool IsInForm(RegisterPublicVerificationV1 command) =>
        PublicVerifications.IsCode(command.Code)
        && command.ExportJobId != Guid.Empty
        && Enum.IsDefined(command.Kind)
        && command.ManifestSha256.Length == PublicVerifications.ManifestSha256Length
        && (command.EmployerLegalName is null
            || (!string.IsNullOrWhiteSpace(command.EmployerLegalName) && command.EmployerLegalName.Length <= PublicVerifications.MaxEmployerLegalNameLength))
        && command.RecordCount >= 0;

    /// <summary>The row of a command in a tenant: its instant to the millisecond, as <c>datetime2(3)</c> keeps it; no expiry and no revocation.</summary>
    internal static PublicVerificationRow Row(RegisterPublicVerificationV1 command, Guid tenant) => new()
    {
        Code = command.Code,
        TenantId = tenant,
        ExportJobId = command.ExportJobId,
        Kind = command.Kind.ToString(),
        ManifestSha256 = command.ManifestSha256.ToArray(),
        EmployerLegalName = command.EmployerLegalName,
        RecordCount = command.RecordCount,
        GeneratedAtUtc = Milliseconds(command.GeneratedAt),
        ExpiresAtUtc = null,
        RevokedAtUtc = null,
    };

    private static bool SameRecord(PublicVerificationRow kept, PublicVerificationRow row) =>
        kept.TenantId == row.TenantId
        && kept.ExportJobId == row.ExportJobId
        && string.Equals(kept.Kind, row.Kind, StringComparison.Ordinal)
        && kept.ManifestSha256.AsSpan().SequenceEqual(row.ManifestSha256)
        && string.Equals(kept.EmployerLegalName, row.EmployerLegalName, StringComparison.Ordinal)
        && kept.RecordCount == row.RecordCount
        && kept.GeneratedAtUtc == row.GeneratedAtUtc;

    private static DateTime Milliseconds(Instant instant)
    {
        var utc = instant.ToDateTimeUtc();
        return utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMillisecond));
    }

    [LoggerMessage(EventId = 4351, Level = LogLevel.Warning, Message = "A RegisterPublicVerificationV1 was dropped: {Reason}.")]
    private static partial void LogDropped(ILogger logger, DropReason reason);

    [LoggerMessage(
        EventId = 4352,
        Level = LogLevel.Critical,
        Message = "A RegisterPublicVerificationV1 conflicts with the public registry of verification and was dropped ({Reason}): the record already there is kept, and the document of the command does not verify by its code.")]
    private static partial void LogConflict(ILogger logger, DropReason reason);

    /// <summary>Why a command was dropped; an enumeration, so the log can never carry anything else (SEC-047).</summary>
    internal enum DropReason
    {
        /// <summary>A code, a folio, a kind, a SHA-256, a name or a count that the registry cannot keep.</summary>
        OutOfForm,

        /// <summary>The code already has a record with other data.</summary>
        CodeTaken,

        /// <summary>The SHA-256 of the manifest already has a record with another code.</summary>
        ManifestTaken,

        /// <summary>The folio already has a record with another code.</summary>
        FolioTaken,
    }
}
