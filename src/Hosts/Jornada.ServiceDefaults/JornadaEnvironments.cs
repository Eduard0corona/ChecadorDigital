using Microsoft.Extensions.Hosting;

namespace Jornada.ServiceDefaults;

/// <summary>The one definition of the environments where a developer is at the keyboard and the safeguards of a deployed host relax.</summary>
internal static class JornadaEnvironments
{
    /// <summary>
    /// <c>Development</c>, <c>Test</c> and <c>Testing</c> (the ecosystem uses either of the last two). Anything else, including an
    /// unset environment, <c>Staging</c> and <c>Production</c>, is a deployed host and falls on the closed side.
    /// </summary>
    internal static bool IsDevelopmentOrTest(IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment("Test") || environment.IsEnvironment("Testing");
}
