// A type of our own in the namespace of NodaTime: a name is not an origin (the same evasion as the MINOR of #128 in rule 7).
namespace NodaTime;

/// <summary>A "duration" declared by this project as <c>NodaTime.Duration</c>. It holds a name, so logging it writes the name.</summary>
/// <param name="Who">Personal data.</param>
internal sealed record Duration(string Who)
{
    public override string ToString() => Who;
}
