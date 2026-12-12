using System.Reflection;

namespace Jornada.Api.OpenApi;

/// <summary>Detects that the process is the build-time OpenAPI generator and not the real application.</summary>
internal static class OpenApiBuildMode
{
    // Entry assembly of Microsoft.Extensions.ApiDescription.Server's tool: the documented way to tell the generator apart.
    private const string GeneratorAssemblyName = "GetDocument.Insider";

    internal static bool IsActive { get; } =
        string.Equals(Assembly.GetEntryAssembly()?.GetName().Name, GeneratorAssemblyName, StringComparison.Ordinal);
}
