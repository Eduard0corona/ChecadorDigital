using System.Net;
using System.Text;
using Jornada.SharedKernel.Privacy;
using Microsoft.Extensions.Logging;

namespace Jornada.FxLogViolator;

/// <summary>A value object that wraps a CURP, the shape of a natural domain type: the rule used to let it through because it is neither a string nor an id.</summary>
/// <param name="Value">The CURP, in the clear.</param>
internal readonly record struct Curp(string Value);

/// <summary>
/// A class of our own that holds a name: not a string, not an id, and still personal data. It overrides <c>ToString()</c>, which is how a developer makes it
/// loggable (the source generator of Microsoft.Gen.Logging refuses a parameter whose type has none, LOGGEN036) and what then writes the name in the clear.
/// </summary>
internal sealed class PersonName
{
    public string First { get; set; } = string.Empty;

    public string Last { get; set; } = string.Empty;

    public override string ToString() => $"{First} {Last}";
}

/// <summary>
/// A profile logged through <c>[LogProperties]</c>: value objects of our own (the same type twice), a <c>Uri</c>, a class of our own, a classified string and a number.
/// The members that wrap or hold text must be reported at any depth; the classified one and the number must not.
/// </summary>
/// <param name="Curp">A value object that wraps a string.</param>
/// <param name="Backup">The same value object type again: it is reported on its own path, not only on the first.</param>
/// <param name="Website">A BCL type that holds a string.</param>
/// <param name="Name">A class of our own with two strings.</param>
/// <param name="Alias">Classified: fine.</param>
/// <param name="Visits">A number: fine.</param>
internal sealed record OpenProfile(Curp Curp, Curp Backup, Uri Website, PersonName Name, [property: PersonalData] string Alias, int Visits);

/// <summary>
/// Log declarations whose parameter types are none of the ones the first version of rule R8 asked a classification for (a string, a <c>Guid</c>, a decimal number, an
/// <c>object</c>, a strongly typed id): each of them can still carry a person's data, and the default of the rule is now to ask for it.
/// </summary>
internal sealed partial class OpenTypeLogs(ILogger<OpenTypeLogs> logger)
{
    [LoggerMessage(EventId = 30, Level = LogLevel.Information, Message = "Curp {Curp}")]
    public partial void CurpLogged(Curp curp);

    [LoggerMessage(EventId = 31, Level = LogLevel.Information, Message = "Name {Name}")]
    public partial void PersonNameLogged(PersonName name);

    [LoggerMessage(EventId = 32, Level = LogLevel.Information, Message = "Uri {Uri}")]
    public partial void UriLogged(Uri uri);

    [LoggerMessage(EventId = 33, Level = LogLevel.Information, Message = "Tags {Tags}")]
    public partial void MapLogged(Dictionary<string, string> tags);

    [LoggerMessage(EventId = 34, Level = LogLevel.Information, Message = "Address {Address}")]
    public partial void AddressLogged(IPAddress address);

    [LoggerMessage(EventId = 35, Level = LogLevel.Information, Message = "Chars {Chars}")]
    public partial void CharsLogged(char[] chars);

    [LoggerMessage(EventId = 36, Level = LogLevel.Information, Message = "Pair {Pair}")]
    public partial void TupleLogged((string Name, string Value) pair);

    [LoggerMessage(EventId = 37, Level = LogLevel.Information, Message = "Entry {Entry}")]
    public partial void PairLogged(KeyValuePair<string, string> entry);

    [LoggerMessage(EventId = 38, Level = LogLevel.Information, Message = "Builder {Builder}")]
    public partial void BuilderLogged(StringBuilder builder);

    [LoggerMessage(EventId = 39, Level = LogLevel.Information, Message = "Letter {Letter}")]
    public partial void CharLogged(char letter);

    [LoggerMessage(EventId = 40, Level = LogLevel.Information, Message = "Photo {Photo}")]
    public partial void PhotoLogged(byte[] photo);

    [LoggerMessage(EventId = 41, Level = LogLevel.Information, Message = "Names {Names}")]
    public partial void NamesLogged(IReadOnlyList<PersonName> names);

    [LoggerMessage(EventId = 42, Level = LogLevel.Information, Message = "Profile")]
    public partial void ProfileLogged([LogProperties] OpenProfile profile);

    /// <summary>The Uri of this one is reviewed (the rule is given it in an allow list by the test).</summary>
    [LoggerMessage(EventId = 43, Level = LogLevel.Information, Message = "Endpoint {Endpoint}")]
    public partial void EndpointLogged(Uri endpoint);
}
