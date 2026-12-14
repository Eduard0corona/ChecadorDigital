using System.Globalization;
using NodaTime;

namespace Jornada.Modules.Notifications.Domain.Templating;

/// <summary>
/// The values of the variables of one notification, checked against the variables its event declares and written once, when set (05 §10.3: "variables
/// tipadas"). Obtained from <see cref="NotificationEventDefinition.NewValues"/>.
/// </summary>
/// <remarks>
/// Each value is checked by its type: a text cannot break a line nor carry a control or bidirectional character, a choice takes only one of its keys and a URL
/// must be absolute https without user information. Setting a variable the event does not declare, with the wrong type, or twice, is a defect of the caller
/// and throws.
/// </remarks>
internal sealed class TemplateValues
{
    /// <summary>The longest URL accepted, in characters.</summary>
    public const int MaxUrlLength = 2_048;

    private static readonly string[] WeekdayAbbreviations = ["lun", "mar", "mié", "jue", "vie", "sáb", "dom"];

    private readonly IReadOnlyDictionary<string, TemplateVariable> _variables;
    private readonly Dictionary<string, string> _written = new(StringComparer.Ordinal);

    internal TemplateValues(IReadOnlyDictionary<string, TemplateVariable> variables) => _variables = variables;

    /// <summary>The names of the variables that have a value.</summary>
    public IReadOnlyCollection<string> Names => _written.Keys;

    /// <summary>Sets a <see cref="VariableKind.Text"/> variable.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="value">The text: not blank, at most <see cref="TemplateVariable.MaxTextLength"/> characters, without control or bidirectional characters.</param>
    public TemplateValues Text(string name, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Declared(name, VariableKind.Text);
        if (string.IsNullOrWhiteSpace(value) || value.Length > TemplateVariable.MaxTextLength || value.Any(TemplateText.IsUnsafeCharacter))
        {
            throw new ArgumentException(
                $"The value of '{name}' is blank, longer than {TemplateVariable.MaxTextLength} characters or has a control or bidirectional character.",
                nameof(value));
        }

        return Set(name, value);
    }

    /// <summary>Sets a <see cref="VariableKind.Date"/> variable, written as "mié 12/11".</summary>
    /// <param name="name">Its name.</param>
    /// <param name="value">The date, already in the zone that gives it meaning (the workday date of RN-004, or a deadline in the zone of the worker).</param>
    public TemplateValues Date(string name, LocalDate value)
    {
        Declared(name, VariableKind.Date);
        return Set(name, string.Create(CultureInfo.InvariantCulture, $"{WeekdayAbbreviations[(int)value.DayOfWeek - 1]} {value.Day:00}/{value.Month:00}"));
    }

    /// <summary>Sets a <see cref="VariableKind.Count"/> variable, written as "1,234".</summary>
    /// <param name="name">Its name.</param>
    /// <param name="value">The count, 0 or more.</param>
    public TemplateValues Count(string name, int value)
    {
        Declared(name, VariableKind.Count);
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        return Set(name, value.ToString("#,0", CultureInfo.InvariantCulture));
    }

    /// <summary>Sets a <see cref="VariableKind.Choice"/> variable, written as the label of <paramref name="key"/>.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="key">One of its keys.</param>
    public TemplateValues Choice(string name, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var variable = Declared(name, VariableKind.Choice);
        if (!variable.Choices.TryGetValue(key, out var label))
        {
            throw new ArgumentException($"'{key}' is not a choice of '{name}'.", nameof(key));
        }

        return Set(name, label);
    }

    /// <summary>Sets a <see cref="VariableKind.Url"/> variable.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="value">An absolute https URL without user information.</param>
    public TemplateValues Url(string name, Uri value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Declared(name, VariableKind.Url);
        if (!value.IsAbsoluteUri || value.Scheme != Uri.UriSchemeHttps || value.UserInfo.Length > 0 || value.AbsoluteUri.Length > MaxUrlLength)
        {
            throw new ArgumentException($"The value of '{name}' is not an absolute https URL without user information.", nameof(value));
        }

        return Set(name, value.AbsoluteUri);
    }

    /// <summary>Whether these values were made for the variables of <paramref name="variables"/> (the same event).</summary>
    /// <param name="variables">The variables of an event.</param>
    internal bool BelongTo(IReadOnlyDictionary<string, TemplateVariable> variables) => ReferenceEquals(_variables, variables);

    /// <summary>The written value of a variable.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="written">Its value as the message shows it.</param>
    internal bool TryGetWritten(string name, out string written) => _written.TryGetValue(name, out written!);

    private TemplateVariable Declared(string name, VariableKind kind)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!_variables.TryGetValue(name, out var variable))
        {
            throw new ArgumentException($"The event declares no variable '{name}'.", nameof(name));
        }

        if (variable.Kind != kind)
        {
            throw new ArgumentException($"The variable '{name}' is {variable.Kind}, not {kind}.", nameof(name));
        }

        return variable;
    }

    private TemplateValues Set(string name, string written)
    {
        if (!_written.TryAdd(name, written))
        {
            throw new InvalidOperationException($"The variable '{name}' already has a value.");
        }

        return this;
    }
}
