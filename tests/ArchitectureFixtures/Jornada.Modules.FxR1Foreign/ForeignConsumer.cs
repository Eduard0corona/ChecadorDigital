using FxForeignLib;

namespace Jornada.Modules.FxR1Foreign;

/// <summary>Violates rule 1: uses a type of a project of the repository whose name has no Jornada. prefix.</summary>
public static class ForeignConsumer
{
    /// <summary>Calls into the project that no rule inspects.</summary>
    public static string Reach() => ForeignThing.Describe();
}
