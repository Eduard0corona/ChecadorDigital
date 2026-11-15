namespace Jornada.SharedKernel;

/// <summary>Shared rules for the strongly typed ids, so that each id type is only a thin wrapper.</summary>
internal static class StronglyTypedIds
{
    /// <summary>Length of the canonical hyphenated representation (<c>xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx</c>).</summary>
    private const int CanonicalLength = 36;

    internal static Guid NewGuid(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return Guid.CreateVersion7(timeProvider.GetUtcNow());
    }

    internal static Guid Require(Guid value) =>
        value == Guid.Empty ? throw new ArgumentException("An identifier must not be an empty UUID.", nameof(value)) : value;

    /// <summary>
    /// Strict parsing: only the canonical hyphenated form, with no braces, parentheses, whitespace or other layouts, and never the
    /// empty UUID. SUPUESTO: hexadecimal digits are accepted in either case and normalised to lower case on output (05 §14.8
    /// requires lower-case UUIDs on the wire, but rejecting an upper-case one adds nothing: it parses to the same value).
    /// </summary>
    internal static bool TryParse(string? text, out Guid value)
    {
        value = Guid.Empty;
        return text is { Length: CanonicalLength }
            && Guid.TryParseExact(text, "D", out value)
            && value != Guid.Empty;
    }

    /// <summary>Parses or throws. The message never echoes the input, which may come from an untrusted caller.</summary>
    internal static Guid Parse(string? text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text, out var value)
            ? value
            : throw new FormatException("The text is not a valid identifier (canonical lower-case UUID, not empty).");
    }
}
