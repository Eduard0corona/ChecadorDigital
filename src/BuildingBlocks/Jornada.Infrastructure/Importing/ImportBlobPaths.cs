using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Importing;

/// <summary>
/// The paths of the CSV files of the imports in the container <c>imports</c> (06 ENT-ImportJob: "bajo <c>{tenantId}/</c> con nombre aleatorio"):
/// <c>{tenantId}/{uuid}</c>, two UUIDs in their canonical form (lower case, with hyphens) and nothing else: no personal data and no name of the file.
/// <c>org.ImportUpload</c> and <c>org.ImportJob</c> keep the same prefix with a CHECK constraint.
/// </summary>
public static class ImportBlobPaths
{
    /// <summary>The longest path (06: <c>BlobPath</c> vc(200)).</summary>
    public const int MaxLength = 200;

    /// <summary>A new path for a file of <paramref name="tenant"/>, with a random UUID (not guessable, 05 §4.5 (3)).</summary>
    public static string New(TenantId tenant) => $"{Canonical(tenant.Value)}/{Canonical(Guid.NewGuid())}";

    /// <summary>Whether <paramref name="path"/> is the path of a file of an import of <paramref name="tenant"/>, in the form of <see cref="New"/>.</summary>
    public static bool IsOf(string? path, TenantId tenant)
    {
        if (path is null)
        {
            return false;
        }

        var parts = path.Split('/');
        return parts.Length == 2
            && parts[0] == Canonical(tenant.Value)
            && parts.All(static part => Guid.TryParseExact(part, "D", out var id) && part == Canonical(id) && id != Guid.Empty);
    }

    private static string Canonical(Guid id) => id.ToString("D");
}
