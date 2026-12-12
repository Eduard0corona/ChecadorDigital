using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.Modules.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Platform.PublicVerification;

/// <summary>
/// <see cref="IPublicVerificationRecords"/> over <c>plat.PublicVerificationRecord</c>, with the context of the scope (BLK-F1-031 part 31d). The table has no
/// tenant filter (06 §4.2), so the reads need no tenant in scope; each one finds at most one row by an index (the key, the folio, the SHA-256).
/// </summary>
internal sealed class PublicVerificationRecords(PlatformDbContext context) : IPublicVerificationRecords
{
    public async Task<PublicVerificationEntry?> FindByCodeAsync(string code, CancellationToken cancellationToken)
    {
        if (!PublicVerifications.IsCode(code))
        {
            return null;
        }

        var row = await context.PublicVerificationRecords
            .AsNoTracking()
            .SingleOrDefaultAsync(record => record.Code == code, cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : Entry(row);
    }

    public async Task<PublicVerificationEntry?> FindByFolioAsync(Guid folio, CancellationToken cancellationToken)
    {
        // At most one record per folio: the consumer refuses a second code of the same export. Two would be a fault, and neither answers for the folio.
        var rows = await context.PublicVerificationRecords
            .AsNoTracking()
            .Where(record => record.ExportJobId == folio)
            .OrderBy(static record => record.Code)
            .Take(2)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows is [var row] ? Entry(row) : null;
    }

    public async Task<PublicVerificationEntry?> FindByManifestAsync(ReadOnlyMemory<byte> manifestSha256, CancellationToken cancellationToken)
    {
        if (manifestSha256.Length != PublicVerifications.ManifestSha256Length)
        {
            return null;
        }

        var sha256 = manifestSha256.ToArray();
        var row = await context.PublicVerificationRecords
            .AsNoTracking()
            .SingleOrDefaultAsync(record => record.ManifestSha256 == sha256, cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : Entry(row);
    }

    private static PublicVerificationEntry Entry(PublicVerificationRow row) => new(
        row.Code,
        row.ExportJobId,
        Enum.Parse<PublicVerificationKind>(row.Kind),
        row.ManifestSha256,
        row.EmployerLegalName,
        row.RecordCount,
        Utc(row.GeneratedAtUtc),
        row.ExpiresAtUtc is { } expires ? Utc(expires) : null,
        row.RevokedAtUtc is { } revoked ? Utc(revoked) : null);

    private static Instant Utc(DateTime value) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
