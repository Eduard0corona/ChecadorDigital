using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>An anomaly the pairing found (RN-022): a punch that is missing or one out of sequence.</summary>
internal abstract record PairingAnomaly;

/// <summary>
/// A punch that is missing (RN-022, RN-025 <c>MissingPunch</c>): a <c>ClockOut</c> with no segment open (<c>ClockIn</c>), or a segment or a break still
/// open after the last punch (<c>ClockOut</c>, <c>BreakEnd</c>). The engine reports it and never invents the punch (P-1): only a correction
/// <c>AddPunch</c> accepted or a late punch resolves it (RN-025).
/// </summary>
/// <param name="Missing">The type of the punch that is missing.</param>
/// <param name="RelatedPunchId">The punch it was detected by: the <c>ClockOut</c> left unpaired, the <c>ClockIn</c> of the open segment or the
/// <c>BreakStart</c> of the open break.</param>
internal sealed record MissingPunch(PunchTypeCode Missing, Guid RelatedPunchId) : PairingAnomaly;

/// <summary>
/// A punch out of sequence (RN-022 "otro caso", RN-024 <c>OutOfSequence</c>): it is kept (P-4) and not paired, and it goes "en revisión" (D18). The
/// engine only reports it: whoever persists the workday (BLK-F1-017) records the change of status.
/// </summary>
/// <param name="PunchId">The punch.</param>
internal sealed record OutOfSequence(Guid PunchId) : PairingAnomaly;
