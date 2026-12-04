using System.Text.Json.Serialization;

namespace Jornada.Modules.TimeTracking.Punches;

// The request and the responses of the provisional punch endpoints (10 BLK-F0-012), with the names and the shape of 07 §4 (API-Punches) restricted to
// what the skeleton records: the web channel, online, without verification and without the hash chain. BLK-F1-006 extends them to the whole contract
// (signed envelope, evidence, status, verification, folio and fingerprint) and replaces the code behind them.

// The types say what the contract requires, so the document and the generated client publish it; a body that leaves something out still deserializes (to
// null) and the validator answers it with the field.
//
// A member the skeleton does not store (evidence, comment, segmentKind, deviceId, employeeId, deviceSeq or any other) is refused with 400 instead of
// ignored: ignoring it would accept with 201 what is then lost, and would let the same key with another comment or another evidence pass as the same
// envelope (RN-023 b), because the envelope is compared through the columns it fills.

/// <summary><c>POST /punches</c> (07 <c>PunchSubmission</c>): the envelope and its signature, which the web never sends.</summary>
/// <param name="Envelope">The envelope.</param>
/// <param name="Signature">Always null: the skeleton records the web channel only, and there is no device to verify a signature yet.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PunchSubmission(PunchEnvelope Envelope, string? Signature);

/// <summary>The envelope of the web (07 <c>PunchEnvelope</c>, "Web": no device, the worker comes from the session, the time is the wall clock only).</summary>
/// <param name="V">The version of the envelope: 1.</param>
/// <param name="ClientPunchId">The key of idempotency the client mints (UUIDv7, RN-023).</param>
/// <param name="Type"><c>ClockIn</c>, <c>ClockOut</c>, <c>BreakStart</c>, <c>BreakEnd</c>.</param>
/// <param name="Time">The clock of the browser.</param>
/// <param name="CaptureTz">The IANA zone of the browser.</param>
/// <param name="BreakType">Only with <c>BreakStart</c>: <c>Meal</c>, <c>Rest</c>, <c>Personal</c>, <c>Lactation</c>, <c>UncountedTravel</c>.</param>
/// <param name="AppVersion">The version of the client.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PunchEnvelope(int V, Guid ClientPunchId, string Type, EnvelopeTime Time, string CaptureTz, string? BreakType = null, string? AppVersion = null);

/// <summary>The clock of the client (07 <c>EnvelopeTime</c>); the web sends the wall clock only.</summary>
/// <param name="DeviceWallClock">RFC 3339 with its offset, such as <c>2027-01-15T09:02:30.000-06:00</c>. Kept, never used as the official time.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record EnvelopeTime(string DeviceWallClock);

/// <summary>The answer of <c>POST /punches</c> (07 <c>PunchSubmissionResult</c>).</summary>
/// <param name="Outcome"><c>Accepted</c> (201) or <c>Duplicate</c> (200, the original punch).</param>
/// <param name="ServerInstant">The instant of the server when it answered (RFC 3339 UTC with milliseconds).</param>
/// <param name="Punch">The punch.</param>
internal sealed record PunchSubmissionResult(string Outcome, string ServerInstant, PunchSummary Punch);

/// <summary>A page of the own punches (07 <c>PunchPage</c>), newest first.</summary>
/// <param name="Items">The punches of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record PunchPage(IReadOnlyList<PunchSummary> Items, string? NextCursor);

/// <summary>A punch (07 <c>PunchSummary</c>, the part the skeleton records).</summary>
/// <param name="PunchId">The id of the server.</param>
/// <param name="ClientPunchId">The key of the client.</param>
/// <param name="Type">The type.</param>
/// <param name="BreakType">The type of break, only with <c>BreakStart</c>.</param>
/// <param name="OccurredAt">The official time (RN-007), RFC 3339 UTC with milliseconds.</param>
/// <param name="OccurredAtSource">Where the official time comes from: <c>ServerReceipt</c> online.</param>
/// <param name="TimeEvidenceStatus"><c>ServerObserved</c>: the server observed the time; any other status is an estimate (RN-007).</param>
/// <param name="IsEstimated">Whether the time is an estimate; never online.</param>
/// <param name="TimeBound">The window of the time; online, both ends are the receipt.</param>
/// <param name="Local">The official time in the zone of the place of capture.</param>
internal sealed record PunchSummary(
    Guid PunchId,
    Guid ClientPunchId,
    string Type,
    string? BreakType,
    string OccurredAt,
    string OccurredAtSource,
    string TimeEvidenceStatus,
    bool IsEstimated,
    TimeBound TimeBound,
    LocalTimes Local);

/// <summary>The window of the official time (07 <c>TimeBound</c>).</summary>
/// <param name="NotBefore">The earliest instant, or null when nothing bounds it.</param>
/// <param name="NotAfter">The latest instant.</param>
internal sealed record TimeBound(string? NotBefore, string NotAfter);

/// <summary>
/// The official time on the wall of the place of capture (07 <c>LocalTimes</c>, without the zone of reference, which comes from the schedule of the worker:
/// BLK-F1-004).
/// </summary>
/// <param name="CaptureTime">RFC 3339 with the offset of the zone, such as <c>2027-01-15T09:02:11.482-06:00</c>.</param>
/// <param name="CaptureTimeZone">The IANA zone.</param>
internal sealed record LocalTimes(string CaptureTime, string CaptureTimeZone);

/// <summary>
/// The answer of <c>GET /me/punch-context</c> (07 API-Me), as far as the web needs it: the work mode of the day and its channels (RF-VER-010, RN-141).
/// SUPUESTO: 07 gives this endpoint no schema; the rest of its row (the methods of the rule by type, the geofences, the schedule of today and tomorrow,
/// the offline window, the clock threshold and the next action) comes with the app (BLK-F1-012), which is who needs it.
/// </summary>
/// <param name="Status"><c>Active</c>, or <c>InactiveEmployment</c> without a labour relation in force now (the reason of 07 §4); then no day.</param>
/// <param name="ServerInstant">The instant of the server the day is read at (RFC 3339 UTC with milliseconds).</param>
/// <param name="Date">The date of that instant in the zone of the work site (<c>2027-01-15</c>); null without a relation in force.</param>
/// <param name="TimeZone">The IANA zone of the work site; null without a relation in force.</param>
/// <param name="WorkMode">The work mode of the day (RN-140): <c>OnSite</c>, <c>Remote</c> or <c>Field</c>, never <c>Hybrid</c>; null without a relation in force.</param>
/// <param name="Channels">
/// The channels the rule of verification offers in that mode (<c>App</c>, <c>Kiosk</c>, <c>Web</c>), once each and in that order; empty without a relation
/// in force. The web offers its button only when <c>Web</c> is here.
/// </param>
internal sealed record MyPunchContext(string Status, string ServerInstant, string? Date, string? TimeZone, string? WorkMode, IReadOnlyList<string> Channels);
