using Jornada.Modules.Platform.Domain.Regulatory;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>Where the published catalogue is read from (SQL in the hosts; a fixed one in the tests).</summary>
internal interface ICatalogSource
{
    /// <summary>The versions of the published sets and their days of mandatory rest.</summary>
    Task<CatalogSnapshot> LoadAsync(CancellationToken cancellationToken);
}
