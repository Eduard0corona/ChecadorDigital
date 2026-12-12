using System.Collections.ObjectModel;
using System.Collections.Immutable;
using System.Net;
using System.Text;
using Jornada.SharedKernel.Privacy;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.FxLogClean;

/// <summary>A value object that wraps a CURP: it needs a classification like any other type that can hold personal data.</summary>
/// <param name="Value">The CURP.</param>
internal readonly record struct Curp(string Value);

/// <summary>A class of our own that holds a name, classified member by member.</summary>
/// <param name="First">Personal data.</param>
/// <param name="Last">Personal data.</param>
internal sealed record ClassifiedName([property: PersonalData] string First, [property: PersonalData] string Last);

/// <summary>
/// A profile logged through <c>[LogProperties]</c> (not transitive), every member classified as a whole or a number: without Transitive the generator logs a member of a
/// type of our own with its <c>ToString()</c>, so the classification of its inner members would not apply.
/// </summary>
/// <param name="Curp">Classified as a whole.</param>
/// <param name="Website">Classified as a whole.</param>
/// <param name="Name">A nested class classified as a whole (its members are classified too, which only counts with Transitive).</param>
/// <param name="Visits">A number.</param>
/// <param name="Kind">An enumeration.</param>
internal sealed record ClassifiedProfile(
    [property: PersonalData] Curp Curp,
    [property: PersonalData] Uri Website,
    [property: PersonalData] ClassifiedName Name,
    int Visits,
    FxKind Kind);

/// <summary>
/// A type that contains itself (a linked node), logged without Transitive (the generator refuses a cycle with it, LOGGEN021): the member of its own type is logged whole, so
/// it is classified as a whole.
/// </summary>
internal sealed class ClassifiedNode
{
    [PersonalData]
    public string Label { get; set; } = string.Empty;

    [PersonalData]
    public ClassifiedNode? Next { get; set; }

    public override string ToString() => "node";
}

/// <summary>
/// Log declarations of the closed list of types that cannot identify a person on their own: nothing to classify, and the rule must not report any of them (a rule that
/// asks for a classification on everything would pass the violator for the wrong reason).
/// </summary>
internal sealed partial class NonIdentifyingLogs(ILogger<NonIdentifyingLogs> logger)
{
    [LoggerMessage(EventId = 20, Level = LogLevel.Information, Message = "Kind {Kind}")]
    public partial void EnumLogged(FxKind kind);

    [LoggerMessage(EventId = 21, Level = LogLevel.Information, Message = "Count {Count} {Big} {Small} {Flag}")]
    public partial void NumbersLogged(int count, long big, byte small, bool flag);

    [LoggerMessage(EventId = 22, Level = LogLevel.Information, Message = "At {At} for {Elapsed}")]
    public partial void NodaTimeLogged(Instant at, Duration elapsed);

    [LoggerMessage(EventId = 23, Level = LogLevel.Information, Message = "At {At} for {Span}")]
    public partial void ClockLogged(DateTimeOffset at, TimeSpan span);

    [LoggerMessage(EventId = 24, Level = LogLevel.Information, Message = "Maybe {Count} {Kind}")]
    public partial void NullableLogged(int? count, FxKind? kind);

    [LoggerMessage(EventId = 25, Level = LogLevel.Information, Message = "Numbers {Numbers} {More}")]
    public partial void NumbersCollectionLogged(IReadOnlyList<int> numbers, int[] more);

    [LoggerMessage(EventId = 26, Level = LogLevel.Information, Message = "Dynamic level {Count}")]
    public partial void DynamicLogged(LogLevel level, int count);

    [LoggerMessage(EventId = 27, Level = LogLevel.Information, Message = "Static {Count}")]
    public static partial void StaticLogged(ILogger target, int count);

