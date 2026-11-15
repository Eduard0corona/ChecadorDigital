using System.Collections;

// A type of our own in the namespace of the BCL collections: nothing prevents a project from declaring it, and a name is not an origin.
namespace System.Collections.Generic;

/// <summary>A bag of values declared by this project in <c>System.Collections.Generic</c>. It holds a name, so logging it writes the name.</summary>
/// <typeparam name="T">The type of the values.</typeparam>
internal sealed class PersonBag<T>(string who) : IEnumerable<T>
{
    public string Who => who;

    public IEnumerator<T> GetEnumerator()
    {
        yield break;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => who;
}
