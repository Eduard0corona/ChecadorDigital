using System.Text.RegularExpressions;

namespace Jornada.Modules.Notifications.Domain.Templating;

/// <summary>
/// The classification of a template variable (05 §10.3 and ADR-013 decision 6: <c>Public</c>, <c>Personal</c>, <c>Sensitive</c>). A push or e-mail template
/// reads only <see cref="Public"/> variables (PRV-029, D22, D26): those messages leave Mexico. Only the in-app template, stored in Mexico (06
/// ENT-Notification), reads the others.
/// </summary>
internal enum VariableClassification
{
    /// <summary>
    /// Says nothing about a person: an aggregated count, a closed label that names no detail of anyone's record, or a link that opens only after signing in.
    /// </summary>
    Public,

    /// <summary>
    /// Personal data (06 <b>DP</b>; <c>[PersonalData]</c> of SharedKernel): a name, and any detail of a person's record, such as the date or hour of a workday,
    /// the type of a punch, a reason, a comment, a result or coordinates.
    /// </summary>
    Personal,

    /// <summary>Sensitive data (06 <b>DS</b>, such as a medical reason) and secrets (<c>[SensitiveData]</c> of SharedKernel).</summary>
    Sensitive,
}

/// <summary>The type of the value of a variable: it fixes how the value is checked and how it is written (05 §10.3: "variables tipadas").</summary>
internal enum VariableKind
{
    /// <summary>A short line of free text, such as a name: at most <see cref="TemplateVariable.MaxTextLength"/> characters, without control characters.</summary>
    Text,

    /// <summary>A calendar date (NodaTime <c>LocalDate</c>), written in es-MX as the abbreviated day of the week and day/month: "mié 12/11".</summary>
    Date,

    /// <summary>A count, 0 or more, written with its thousands separated by commas: "1,234".</summary>
    Count,

    /// <summary>One key of a closed set, written as its fixed es-MX label: no free text reaches the message.</summary>
    Choice,

    /// <summary>An absolute https URL without user information, such as the link of an e-mail that opens only after signing in.</summary>
    Url,
}

/// <summary>A variable a notification template may insert: its name, its type and its classification (05 §10.3).</summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the name is lowercase <c>snake_case</c> in Spanish, like the variables of the agreement (<c>{razon_social}</c>, BLK-F1-020): a template is
/// text in es-MX that the owner reads.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a <see cref="VariableKind.Text"/> or <see cref="VariableKind.Date"/> variable is never <see cref="VariableClassification.Public"/>. In a
/// notification a free text is a name, a reason or a comment, and a date is a day of someone's record: both are personal data. Refusing them here closes the
/// door to a name or a date declared public by mistake reaching a push or an e-mail (fail closed).
/// </para>
/// </remarks>
internal sealed partial class TemplateVariable
{
    /// <summary>The longest <see cref="VariableKind.Text"/> value, in UTF-16 characters: a full name fits.</summary>
    public const int MaxTextLength = 200;

    private static readonly IReadOnlyDictionary<string, string> NoChoices = new Dictionary<string, string>(StringComparer.Ordinal);

    private TemplateVariable(string name, VariableKind kind, VariableClassification classification, IReadOnlyDictionary<string, string> choices)
    {
        Name = name;
        Kind = kind;
        Classification = classification;
        Choices = choices;
    }

    /// <summary>Its name, as a template writes it between <c>{{ }}</c>.</summary>
    public string Name { get; }

    /// <summary>The type of its value.</summary>
    public VariableKind Kind { get; }

    /// <summary>Its classification, which decides the channels that may read it.</summary>
    public VariableClassification Classification { get; }

    /// <summary>The keys of a <see cref="VariableKind.Choice"/> and their es-MX labels; empty for any other kind.</summary>
    public IReadOnlyDictionary<string, string> Choices { get; }

    /// <summary>A short line of free text (never <see cref="VariableClassification.Public"/>).</summary>
    /// <param name="name">Its name.</param>
    /// <param name="classification">Its classification.</param>
    public static TemplateVariable Text(string name, VariableClassification classification) => Create(name, VariableKind.Text, classification, NoChoices);

    /// <summary>A calendar date (never <see cref="VariableClassification.Public"/>).</summary>
    /// <param name="name">Its name.</param>
    /// <param name="classification">Its classification.</param>
    public static TemplateVariable Date(string name, VariableClassification classification) => Create(name, VariableKind.Date, classification, NoChoices);

    /// <summary>A count.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="classification">Its classification.</param>
    public static TemplateVariable Count(string name, VariableClassification classification) => Create(name, VariableKind.Count, classification, NoChoices);

    /// <summary>An absolute https URL.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="classification">Its classification.</param>
    public static TemplateVariable Url(string name, VariableClassification classification) => Create(name, VariableKind.Url, classification, NoChoices);

    /// <summary>One key of a closed set, written as its label.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="classification">Its classification.</param>
    /// <param name="choices">Each key (an identifier, such as the name of an enumeration member) and its es-MX label.</param>
    public static TemplateVariable Choice(string name, VariableClassification classification, IReadOnlyDictionary<string, string> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        if (choices.Count == 0)
        {
            throw new ArgumentException($"The choice variable '{name}' has no choices.", nameof(choices));
        }

        foreach (var (key, label) in choices)
        {
            if (!ChoiceKey().IsMatch(key))
            {
                throw new ArgumentException($"The key '{key}' of the choice variable '{name}' is not an identifier.", nameof(choices));
            }

            if (!TemplateText.IsSafeLiteral(label) || label.Contains('\n', StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"The label of '{key}' in the choice variable '{name}' is empty, spans lines or has a control character or a brace.",
                    nameof(choices));
            }
        }

        return Create(name, VariableKind.Choice, classification, new Dictionary<string, string>(choices, StringComparer.Ordinal));
    }

    private static TemplateVariable Create(string name, VariableKind kind, VariableClassification classification, IReadOnlyDictionary<string, string> choices)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!NamePattern().IsMatch(name))
        {
            throw new ArgumentException($"The variable name '{name}' is not lowercase snake_case.", nameof(name));
        }

        if (!Enum.IsDefined(kind) || !Enum.IsDefined(classification))
        {
            throw new ArgumentException($"The variable '{name}' has an unknown kind or classification.", nameof(name));
        }

        if (classification == VariableClassification.Public && kind is VariableKind.Text or VariableKind.Date)
        {
            throw new ArgumentException($"The {kind} variable '{name}' cannot be public: a free text or a date in a notification is about a person.", nameof(name));
        }

        return new(name, kind, classification, choices);
    }

    /// <summary>A variable name: lowercase <c>snake_case</c>, the same pattern a template token accepts.</summary>
    [GeneratedRegex(@"^[a-z][a-z0-9]*(?:_[a-z0-9]+)*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NamePattern();

    /// <summary>A key of a choice: an identifier, such as <c>ClockOut</c>.</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ChoiceKey();
}
