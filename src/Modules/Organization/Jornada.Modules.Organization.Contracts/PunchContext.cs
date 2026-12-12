using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// Where a worker punches at one instant and what the punch must pass (<see cref="IOrganizationQueries.GetPunchContextAsync"/>): identifiers, a zone, a
/// date and the rule of verification; never personal data.
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="EmploymentId">The labour relation in force (06 ENT-Employment).</param>
/// <param name="EmployerId">The employer of that relation (06 ENT-Employer): the one whose records hold the punch.</param>
/// <param name="WorkSiteId">The work site of the adscription in force (06 ENT-EmployeeAssignment).</param>
/// <param name="WorkSiteName">The name of that work site (06 ENT-WorkSite): of the company, shown on the receipt of the punch (07 <c>WorkSiteRef</c>).</param>
/// <param name="TimeZone">The IANA zone of that work site (06 ENT-WorkSite).</param>
/// <param name="Date">
/// The day on which the relation and the adscription are in force: the date of the instant in that zone, except while the next adscription, at a work site
/// of a zone further west, has not started yet in its own zone; then the last day of this one.
/// </param>
/// <param name="VerificationRule">
/// The rule of verification of the worker on <paramref name="Date"/> (RF-VER-010, RN-220), with every mode: the caller picks the mode of the day (RN-140).
/// </param>
/// <param name="Policies">The values of the policies of the worker on <paramref name="Date"/> that the punch path reads (BLK-F1-006).</param>
public sealed record PunchContext(
    EmployeeId Employee,
    Guid EmploymentId,
    Guid EmployerId,
    Guid WorkSiteId,
    string WorkSiteName,
    string TimeZone,
    LocalDate Date,
    EffectiveVerificationRule VerificationRule,
    PunchPolicies Policies);

/// <summary>
/// The values of the policies of a worker that decide what the punch path does with a punch (03 §12.3), each one from the most specific level that sets it
/// (RN-220) or the default of the platform.
/// </summary>
/// <param name="DuplicateWindow">
/// <c>Attendance.duplicate_window_seconds</c> (RN-023, P-4; 60 s by default, 0 to 60): a punch of the same type within it after the last one carries
/// <c>NearDuplicate</c>.
/// </param>
/// <param name="ClockSkewThreshold">
/// <c>Verification.clock_skew_threshold_seconds</c> (RN-008; 300 s by default): a clock of the device further than it from the trusted time carries
/// <c>ClockSkewExceeded</c>.
/// </param>
/// <param name="ReviewMinSeverity">
/// <c>Verification.review_min_severity</c> (RN-144; <c>Medium</c> by default): one of <see cref="RiskSeverities.All"/>. A signal of this severity or more
/// sends the punch to review.
/// </param>
/// <param name="RiskScoreThreshold"><c>Verification.risk_score_threshold</c> (RN-144; 50 by default): a score of this or more sends the punch to review.</param>
/// <param name="MissingClockOutGrace">
/// <c>Attendance.missing_clockout_grace_hours</c> (RN-005; 4 h by default): how long after the scheduled end a workday without its exit stays open.
/// </param>
/// <param name="OpenWorkdayMax">
/// <c>Attendance.open_workday_max_hours</c> (RN-005; 16 h by default): how long after its entry a workday without its exit stays open at most.
/// </param>
/// <param name="OfflineMaxWindow">
/// <c>Verification.offline_max_window_hours</c> (RN-008, D25; 72 h by default, 1 to 168): an offline punch that arrives later than it after its capture
/// carries <c>OfflineDelayExceeded</c>. <c>GET /time</c> gives it to the device (07 <c>ServerTime</c>), which warns before it passes.
/// </param>
/// <param name="MaxAccuracyM">
/// <c>Verification.max_accuracy_m</c> (RN-142; 100 m by default, 1 to 10,000): the coarsest reading of location that counts on its own. A coarser one
/// carries <c>LowLocationAccuracy</c> and, against a geofence, is <c>Indeterminate</c> unless its whole circle fits inside (BLK-F1-010).
/// </param>
/// <param name="MarginM">
/// <c>Verification.margin_m</c> (RN-142; 0 m by default, 0 to 10,000): the benefit of the doubt of RF-VER-002 at the edge of a geofence (BLK-F1-010).
/// </param>
/// <param name="ImpossibleTravelKmh">
/// <c>Verification.impossible_travel_kmh</c> (RN-147; 250 km/h by default, 1 to 2,000): a speed between two consecutive punches of a worker above it carries
/// <c>ImpossibleTravel</c> (BLK-F1-018 part 18d).
/// </param>
public sealed record PunchPolicies(
    Duration DuplicateWindow,
    Duration ClockSkewThreshold,
    string ReviewMinSeverity,
    int RiskScoreThreshold,
    Duration MissingClockOutGrace,
    Duration OpenWorkdayMax,
    Duration OfflineMaxWindow,
    int MaxAccuracyM,
    int MarginM,
    int ImpossibleTravelKmh);

/// <summary>The severities of a risk signal (06 §3.6.1, RN-143) as the choice of <c>Verification.review_min_severity</c> names them, from the least.</summary>
public static class RiskSeverities
{
    /// <summary>Weighs 0.</summary>
    public const string Info = "Info";

    /// <summary>Weighs 10.</summary>
    public const string Low = "Low";

    /// <summary>Weighs 30.</summary>
    public const string Medium = "Medium";

    /// <summary>Weighs 60.</summary>
    public const string High = "High";

    /// <summary>All of them, from the least to the most.</summary>
    public static IReadOnlyList<string> All { get; } = [Info, Low, Medium, High];
}
