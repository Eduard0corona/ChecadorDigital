using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Exports;

/// <summary>
/// The paths of the files of the exports in the container <c>exports</c> (05 §11.4, §13.5): <c>{tenantId}/{exportJobId}/{uuid}</c>, three UUIDs in their
/// canonical form (lower case, with hyphens) and nothing else: no personal data, no name of the file, no other folder. <c>rep.ExportFile</c> keeps the same
/// prefix with a CHECK constraint (part 29d).
/// </summary>
internal static class ExportBlobPaths
{
    /// <summary>A new path for a file of <paramref name="exportJobId"/> of <paramref name="tenant"/>, with a random UUID (not guessable, 05 §4.5 (3)).</summary>
    public static string New(TenantId tenant, Guid exportJobId) => $"{Canonical(tenant.Value)}/{Canonical(exportJobId)}/{Canonical(Guid.NewGuid())}";

    /// <summary>Whether <paramref name="path"/> is the path of a file of an export of <paramref name="tenant"/>, in the form of <see cref="New"/>.</summary>
    public static bool IsOf(string? path, TenantId tenant)
    {
        if (path is null)
        {
            return false;
        }

        var parts = path.Split('/');
        return parts.Length == 3
            && parts[0] == Canonical(tenant.Value)
            && parts.All(static part => Guid.TryParseExact(part, "D", out var id) && part == Canonical(id) && id != Guid.Empty);
    }

    private static string Canonical(Guid id) => id.ToString("D");
}
