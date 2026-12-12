using System.Text;
using System.Text.RegularExpressions;

namespace Jornada.Modules.Notifications.Domain.Templating;

/// <summary>
/// One text of a notification template (a title, a subject or a body), parsed once: literal text and variables written as <c>{{ nombre }}</c>.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the grammar is the smallest subset of Liquid (05 §10.3, "Plantillas Liquid (Fluid)"): an output of one variable, <c>{{ name }}</c>, with
/// optional spaces inside the braces. No tags (<c>{% %}</c>), filters (<c>|</c>), properties (<c>a.b</c>), loops, includes or comments, and no brace at all in
/// the literal text, so a template cannot read anything that is not one of its declared variables and the set of variables a text reads is exactly its tokens
/// (the contract test of TST-075 relies on it). Every text accepted here is valid Liquid that Fluid renders the same way, so adopting Fluid later changes the
/// engine, not the templates.
/// </para>
/// <para>
/// Rendering is a single pass: a value is never parsed again, so a value that looks like a token is written literally. The output is plain text: it carries
/// no markup to escape, and the values cannot break a line (<see cref="TemplateValues"/>), so a title or an e-mail subject stays one line.
/// </para>
/// </remarks>
internal sealed partial class TemplateText
{
    /// <summary>The longest text accepted, in UTF-16 characters: far above a notification, which is a sentence or two.</summary>
    public const int MaxLength = 2_000;

    private readonly IReadOnlyList<Segment> _segments;

    private TemplateText(string source, IReadOnlyList<Segment> segments)
    {
        Source = source;
        _segments = segments;
        VariableNames = [.. segments.Where(static segment => segment.IsVariable).Select(static segment => segment.Text).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The text as written in the template.</summary>
    public string Source { get; }

    /// <summary>The names of the variables it inserts, without repetitions, in order of appearance.</summary>
    public IReadOnlyList<string> VariableNames { get; }

    /// <summary>The literal text, without the variables: what the template says by itself, whatever the values.</summary>
    public string LiteralText => string.Concat(_segments.Where(static segment => !segment.IsVariable).Select(static segment => segment.Text));

    /// <summary>Parses a text of one line, such as a title or an e-mail subject.</summary>
    /// <param name="source">The text.</param>
    /// <exception cref="ArgumentException">It is empty, too long, has a line break or a control character, or is not valid in the grammar.</exception>
    public static TemplateText Line(string source) => Parse(source, singleLine: true);

    /// <summary>Parses a text that may span lines (with <c>\n</c>), such as the body of an e-mail.</summary>
    /// <param name="source">The text.</param>
    /// <exception cref="ArgumentException">It is empty, too long, has a control character other than <c>\n</c>, or is not valid in the grammar.</exception>
    public static TemplateText Block(string source) => Parse(source, singleLine: false);

    /// <summary>Writes the text with the value of each variable.</summary>
    /// <param name="valueOf">The written value of a variable, by its name.</param>
    public string Render(Func<string, string> valueOf)
    {
        ArgumentNullException.ThrowIfNull(valueOf);
        var text = new StringBuilder();
        foreach (var segment in _segments)
        {
            text.Append(segment.IsVariable ? valueOf(segment.Text) : segment.Text);
        }

        return text.ToString();
    }

    /// <summary>
    /// Whether <paramref name="text"/> can be literal text of a template or a fixed label: not blank, no brace, no control character other than <c>\n</c> and
    /// no Unicode bidirectional override or isolate (which can make a text read differently from what it says).
    /// </summary>
    /// <param name="text">The text.</param>
    internal static bool IsSafeLiteral(string text) =>
        !string.IsNullOrWhiteSpace(text) && !text.Contains('{', StringComparison.Ordinal) && !text.Contains('}', StringComparison.Ordinal)
        && !text.Any(static c => c != '\n' && IsUnsafeCharacter(c));

    /// <summary>A control character or a bidirectional override or isolate (U+202A–U+202E, U+2066–U+2069).</summary>
    /// <param name="c">The character.</param>
    internal static bool IsUnsafeCharacter(char c) => char.IsControl(c) || c is >= '‪' and <= '‮' or >= '⁦' and <= '⁩';

    private static TemplateText Parse(string source, bool singleLine)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new ArgumentException("A template text cannot be empty.", nameof(source));
        }

        if (source.Length > MaxLength)
        {
            throw new ArgumentException($"A template text has at most {MaxLength} characters.", nameof(source));
        }

        if (singleLine && source.Contains('\n', StringComparison.Ordinal))
        {
            throw new ArgumentException($"The text '{source}' must be one line.", nameof(source));
        }

        var segments = new List<Segment>();
        var position = 0;
        foreach (Match token in Token().Matches(source))
        {
            AddLiteral(segments, source, source[position..token.Index]);
            segments.Add(new(token.Groups["name"].Value, IsVariable: true));
            position = token.Index + token.Length;
        }

        AddLiteral(segments, source, source[position..]);
        return new(source, segments);
    }

    private static void AddLiteral(List<Segment> segments, string source, string literal)
    {
        if (literal.Length == 0)
        {
            return;
        }

        if (literal.Contains('{', StringComparison.Ordinal) || literal.Contains('}', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"The text '{source}' has a brace outside a variable: only '{{{{ nombre }}}}' is accepted (no Liquid tags, filters or properties).",
                nameof(source));
        }

        if (literal.Any(static c => c != '\n' && IsUnsafeCharacter(c)))
        {
            throw new ArgumentException($"The text '{source}' has a control or bidirectional character.", nameof(source));
        }

        segments.Add(new(literal, IsVariable: false));
    }

    /// <summary>A variable token: <c>{{</c>, optional spaces, a lowercase <c>snake_case</c> name, optional spaces and <c>}}</c>.</summary>
    [GeneratedRegex(@"\{\{[ ]*(?<name>[a-z][a-z0-9]*(?:_[a-z0-9]+)*)[ ]*\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Token();

    /// <summary>A piece of the text: literal text, or the name of a variable.</summary>
    private sealed record Segment(string Text, bool IsVariable);
}