    /// <summary>A logger of a type (<c>ILogger&lt;T&gt;</c>, not <c>ILogger</c> itself) is a logger: it implements the interface.</summary>
    [LoggerMessage(EventId = 28, Level = LogLevel.Information, Message = "Typed {Count}")]
    public static partial void TypedLoggerLogged(ILogger<NonIdentifyingLogs> target, int count);

    /// <summary>BCL collections of the three namespaces of the list (<c>Generic</c>, <c>ObjectModel</c>, <c>Immutable</c>) whose type arguments are all numbers.</summary>
    [LoggerMessage(EventId = 29, Level = LogLevel.Information, Message = "Collections {List} {Map} {Set}")]
    public partial void GenericCollectionsLogged(List<int> list, Dictionary<int, long> map, HashSet<int> set);

    [LoggerMessage(EventId = 52, Level = LogLevel.Information, Message = "Object model {Collection} {Readonly}")]
    public partial void ObjectModelCollectionsLogged(Collection<int> collection, ReadOnlyCollection<long> @readonly);

    [LoggerMessage(EventId = 53, Level = LogLevel.Information, Message = "Immutable {Array} {List}")]
    public partial void ImmutableCollectionsLogged(ImmutableArray<int> array, ImmutableList<long> list);
}

/// <summary>
/// The same types that the violator logs in the clear (a value object, a class of our own, a Uri, a dictionary of strings, an IPAddress, characters, a tuple, a pair, a
/// StringBuilder), each one CLASSIFIED: the rule must not report any of them.
/// </summary>
internal sealed partial class ClassifiedOpenTypeLogs(ILogger<ClassifiedOpenTypeLogs> logger)
{
    [LoggerMessage(EventId = 30, Level = LogLevel.Information, Message = "Curp {Curp}")]
    public partial void CurpLogged([PersonalData] Curp curp);

    [LoggerMessage(EventId = 31, Level = LogLevel.Information, Message = "Name {Name}")]
    public partial void NameLogged([PersonalData] ClassifiedName name);

    [LoggerMessage(EventId = 32, Level = LogLevel.Information, Message = "Uri {Uri}")]
    public partial void UriLogged([PersonalData] Uri uri);

    [LoggerMessage(EventId = 33, Level = LogLevel.Information, Message = "Tags {Tags}")]
    public partial void MapLogged([SensitiveData] Dictionary<string, string> tags);

    [LoggerMessage(EventId = 34, Level = LogLevel.Information, Message = "Address {Address}")]
    public partial void AddressLogged([PersonalData] IPAddress address);

    [LoggerMessage(EventId = 35, Level = LogLevel.Information, Message = "Chars {Chars}")]
    public partial void CharsLogged([PersonalData] char[] chars);

    [LoggerMessage(EventId = 36, Level = LogLevel.Information, Message = "Pair {Pair}")]
    public partial void TupleLogged([PersonalData] (string Name, string Value) pair);

    [LoggerMessage(EventId = 37, Level = LogLevel.Information, Message = "Entry {Entry}")]
    public partial void PairLogged([PersonalData] KeyValuePair<string, string> entry);

    [LoggerMessage(EventId = 38, Level = LogLevel.Information, Message = "Builder {Builder}")]
    public partial void BuilderLogged([SensitiveData] StringBuilder builder);

    [LoggerMessage(EventId = 39, Level = LogLevel.Information, Message = "Letter {Letter}")]
    public partial void CharLogged([PersonalData] char letter);

    [LoggerMessage(EventId = 40, Level = LogLevel.Information, Message = "Photo {Photo}")]
    public partial void PhotoLogged([SensitiveData] byte[] photo);

    [LoggerMessage(EventId = 42, Level = LogLevel.Information, Message = "Profile")]
    public partial void ProfileLogged([LogProperties] ClassifiedProfile profile);

    [LoggerMessage(EventId = 43, Level = LogLevel.Information, Message = "Node")]
    public partial void NodeLogged([LogProperties] ClassifiedNode node);
}
