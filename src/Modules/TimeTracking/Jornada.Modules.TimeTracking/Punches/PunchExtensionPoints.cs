using System.Net;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// What the punch path knows of a punch when it evaluates its methods and detects its signals (05 §7.1 steps 5 and 6): the worker, the channel, the type,
/// the trusted time, the clock of the device, the day (context, mode, rule, zone and schedule) and where the sequence of the worker was.
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="Channel">The channel the punch arrived by.</param>
/// <param name="Type">Its type.</param>
/// <param name="TrustedAt">Its official time (RN-007).</param>
/// <param name="DeviceWallClock">The clock of the device, as it was sent; null without one.</param>
/// <param name="Day">The day of the punch (<see cref="PunchDays"/>).</param>
/// <param name="Last">The last punch of the worker; null before the first one.</param>
/// <param name="Arrival">Where the sequence of the worker was when the punch arrived (RN-022, RN-005).</param>
/// <param name="ClientAddress">
/// The address of the client, as the trusted proxies gave it (SEC-020, ADR-IMP-001); null when they did not say who called.
/// </param>
/// <param name="Location">
/// The reading of the location the client sent, when the rule of the day asks for a location (<c>Geofence</c> or <c>FreeLocation</c>, RF-VER-001); null
/// without one or when the rule asks for none, whose reading the path does not keep (BLK-F1-010 part 10d-1).
/// </param>
internal sealed record PunchFacts(
    EmployeeId Employee,
    PunchChannel Channel,
    PunchType Type,
    Instant TrustedAt,
    OffsetDateTime? DeviceWallClock,
    PunchDay Day,
    LastPunch? Last,
    WorkState Arrival,
    IPAddress? ClientAddress,
    LocationReading? Location = null);

/// <summary>
/// What a method gave for a punch: its result (RN-142), and what the chain keeps of the check of the method <c>WebIp</c> (<c>ipCheck</c>, 05 §7.6) and of
/// the method <c>Geofence</c> (<c>geofence</c>, 05 §5.3, D34). The QR adds its own with its block (BLK-F1-023).
/// </summary>
/// <param name="Outcome">The result of the method.</param>
/// <param name="Ip">The check of the address; only from the evaluator of <c>WebIp</c>.</param>
/// <param name="Geofence">What the geofences of the work site said; only from the evaluator of <c>Geofence</c> (BLK-F1-010 part 10d-2).</param>
internal sealed record MethodEvaluation(MethodOutcome Outcome, IpCheck? Ip = null, GeofenceOutcome? Geofence = null);

/// <summary>
/// The evaluator of one method of verification (05 §7.1 step 5: <c>GeofenceEvaluator</c>, <c>WebIpEvaluator</c>, <c>RotatingQrEvaluator</c>,
/// <c>SelfieEvidenceEvaluator</c>...). The punch path calls the evaluators of the methods its rule asks for; a method without an evaluator is
/// <c>Indeterminate</c> (<see cref="PunchVerification"/>). Each concrete evaluator comes with its block (BLK-F1-007, 010, 023, 024) and registers itself
/// as a scoped service of this interface.
/// </summary>
internal interface IMethodEvaluator
{
    /// <summary>The method it evaluates; one evaluator per method.</summary>
    VerificationMethod Method { get; }

    /// <summary>The result of the method for the punch (RN-142). Never throws for a failed verification: that is a <c>Fail</c> or an <c>Indeterminate</c>.</summary>
    /// <param name="facts">The punch.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    ValueTask<MethodEvaluation> EvaluateAsync(PunchFacts facts, CancellationToken cancellationToken);
}

/// <summary>
/// A synchronous detector of risk signals (05 §7.1 step 6: integrity of the device, simulated location, accuracy, offline delay...). The detectors that
/// need only the punch and the last one of the worker (near duplicate, sequence and clock skew, <see cref="SyncDetectors"/>) run in the punch path
/// itself; each other detector comes with its block and registers itself as a scoped service of this interface. Its signals are in the catalogue of
/// 06 §3.6.1 (<see cref="RiskSignals"/>) and add to the score of the punch (RN-143); none blocks it (D18).
/// </summary>
internal interface IRiskSignalDetector
{
    /// <summary>The signals of the punch; empty when it detects none.</summary>
    /// <param name="facts">The punch.</param>
    IReadOnlyCollection<RiskSignal> Detect(PunchFacts facts);
}
