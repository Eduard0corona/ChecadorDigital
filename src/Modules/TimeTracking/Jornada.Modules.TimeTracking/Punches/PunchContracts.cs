using System.Text.Json.Serialization;

namespace Jornada.Modules.TimeTracking.Punches;

// The request and the responses of the punch endpoints, with the names and the shape of 07 §4 (API-Punches). The request is the one of the web (10
// BLK-F0-012): online, without a device, a signature or evidence; the app and the kiosk widen it with their blocks (BLK-F1-011 to 013). The responses carry
// the whole PunchSummary of 07 since BLK-F1-006 part 6f: folio, status, verification, work site and fingerprint.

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

/// <summary>A punch (07 <c>PunchSummary</c>): what the worker and the receipt see of it (RF-MAR-012).</summary>
/// <param name="PunchId">The id of the server.</param>
/// <param name="ClientPunchId">The key of the client.</param>
/// <param name="Folio">The readable folio (06 ENT-Punch, <c>J-XXXXX-XXXXX</c>).</param>
/// <param name="Type">The type.</param>
/// <param name="BreakType">The type of break, only with <c>BreakStart</c>.</param>
/// <param name="OccurredAt">The official time (RN-007), RFC 3339 UTC with milliseconds.</param>
/// <param name="OccurredAtSource">Where the official time comes from: <c>ServerReceipt</c> online.</param>
/// <param name="TimeEvidenceStatus"><c>ServerObserved</c>: the server observed the time; any other status is an estimate (RN-007).</param>
/// <param name="IsEstimated">Whether the time is an estimate; never online.</param>
/// <param name="TimeBound">The window of the time; online, both ends are the receipt.</param>
/// <param name="TimeUncertaintyReason">Why the time is uncertain; null online.</param>
/// <param name="Local">The official time in the zone of reference of the worker and in the zone of the place of capture.</param>
/// <param name="Status">The status in force (RN-180): <c>Valid</c>, <c>UnderReview</c> or <c>Invalidated</c>.</param>
/// <param name="StatusReasonCategory">Why it is "en revisión", as the worker sees it (RN-143); null otherwise.</param>
/// <param name="Verification">The result of the rule of verification and of each of its methods (RN-141, RN-142).</param>
/// <param name="WorkSite">The work site it was recorded at.</param>
/// <param name="Municipality">The municipality of the place of capture; null until a method locates it (BLK-F1-007).</param>
/// <param name="Fingerprint">The first 8 characters of the hash of its entry of the chain, in the base32 of Crockford (05 §5.5).</param>
/// <param name="EvidenceUpload">Whether the rule asks for a selfie and where it goes; the web never sends one.</param>
internal sealed record PunchSummary(
    Guid PunchId,
    Guid ClientPunchId,
    string Folio,
    string Type,
    string? BreakType,
    string OccurredAt,
    string OccurredAtSource,
    string TimeEvidenceStatus,
    bool IsEstimated,
    TimeBound TimeBound,
    string? TimeUncertaintyReason,
    LocalTimes Local,
    string Status,
    string? StatusReasonCategory,
    VerificationSummary Verification,
    WorkSiteRef? WorkSite,
    string? Municipality,
    string Fingerprint,
    EvidenceUpload EvidenceUpload);

/// <summary>The window of the official time (07 <c>TimeBound</c>).</summary>
/// <param name="NotBefore">The earliest instant, or null when nothing bounds it.</param>
/// <param name="NotAfter">The latest instant.</param>
internal sealed record TimeBound(string? NotBefore, string NotAfter);

/// <summary>The official time on two walls (07 <c>LocalTimes</c>).</summary>
/// <param name="ReferenceTime">RFC 3339 with the offset of the zone of reference of the worker (RN-002), such as <c>2027-01-15T09:02:11.482-06:00</c>.</param>
/// <param name="ReferenceTimeZone">The IANA zone of reference: the one of the work site of the day.</param>
/// <param name="CaptureTime">RFC 3339 with the offset of the zone of the place of capture.</param>
/// <param name="CaptureTimeZone">The IANA zone of capture.</param>
internal sealed record LocalTimes(string ReferenceTime, string ReferenceTimeZone, string CaptureTime, string CaptureTimeZone);

/// <summary>The verification of a punch (07 <c>VerificationSummary</c>).</summary>
/// <param name="Outcome">The result of the rule: <c>Pass</c>, <c>Fail</c>, <c>Indeterminate</c> or <c>Pending</c>.</param>
/// <param name="Methods">The result of each method of the rule, in its order; empty when the rule asks for none.</param>
internal sealed record VerificationSummary(string Outcome, IReadOnlyList<MethodResult> Methods);

/// <summary>The result of one method of the rule (07 <c>MethodResult</c>).</summary>
/// <param name="Method">The method, such as <c>WebIp</c>.</param>
/// <param name="Result">Its result: <c>Pass</c>, <c>Fail</c>, <c>Indeterminate</c> or <c>Pending</c>.</param>
internal sealed record MethodResult(string Method, string Result);

/// <summary>A work site (07 <c>WorkSiteRef</c>).</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
internal sealed record WorkSiteRef(Guid Id, string Name);

/// <summary>The selfie of a punch (07 <c>EvidenceUpload</c>).</summary>
/// <param name="SelfieRequired">Whether the rule asks for one; never on the web.</param>
/// <param name="UploadPath">Where it goes, or null without one.</param>
internal sealed record EvidenceUpload(bool SelfieRequired, string? UploadPath);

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
