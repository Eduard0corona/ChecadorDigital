using Jornada.Modules.FxProvider;

namespace Jornada.Modules.FxR1Violator;

/// <summary>Violates rule 1: uses a type of the internal project of another module.</summary>
public static class InternalConsumer
{
    /// <summary>Calls into the internal project of FxProvider.</summary>
    public static string Reach() => FxProviderInternalService.Describe();
}
