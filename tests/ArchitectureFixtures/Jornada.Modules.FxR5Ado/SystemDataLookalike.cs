// A namespace under System.Data on purpose: the rule looks at the members of the types of the ADO.NET namespaces, and Fill / Update / FillSchema are only the ones of a data adapter.
namespace System.Data.FxLookalikes;

/// <summary>A local type in a System.Data namespace that is not a data adapter. Never executed.</summary>
internal sealed class Grid
{
    private int total;

    public int Fill(int rows) => total += rows;

    public int FillSchema(int rows) => total += rows * 2;

    public int Update(int rows) => total -= rows;
}

/// <summary>A type whose name CONTAINS "Command" without ending in it, with a constructor that takes a string: not a command, not reported.</summary>
internal sealed class CommandLog(string text)
{
    public string Text => text;
}

/// <summary>A type whose name ends in "command" in lower case, with a constructor that takes a string: the suffix of a command type is compared exactly, not reported.</summary>
internal sealed class Textcommand(string text)
{
    public string Text => text;
}

/// <summary>A type whose name CONTAINS "DataAdapter" without ending in it, with a constructor that takes a string: not an adapter, not reported.</summary>
internal sealed class DataAdapterInfo(string text)
{
    public string Text => text;
}

/// <summary>A type whose name ends in "dataadapter" in lower case, with a constructor that takes a string: the suffix of an adapter type is compared exactly, not reported.</summary>
internal sealed class Textdataadapter(string text)
{
    public string Text => text;
}
