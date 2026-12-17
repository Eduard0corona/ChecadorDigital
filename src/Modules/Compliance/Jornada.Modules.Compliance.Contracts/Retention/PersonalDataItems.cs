using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// The canonical form of the ids of the items of an outcome, whose SHA-256 is <see cref="PersonalDataOutcome.ItemsSha256"/> and
/// <c>compl.PurgeLogEntry.ItemsSha256</c> (BLK-F1-033 §2 item 3, the verifiable result; fixed by part 33c-2): the entry proves which items it touched
/// without naming anyone, and whoever holds the ids recomputes it.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (version 1): the JSON array of the distinct ids as strings, in ascending ordinal order of their text, written as RFC 8785 (JCS)
/// writes it. A <see cref="Guid"/> is its 36 lower-case characters with hyphens (<c>"D"</c>); an integer key (the <c>bigint</c> identities of SQL) is its
/// invariant decimal. Those characters never need an escape, so the UTF-8 bytes are exactly <c>[</c>, each id between double quotes, separated by commas,
/// and <c>]</c>; no item is <c>[]</c>. The empty id is not an item.
/// </remarks>
public static class PersonalDataItems
{
    /// <summary>The longest id written as text.</summary>
    public const int MaxItemLength = 128;

    /// <summary>The canonical UTF-8 bytes of <paramref name="ids"/>.</summary>
    /// <param name="ids">The ids of the items, in any order, repeated or not.</param>
    /// <exception cref="ArgumentException">An id is the empty one.</exception>
    public static byte[] Canonical(IEnumerable<Guid> ids) => Write(Texts(ids));

    /// <summary>The canonical UTF-8 bytes of the integer keys <paramref name="ids"/>.</summary>
    /// <param name="ids">The keys of the items, in any order, repeated or not.</param>
    public static byte[] Canonical(IEnumerable<long> ids) => Write(Texts(ids));

    /// <summary>
    /// The canonical UTF-8 bytes of ids written as text: a composite key (<c>{notificationId}/Push</c>), or the text of a <see cref="Guid"/> or of an integer
    /// key as the other overloads write them (BLK-F1-033 part 33i-1a, the ids of the items an access delivers).
    /// </summary>
    /// <param name="ids">The ids of the items, in any order, repeated or not.</param>
    /// <exception cref="ArgumentException">An id is empty or has a character that is not an ASCII letter or digit, a hyphen or a slash.</exception>
    public static byte[] Canonical(IEnumerable<string> ids) => Write(Texts(ids));

    /// <summary>The SHA-256 of <see cref="Canonical(IEnumerable{string})"/> (32 bytes).</summary>
    /// <param name="ids">The ids of the items.</param>
    public static byte[] Sha256(IEnumerable<string> ids) => SHA256.HashData(Canonical(ids));

    /// <summary>The SHA-256 of <see cref="Canonical(IEnumerable{Guid})"/> (32 bytes).</summary>
    /// <param name="ids">The ids of the items.</param>
    public static byte[] Sha256(IEnumerable<Guid> ids) => SHA256.HashData(Canonical(ids));

    /// <summary>The SHA-256 of <see cref="Canonical(IEnumerable{long})"/> (32 bytes).</summary>
    /// <param name="ids">The keys of the items.</param>
    public static byte[] Sha256(IEnumerable<long> ids) => SHA256.HashData(Canonical(ids));

    /// <summary>The distinct texts of the ids, in ascending ordinal order.</summary>
    internal static SortedSet<string> Texts(IEnumerable<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var texts = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (id == Guid.Empty)
            {
                throw new ArgumentException("An item has an id, never the empty one.", nameof(ids));
            }

            texts.Add(id.ToString("D"));
        }

        return texts;
    }

    /// <summary>The distinct texts of the keys, in ascending ordinal order.</summary>
    internal static SortedSet<string> Texts(IEnumerable<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return new SortedSet<string>(ids.Select(static id => id.ToString(CultureInfo.InvariantCulture)), StringComparer.Ordinal);
    }

    /// <summary>The distinct texts of the ids, in ascending ordinal order, each checked by <see cref="ItemText"/>.</summary>
    internal static SortedSet<string> Texts(IEnumerable<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var texts = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            texts.Add(ItemText(id, nameof(ids)));
        }

        return texts;
    }

    /// <summary>
    /// <paramref name="id"/> when it is the text of an item: not empty, at most 128 characters, and only ASCII letters and digits, hyphens and the slash of
    /// a composite key, which JCS never escapes.
    /// </summary>
    /// <exception cref="ArgumentException">It is not.</exception>
    internal static string ItemText(string? id, string parameter)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MaxItemLength || !id.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '/'))
        {
            throw new ArgumentException("An item is an id: ASCII letters and digits, hyphens and the slash of a composite key, 128 characters at most.", parameter);
        }

        return id;
    }

    /// <summary>The SHA-256 of the canonical bytes of texts already distinct and ordered.</summary>
    internal static byte[] Digest(SortedSet<string> texts) => SHA256.HashData(Write(texts));

    private static byte[] Write(SortedSet<string> texts) => Encoding.UTF8.GetBytes("[" + string.Join(',', texts.Select(static text => $"\"{text}\"")) + "]");
}
