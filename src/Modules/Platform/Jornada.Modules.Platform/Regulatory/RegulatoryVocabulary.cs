using System.Text.RegularExpressions;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>The words of the catalogue (06 ENT-RegulatoryParameterSet, -Parameter, -StatutoryHoliday) and the formats of its dates and instants.</summary>
internal static partial class RegulatoryVocabulary
{
    public const string Draft = "Draft";
    public const string PendingSecondApproval = "PendingSecondApproval";
    public const string Published = "Published";
    public const string Withdrawn = "Withdrawn";
    public const string National = "National";
    public const string State = "State";

    /// <summary>The error codes of the module (07 §1.3 and its own).</summary>
    public const string InvalidStateTransition = "InvalidStateTransition";
    public const string ConflictOfInterest = "ConflictOfInterest";
    public const string RegulatoryParameterSetCodeTaken = "RegulatoryParameterSetCodeTaken";
    public const string StatutoryHolidayTaken = "StatutoryHolidayTaken";

    public const int MaxParameters = 500;
    public const int MaxHolidays = 200;

    public static readonly string[] Levels = ["F", "M", "S", "I"];
    public static readonly string[] Directions = ["Lower", "Higher", "None"];

    /// <summary>ISO dates (<c>2027-01-01</c>), exact: the text read is the text written.</summary>
    public static readonly LocalDatePattern DateText = LocalDatePattern.Iso;

    /// <summary>RFC 3339 instants in UTC with milliseconds, as the rest of the API.</summary>
    public static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>A date written exactly as <see cref="DateText"/> writes it, between 1970 and 9998.</summary>
    public static LocalDate? Date(string? text) =>
        text is not null && DateText.Parse(text) is { Success: true } parsed && DateText.Format(parsed.Value) == text && parsed.Value.Year is >= 1970 and <= 9998
            ? parsed.Value
            : null;

    [GeneratedRegex("^[A-Z0-9][A-Z0-9-]{0,63}$", RegexOptions.CultureInvariant)]
    public static partial Regex CodePattern();

    [GeneratedRegex("^[a-z][a-z0-9_.]{0,95}$", RegexOptions.CultureInvariant)]
    public static partial Regex KeyPattern();

    [GeneratedRegex("^holiday\\.[a-z][a-z0-9_]{0,39}$", RegexOptions.CultureInvariant)]
    public static partial Regex HolidayKeyPattern();

    // INEGI: the 32 states, 01 to 32.
    [GeneratedRegex("^(0[1-9]|[12][0-9]|3[0-2])$", RegexOptions.CultureInvariant)]
    public static partial Regex StateCodePattern();
}
