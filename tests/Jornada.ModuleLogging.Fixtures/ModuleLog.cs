using Jornada.SharedKernel.Privacy;
using Microsoft.Extensions.Logging;

namespace Jornada.ModuleLogging.Fixtures;

/// <summary>
/// A log statement declared the way a module or the application layer writes one: every parameter that can carry personal data is
/// classified with the attributes of <c>Jornada.SharedKernel.Privacy</c>. This assembly references SharedKernel and nothing else of
/// the platform, so redaction of these values depends only on what SharedKernel flows to its dependents.
/// </summary>
public static partial class ModuleLog
{
    /// <summary>Category the fixture logs under.</summary>
    public const string Category = "Jornada.ModuleLogging.Fixtures";

    /// <summary>Logs the registration of a worker with a personal e-mail, a CURP and a token (all fake in tests).</summary>
    [LoggerMessage(
        EventId = 200,
        Level = LogLevel.Information,
        Message = "Worker registered employee={EmployeeId} email={Email} curp={Curp} token={Token} channel={Channel}")]
    public static partial void WorkerRegistered(
        ILogger logger,
        [PseudonymizedId] Guid employeeId,
        [PersonalData] string email,
        [PersonalData] string curp,
        [SensitiveData] string token,
        string channel);
}
