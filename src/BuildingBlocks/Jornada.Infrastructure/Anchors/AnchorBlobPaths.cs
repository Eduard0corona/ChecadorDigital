using System.Globalization;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Anchors;

/// <summary>
/// The paths of the daily anchors in the WORM account (05 §5.6, 06 ENT-DailyAnchor and ENT-DailyMerkleRoot): <c>anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/anchor.json</c>
/// and <c>anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/leaves/{employerId}.jsonl.gz</c>, with the UTC day of the anchor and every UUID in its canonical form (lower case,
/// with hyphens). The first segment is the container <c>anchors</c>: the blob is the rest of the path. <c>integ.DailyAnchor.BlobPath</c> and
/// <c>integ.DailyMerkleRoot.LeavesBlobPath</c> keep exactly these paths, with CHECK constraints (BLK-F1-015 part 15b).
/// </summary>
internal static class AnchorBlobPaths
{
    /// <summary>The container of the anchors, and the first segment of every path.</summary>
    public const string Container = "anchors";

    private const string Version = "v1";
    private const string AnchorFile = "anchor.json";
    private const string LeavesFolder = "leaves";
    private const string LeavesExtension = ".jsonl.gz";

    /// <summary>The path of the document <c>anchor.json</c> of <paramref name="tenant"/> for the UTC day <paramref name="day"/>.</summary>
    public static string Anchor(TenantId tenant, DateOnly day) => $"{DayPrefix(tenant, day)}/{AnchorFile}";

    /// <summary>The path of the file of leaves of the employer <paramref name="employerId"/> of <paramref name="tenant"/> for the UTC day <paramref name="day"/>.</summary>
    /// <exception cref="ArgumentException">The employer is the empty UUID.</exception>
    public static string Leaves(TenantId tenant, DateOnly day, Guid employerId)
    {
        if (employerId == Guid.Empty)
        {
            throw new ArgumentException("An employer has an id.", nameof(employerId));
        }

        return $"{DayPrefix(tenant, day)}/{LeavesFolder}/{Canonical(employerId)}{LeavesExtension}";
    }

    /// <summary>
    /// Whether <paramref name="path"/> is the path of an anchor or of a file of leaves of <paramref name="tenant"/>, exactly in the form of <see cref="Anchor"/>
    /// or <see cref="Leaves"/>: any other spelling of the same day or UUID (upper case, without hyphens, a day that does not exist, another folder) is not.
    /// </summary>
    public static bool IsOf(string? path, TenantId tenant)
    {
        if (path is null)
        {
            return false;
        }

        var parts = path.Split('/');
        if (parts.Length is not (7 or 8)
            || !DateOnly.TryParseExact($"{parts[3]}-{parts[4]}-{parts[5]}", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return false;
        }

        if (parts.Length == 7)
        {
            return path == Anchor(tenant, day);
        }

        // A file of leaves.

        var file = parts[7];
        return file.EndsWith(LeavesExtension, StringComparison.Ordinal)
            && Guid.TryParseExact(file[..^LeavesExtension.Length], "D", out var employerId)
            && employerId != Guid.Empty
            && path == Leaves(tenant, day, employerId);
    }

    /// <summary>Whether <paramref name="path"/> is the path of an <c>anchor.json</c> of <paramref name="tenant"/>, exactly in the form of <see cref="Anchor"/>, and its day.</summary>
    public static bool TryAnchorDay(string? path, TenantId tenant, out DateOnly day)
    {
        day = default;
        var parts = path?.Split('/');
        if (parts is not { Length: 7 }
            || !DateOnly.TryParseExact($"{parts[3]}-{parts[4]}-{parts[5]}", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            || path != Anchor(tenant, parsed))
        {
            return false;
        }

        day = parsed;
        return true;
    }

    /// <summary>The folder of every anchor of <paramref name="tenant"/>, ending in a slash: <c>anchors/v1/{tenantId}/</c>.</summary>
    public static string TenantPrefix(TenantId tenant) => $"{Container}/{Version}/{Canonical(tenant.Value)}/";

    /// <summary>The name of the blob of <paramref name="path"/> in the container: the path without its first segment.</summary>
    public static string BlobName(string path) => path[(Container.Length + 1)..];

    /// <summary>The media type of the blob of <paramref name="path"/>: JSON for the document, gzip for a file of leaves.</summary>
    public static string ContentType(string path) =>
        path.EndsWith(AnchorFile, StringComparison.Ordinal) ? "application/json" : "application/gzip";

    private static string DayPrefix(TenantId tenant, DateOnly day) =>
        $"{TenantPrefix(tenant)}{day.ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture)}";

    private static string Canonical(Guid id) => id.ToString("D");
}
