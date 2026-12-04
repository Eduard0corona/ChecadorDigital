using NodaTime;
using NodaTime.TimeZones;

namespace Jornada.Infrastructure.TimeZones;

/// <summary>Checks a candidate database against the suite of the zones of Mexico; the tests replace it to reach the rejection with a real <c>.nzd</c>.</summary>
/// <param name="candidate">The database read from the <c>.nzd</c>.</param>
/// <param name="firstYear">The first year checked: the current one.</param>
/// <returns>The reasons it fails; empty when it passes.</returns>
internal delegate IReadOnlyList<string> TzdbSuite(TzdbDateTimeZoneSource candidate, int firstYear);

/// <summary>
/// Reading a <c>.nzd</c> as a candidate database (TST-116, 05 §12): the same steps when the job downloads one and when an instance loads one from the store
/// at start, so nothing reaches <c>JornadaTzdb.Use</c> or the store without passing them.
/// </summary>
internal static class TzdbFiles
{
    /// <summary>The largest <c>.nzd</c> accepted: the ones of NodaTime weigh about 130 KB.</summary>
    public const int MaxSize = 1024 * 1024;

    /// <summary>The suite of TST-116 (<see cref="Jornada.SharedKernel.TzdbValidation"/>) over five years from the first one.</summary>
    public static TzdbSuite Suite { get; } = static (candidate, firstYear) => Jornada.SharedKernel.TzdbValidation.Check(candidate, firstYear);

    /// <summary>
    /// Reads <paramref name="content"/> as the database of <paramref name="version"/> and checks it: a readable and consistent <c>.nzd</c>, of that version,
    /// that passes <paramref name="suite"/> in the current year and the four after it.
    /// </summary>
    /// <param name="version">The version the file should be (its name, or the name of its blob).</param>
    /// <param name="content">The <c>.nzd</c>.</param>
    /// <param name="clock">The clock, for the current year.</param>
    /// <param name="suite">The suite of the zones of Mexico.</param>
    /// <returns>The database when it passed; otherwise the reasons it was rejected.</returns>
    public static (TzdbDateTimeZoneSource? Database, IReadOnlyList<string> Failures) Check(string version, ReadOnlyMemory<byte> content, IClock clock, TzdbSuite suite)
    {
        TzdbDateTimeZoneSource database;
        try
        {
            using var stream = new MemoryStream(content.ToArray(), writable: false);
            database = TzdbDateTimeZoneSource.FromStream(stream);
            database.Validate();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Only the type: the message of a broken file may quote its bytes.
            return (null, [$"not a readable .nzd ({exception.GetType().Name})."]);
        }

        if (database.TzdbVersion != version)
        {
            // The version inside the file is printed only when it has the shape of one: the rest of the file is not text of ours.
            var inside = TzdbVersions.IsVersion(database.TzdbVersion) ? database.TzdbVersion : "another version";
            return (null, [$"the file is the tzdb {inside}, not {version}."]);
        }

        var failures = suite(database, clock.GetCurrentInstant().InUtc().Year);
        return failures.Count == 0 ? (database, []) : (null, failures);
    }

    /// <summary>Reads a stream to its end, failing when it has more than <paramref name="maxSize"/> bytes.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="maxSize">The most bytes accepted.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="InvalidDataException">The stream has more bytes.</exception>
    public static async Task<ReadOnlyMemory<byte>> ReadAsync(Stream stream, int maxSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxSize)
            {
                throw new InvalidDataException($"More than {maxSize} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
