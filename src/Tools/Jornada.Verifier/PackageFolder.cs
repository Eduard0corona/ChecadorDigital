namespace Jornada.Verifier;

/// <summary>
/// The listing of a folder for <see cref="PackageSource.FromDirectory"/> (BLK-F1-031 part 31b-1): the <c>directory_source</c> of the reference verifier
/// (<c>jornada_ledger_ref.py</c>), rule by rule. Every entry of the system is listed (hidden ones too, nothing skipped for its attributes); a folder is
/// walked, a symbolic link is an entry that is never opened, and anything else is a file. A folder that cannot be listed is an error of the whole
/// listing, as in Python (<c>os.walk</c> with an <c>onerror</c> that raises): there is no package to verify, not a finding.
/// </summary>
internal static class PackageFolder
{
    private static readonly EnumerationOptions Everything = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        MatchType = MatchType.Simple,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    /// <exception cref="IOException">A folder cannot be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">A folder cannot be listed.</exception>
    internal static PackageSource Read(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        var found = new List<(string Path, string FullName, bool Link)>();
        Walk(new DirectoryInfo(root), string.Empty, found);
        found.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));
        return new PackageSource([.. found.Select(static file => file.Path)], index => Open(found[index]));
    }

    private static void Walk(DirectoryInfo folder, string prefix, List<(string Path, string FullName, bool Link)> found)
    {
        foreach (var entry in folder.EnumerateFileSystemInfos("*", Everything))
        {
            var path = prefix + entry.Name;
            if (entry.LinkTarget is not null)
            {
                found.Add((path, entry.FullName, true));
            }
            else if (entry is DirectoryInfo directory)
            {
                Walk(directory, path + "/", found);
            }
            else
            {
                found.Add((path, entry.FullName, false));
            }
        }
    }

    private static FileStream Open((string Path, string FullName, bool Link) file) => file.Link
        ? throw new IOException("The entry is a symbolic link, which is never followed.")
        : new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.SequentialScan);
}
