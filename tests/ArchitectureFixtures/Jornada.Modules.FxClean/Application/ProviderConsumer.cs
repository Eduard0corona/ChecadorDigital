using Jornada.Modules.FxProvider.Contracts.Queries;

namespace Jornada.Modules.FxClean.Application;

/// <summary>Consumes the contracts of another module (allowed by rule 1).</summary>
internal sealed class ProviderConsumer(IFxProviderQueries queries)
{
    public int Count() => queries.CountWidgets();
}
