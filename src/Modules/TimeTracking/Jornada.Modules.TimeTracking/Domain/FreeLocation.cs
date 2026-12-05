using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>
/// The method <c>FreeLocation</c> (RF-VER-003, RN-142 "Ubicación libre"): the location is captured without restricting where. A reading passes, however
/// coarse (a coarse one carries <c>LowLocationAccuracy</c>, RF-VER-001 CA2), and a simulated one passes too with <c>MockLocationDetected</c>, which sends the
/// punch to review (RF-VER-003 CA2). Without a reading (the permission denied, no fix before the timeout) the method fails: the punch is recorded "en
/// revisión" (D18), never discarded.
/// </summary>
internal static class FreeLocation
{
    /// <summary>The result of the method for <paramref name="reading"/>.</summary>
    public static MethodOutcome Outcome(LocationReading? reading) => reading is null ? MethodOutcome.Fail : MethodOutcome.Pass;
}
