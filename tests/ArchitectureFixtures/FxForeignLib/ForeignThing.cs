namespace FxForeignLib;

/// <summary>A type of a first-party project that no rule inspects (it is not under src/ and its name has no Jornada. prefix).</summary>
public static class ForeignThing
{
    /// <summary>Anything: the module that references this project uses it so that the compiler keeps the reference.</summary>
    public static string Describe() => "foreign";
}
