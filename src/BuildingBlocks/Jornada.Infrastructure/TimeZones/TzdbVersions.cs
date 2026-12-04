using System.Text.RegularExpressions;

namespace Jornada.Infrastructure.TimeZones;

/// <summary>
/// The versions of the tzdb as IANA names them (the year and one or two letters: <c>2026f</c>) and their files as NodaTime publishes them
/// (<c>tzdb2026f.nzd</c>), the names of the blobs of the container <c>tzdb</c> too (05 §12).
/// </summary>
public static partial class TzdbVersions
{
    /// <summary>The name of the <c>.nzd</c> of <paramref name="version"/>.</summary>
    /// <param name="version">A version (<see cref="IsVersion"/>).</param>
    /// <exception cref="ArgumentException">It is not a version of the tzdb.</exception>
    public static string FileName(string version) =>
        IsVersion(version) ? $"tzdb{version}.nzd" : throw new ArgumentException("Not a version of the tzdb (2026f).", nameof(version));

    /// <summary>Whether <paramref name="text"/> is a version of the tzdb.</summary>
    /// <param name="text">The text.</param>
    public static bool IsVersion(string? text) => text is not null && VersionPattern().IsMatch(text);

    /// <summary>The version of a <c>.nzd</c> by its name (<c>tzdb2026f.nzd</c> → <c>2026f</c>); null for any other name.</summary>
    /// <param name="fileName">The name of the file or blob.</param>
    public static string? FromFileName(string? fileName) =>
        fileName is not null && FilePattern().Match(fileName) is { Success: true } match ? match.Groups["version"].Value : null;

    /// <summary>
    /// The order of two versions: the year, then the letters, the shorter first (IANA goes from <c>z</c> to <c>za</c>), so it is not the order of the text.
    /// </summary>
    /// <param name="left">A version.</param>
    /// <param name="right">Another version.</param>
    /// <returns>Less than zero when <paramref name="left"/> is older, zero when they are the same, more than zero when it is newer.</returns>
    public static int Compare(string left, string right)
    {
        if (!IsVersion(left) || !IsVersion(right))
        {
            throw new ArgumentException("Not a version of the tzdb (2026f).");
        }

        var year = string.CompareOrdinal(left[..4], right[..4]);
        if (year != 0)
        {
            return year;
        }

        var length = left.Length.CompareTo(right.Length);
        return length != 0 ? length : string.CompareOrdinal(left, right);
    }

    // \z and not $: $ also matches before a final line break.
    [GeneratedRegex(@"\A[0-9]{4}[a-z]{1,2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"\Atzdb(?<version>[0-9]{4}[a-z]{1,2})\.nzd\z", RegexOptions.CultureInvariant)]
    private static partial Regex FilePattern();
}
