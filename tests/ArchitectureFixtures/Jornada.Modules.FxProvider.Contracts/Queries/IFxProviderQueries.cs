namespace Jornada.Modules.FxProvider.Contracts.Queries;

/// <summary>A synchronous query of the provider (outside the approvals port).</summary>
public interface IFxProviderQueries
{
    /// <summary>Returns the number of widgets.</summary>
    int CountWidgets();
}
