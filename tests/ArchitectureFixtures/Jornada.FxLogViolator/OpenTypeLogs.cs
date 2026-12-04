using System.Net;
using System.Text;
using Jornada.SharedKernel;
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
/// <param name="Previous">A nullable of a value object of our own: it is followed into its own members like the non-nullable one.</param>
/// <param name="Employee">A strongly typed id: a leaf (it is classified as a whole), not followed into its own members.</param>
/// <param name="History">An array of a value object of our own: a leaf too (the members of an array type are not the ones of its elements).</param>
internal sealed record OpenProfile(Curp Curp, Curp Backup, Uri Website, PersonName Name, [property: PersonalData] string Alias, int Visits, Curp? Previous, EmployeeId Employee, Curp[] History);

/// <summary>
/// A profile whose data is in public FIELDS and in properties. The generator of <c>[LogProperties]</c> logs only the properties (it refuses a type with none, LOGGEN020), and
/// the rule reads the fields too, because a field is as public as a property and a later version of the generator could log it: an unclassified string field, a classified one and a
/// field of a type of our own.
/// </summary>
internal sealed class FieldProfile
{
    /// <summary>An unclassified string in a public field: reported.</summary>
    public string Handle = string.Empty;

    /// <summary>A classified string in a public field: fine.</summary>
    [PersonalData]
    public string Alias = string.Empty;

    /// <summary>A value object of our own in a public field: the parameter is not transitive, so it is logged whole and needs its classification as a whole.</summary>
    public Curp Owner = new("none");

    /// <summary>A number in a property: fine (and it is what makes the type loggable for the generator).</summary>
    public int Visits { get; set; }

    public override string ToString() => "profile";
}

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

#pragma warning disable EXTEXP0003 // Fixture de R8: Transitive es experimental en Microsoft.Extensions.Telemetry.Abstractions y la regla debe leerlo.
    /// <summary>Transitive: the generator logs the members of the types of our own one by one, so the rule follows them at any depth.</summary>
    [LoggerMessage(EventId = 42, Level = LogLevel.Information, Message = "Profile")]
    public partial void ProfileLogged([LogProperties(Transitive = true)] OpenProfile profile);
#pragma warning restore EXTEXP0003

    /// <summary>Not transitive (the default): every member of a type of our own is logged whole with its ToString(), so it is a leaf that needs its classification.</summary>
    [LoggerMessage(EventId = 52, Level = LogLevel.Information, Message = "Profile whole")]
    public partial void ProfileWholeLogged([LogProperties] OpenProfile profile);

    /// <summary>The Uri of this one is reviewed (the rule is given it in an allow list by the test).</summary>
    [LoggerMessage(EventId = 43, Level = LogLevel.Information, Message = "Endpoint {Endpoint}")]
    public partial void EndpointLogged(Uri endpoint);

    /// <summary>A BCL collection with ONE argument in the list and one outside it (a string key): all the arguments must be in the list, not any.</summary>
    [LoggerMessage(EventId = 44, Level = LogLevel.Information, Message = "Counts {Counts}")]
    public partial void MixedCountsLogged(Dictionary<string, int> counts);

    /// <summary>A type of our own that declares itself in System.Collections.Generic: a namespace is no proof of being the BCL's, and its argument (an int) is in the list.</summary>
    [LoggerMessage(EventId = 45, Level = LogLevel.Information, Message = "Bag {Bag}")]
    public partial void BorrowedNamespaceLogged(PersonBag<int> bag);

    /// <summary>A type of our own that declares itself as <c>NodaTime.Duration</c> and holds a name: a full name is no proof of being NodaTime's.</summary>
    [LoggerMessage(EventId = 53, Level = LogLevel.Information, Message = "Elapsed {Elapsed}")]
    public partial void BorrowedNodaTimeLogged(global::NodaTime.Duration elapsed);

    /// <summary>A pair of numbers: <c>KeyValuePair</c> is in the namespace of the BCL collections but it is not a collection.</summary>
    [LoggerMessage(EventId = 46, Level = LogLevel.Information, Message = "Pair {Pair}")]
    public partial void NumberPairLogged(KeyValuePair<int, int> pair);

    /// <summary>An <c>ArraySegment</c> of numbers: it is enumerable, but it lives in <c>System</c>, which is not one of the namespaces of the closed list.</summary>
    [LoggerMessage(EventId = 47, Level = LogLevel.Information, Message = "Segment {Segment}")]
    public partial void SegmentLogged(ArraySegment<int> segment);

    /// <summary>A date and time: a birth date or a punch time can identify a person, so it is not on the closed list.</summary>
    [LoggerMessage(EventId = 48, Level = LogLevel.Information, Message = "At {When}")]
    public partial void DateLogged(DateTime when);

    /// <summary>A sequence of signed bytes is a sequence of bytes like <c>byte[]</c> (a photo, a signature).</summary>
    [LoggerMessage(EventId = 50, Level = LogLevel.Information, Message = "Signed {Bytes}")]
    public partial void SignedBytesLogged(sbyte[] bytes);

    /// <summary>A <c>[LogProperties]</c> object with public fields.</summary>
    [LoggerMessage(EventId = 51, Level = LogLevel.Information, Message = "Fields")]
    public partial void FieldsLogged([LogProperties] FieldProfile profile);
}
