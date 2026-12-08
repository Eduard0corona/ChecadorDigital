using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Contracts;

/// <summary>
/// The synchronous queries other modules make to TimeTracking (05 §3.4): read only, in the tenant of the request, with identifiers only (never personal
/// data). The calculation of the workday (Attendance, BLK-F1-017) reads the punches of a worker here.
/// </summary>
public interface ITimeTrackingQueries
{
    /// <summary>
    /// The punches of <paramref name="employee"/> whose time in force falls in <paramref name="interval"/> (start included, end excluded), with their
    /// values in force (06 ENT-PunchView: the original with the corrections applied, RN-162) and their status in force (RN-180), the invalidated ones
    /// included: the calculation leaves them out of the hours (RN-020) but marks the workday they fall in. In the order of RN-021 by time, then by the
    /// instant the server received them, then by id; the calculation orders them again by type (RN-021).
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="interval">A bounded interval of instants.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<IReadOnlyList<PunchInForce>> GetPunchesInForceAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken);

    /// <summary>
    /// The punches of <paramref name="employee"/> as the export for the authority writes them (RF-AUT-001, RF-AUT-002; BLK-F1-029): the same punches and
    /// order as <see cref="GetPunchesInForceAsync"/>, the invalidated ones included (the file shows their status), with what the punch recorded about its
    /// time, channel, verification and place. The exact coordinates come only when <paramref name="withCoordinates"/> is true (the request included them
    /// with its justification, RF-AUT-002 CA2) and only while the reading is kept: not suppressed and before its <c>RetainUntilUtc</c> (06
    /// ENT-PunchLocation, D34). They are decrypted here, in memory, and never logged.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="interval">A bounded interval of instants.</param>
    /// <param name="withCoordinates">Whether to read the exact coordinates.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<IReadOnlyList<PunchForExport>> GetPunchesForExportAsync(
        EmployeeId employee,
        Interval interval,
        bool withCoordinates,
        CancellationToken cancellationToken);
}

/// <summary>A punch as the export for the authority writes it (06 ENT-Punch and ENT-PunchView; RF-AUT-002).</summary>
/// <param name="Punch">The punch with its values in force, as the calculation reads it.</param>
/// <param name="Folio">Its readable folio (<c>J-XXXXX-XXXXX</c>, RF-MAR-012).</param>
/// <param name="EmployerId">The employer of the relation it was recorded under.</param>
/// <param name="WorkSiteId">The work site of the assignment it was recorded under.</param>
/// <param name="CaptureTimeZone">The IANA zone where it was captured: the zone of the local time (Z6).</param>
/// <param name="ReferenceTimeZone">The IANA reference zone of its workday (Z7).</param>
/// <param name="DeviceClock">The wall clock of the device or the browser with its offset, as it declared it; null in a correction.</param>
/// <param name="TimeSource">Where its official time came from (06 <c>TrustedTimeSource</c>, such as <c>ServerReceipt</c>).</param>
/// <param name="TimeEvidenceStatus">
/// How certain that time is (06 <c>TimeEvidenceStatus</c>): an estimate is written as one and never as certified (RN-007).
/// </param>
/// <param name="CapturedOffline">Whether it was captured without connection.</param>
/// <param name="Channel">The channel (06 <c>Channel</c>, such as <c>Web</c> or <c>Correction</c>).</param>
/// <param name="VerificationOutcome">The outcome of its verification methods (RN-140).</param>
/// <param name="MunicipalityCode">The INEGI code of the municipality of the reading, when it had one (D34).</param>
/// <param name="GeofenceResult">The result of the geofence, when it was evaluated (D34).</param>
/// <param name="LedgerSeq">Its position in the chain of the worker (05 §5.5): the export declares its cut by it (05 §11.4).</param>
/// <param name="Coordinates">The exact coordinates, only when they were asked and are kept; null otherwise.</param>
public sealed record PunchForExport(
    PunchInForce Punch,
    string Folio,
    Guid EmployerId,
    Guid WorkSiteId,
    string CaptureTimeZone,
    string ReferenceTimeZone,
    OffsetDateTime? DeviceClock,
    string TimeSource,
    string TimeEvidenceStatus,
    bool CapturedOffline,
    string Channel,
    string VerificationOutcome,
    string? MunicipalityCode,
    string? GeofenceResult,
    long LedgerSeq,
    PunchCoordinates? Coordinates);

/// <summary>The exact coordinates of a punch (06 ENT-PunchLocation <c>CoordinatesCipher</c>), decrypted for the export that asked for them.</summary>
/// <param name="Latitude">The latitude, in degrees.</param>
/// <param name="Longitude">The longitude, in degrees.</param>
/// <param name="AccuracyM">The accuracy the phone reported, in metres.</param>
/// <param name="Mocked">Whether the device marked the reading as simulated (<c>MockLocationDetected</c>).</param>
/// <param name="Approximate">Whether the person allowed only an approximate location (<c>ApproximateLocationOnly</c>).</param>
public sealed record PunchCoordinates(decimal Latitude, decimal Longitude, int AccuracyM, bool Mocked, bool Approximate);

/// <summary>A punch with its values in force (06 ENT-PunchView), as the calculation of the workday reads it.</summary>
/// <param name="PunchId">The punch (06 ENT-Punch).</param>
/// <param name="Type">Its type in force.</param>
/// <param name="At">Its time in force: the official time (RN-007) or the corrected one (RN-162).</param>
/// <param name="ReceivedAt">When the server received it (<c>ReceivedAtUtc</c>): the third key of the order of RN-021.</param>
/// <param name="Status">Its status in force (RN-180).</param>
/// <param name="Corrected">Whether a correction changed or added it (<c>IsCorrected</c>, RN-162).</param>
/// <param name="Disputed">Whether an <c>EmployerResolved</c> correction affects it (<c>IsDisputed</c>, RN-162).</param>
/// <param name="BreakType">The type of break, on a <c>BreakStart</c> when the worker gave it; null otherwise.</param>
/// <param name="WorkdayDate">
/// The workday date an accepted <c>ReassignWorkdayDate</c> gave it (06 ENT-PunchView <c>WorkdayDate</c>, RN-160); null while the calculation gives it
/// its date (RN-004). The calculation puts its workday on that date.
/// </param>
public sealed record PunchInForce(
    Guid PunchId,
    PunchTypeCode Type,
    Instant At,
    Instant ReceivedAt,
    PunchStatusCode Status,
    bool Corrected,
    bool Disputed,
    PunchBreakTypeCode? BreakType,
    LocalDate? WorkdayDate = null);

/// <summary>The type of break of a <c>BreakStart</c> (06 ENT-Punch <c>BreakType</c>, RN-026). The numbers are the wire format: a new type takes a new number.</summary>
public enum PunchBreakTypeCode
{
    /// <summary>A meal.</summary>
    Meal = 0,

    /// <summary>A rest.</summary>
    Rest = 1,

    /// <summary>A personal break.</summary>
    Personal = 2,

    /// <summary>A break to nurse (art. 170 fr. IV).</summary>
    Lactation = 3,

    /// <summary>A trip that does not count.</summary>
    UncountedTravel = 4,
}
