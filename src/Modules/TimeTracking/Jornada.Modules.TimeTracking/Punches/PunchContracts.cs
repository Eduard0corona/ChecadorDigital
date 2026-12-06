using System.Text.Json.Serialization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.TimeTracking.Punches;

// The request and the responses of the punch endpoints, with the names and the shape of 07 §4 (API-Punches). The request is the one of the web (10
// BLK-F0-012): online, without a device, a signature or evidence; the app and the kiosk widen it with their blocks (BLK-F1-011 to 013). The responses carry
// the whole PunchSummary of 07 since BLK-F1-006 part 6f-1: folio, status, verification, work site and fingerprint; part 6f-2 adds the detail and the
// receipt of one punch.

// The types say what the contract requires, so the document and the generated client publish it; a body that leaves something out still deserializes (to
// null) and the validator answers it with the field.
//
// A member the web envelope does not take (segmentKind, deviceId, employeeId, deviceSeq, an evidence other than the location, or any other) is refused with
// 400 instead of ignored: ignoring it would accept with 201 what is then lost, and would let the same key with another evidence pass as the same envelope
// (RN-023 b), because the envelope is compared through the hash of what it takes. The comment is taken since part 6h-2: it enters that hash, and its text
// is kept as a note. The location of the browser is taken since BLK-F1-010 part 10d-1: it enters that hash too, and is kept encrypted in
// time.PunchLocation when the rule of the day asks for it.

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
/// <param name="Comment">The optional comment of the worker, at most 280 characters (RF-MAR-001); null without one.</param>
/// <param name="Evidence">
/// What the client captured to verify the punch (07 <c>EnvelopeEvidence</c>); the web sends only its location, and only when the rule of the day asks for
/// one (RF-VER-001: "si la regla no exige ubicación, no se pide"). Null, empty or with a null location: the same envelope without a location.
/// </param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PunchEnvelope(
    int V,
    Guid ClientPunchId,
    string Type,
    EnvelopeTime Time,
    string CaptureTz,
    string? BreakType = null,
    string? AppVersion = null,
    string? Comment = null,
    EnvelopeEvidence? Evidence = null);

/// <summary>
/// The evidence of the web envelope (07 <c>EnvelopeEvidence</c>): only the location of the browser. The QR, the selfie and the identification at a kiosk
/// are of the app and of the kiosk (BLK-F1-011 to 013, 023, 024), and a web envelope that carries one is refused.
/// </summary>
/// <param name="Location">The reading of the browser when the worker punched; null without one.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record EnvelopeEvidence(LocationEvidence? Location = null);

/// <summary>
/// One reading of the location (07 <c>LocationEvidence</c>, RF-VER-001): the degrees as strings, so no floating point enters the canonical form. Personal
/// data (PRV-015): never in a log, a message or an answer.
/// </summary>
/// <param name="Lat">The latitude, such as <c>19.4326080</c>: up to 2 digits, a point and 1 to 7 decimals.</param>
/// <param name="Lon">The longitude, such as <c>-99.1332090</c>: up to 3 digits, a point and 1 to 7 decimals.</param>
/// <param name="AccuracyM">The radius of confidence the device reported, from 0 to 100,000 metres.</param>
/// <param name="FixAt">When the device took the reading, RFC 3339 UTC with milliseconds.</param>
/// <param name="Mocked">The device said the location is simulated.</param>
/// <param name="Approximate">The person allowed only an approximate location.</param>
/// <remarks>
/// The number and the two flags are required by the deserializer: left out, they would read as 0 and false, which are values a reading can have, so the
/// body is refused with 400 like a member the envelope does not take. A missing string reads as null and the validator names its field.
/// </remarks>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record LocationEvidence(
    string Lat,
    string Lon,
    [property: JsonRequired] int AccuracyM,
    string FixAt,
    [property: JsonRequired] bool Mocked,
    [property: JsonRequired] bool Approximate);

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
/// <param name="Municipality">The legible reference of the municipality of the place of capture ("Culiacán, Sin.", RF-VER-003); null when no reading located it.</param>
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
/// <param name="Result">Its result: <c>Pass</c>, <c>Fail</c>, <c>Indeterminate</c> or <c>Pending</c>; for <c>Geofence</c>, <c>Inside</c>, <c>Outside</c> or <c>Indeterminate</c> (07).</param>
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
/// The detail of a punch (07 <c>PunchDetail</c>: the whole <c>PunchSummary</c> and what a reviewer needs besides): how it arrived, its value in force next
/// to the original one, whether it is corrected or disputed, and its signals.
/// </summary>
/// <param name="PunchId">The id of the server.</param>
/// <param name="ClientPunchId">The key of the client.</param>
/// <param name="Folio">The readable folio.</param>
/// <param name="Type">The type, as recorded.</param>
/// <param name="BreakType">The type of break, only with <c>BreakStart</c>.</param>
/// <param name="OccurredAt">The official time, as recorded (RN-007).</param>
/// <param name="OccurredAtSource">Where the official time comes from.</param>
/// <param name="TimeEvidenceStatus"><c>ServerObserved</c>, or an estimate.</param>
/// <param name="IsEstimated">Whether the time is an estimate.</param>
/// <param name="TimeBound">The window of the time.</param>
/// <param name="TimeUncertaintyReason">Why the time is uncertain; null online.</param>
/// <param name="Local">The official time on the walls of reference and of capture.</param>
/// <param name="Status">The status in force (RN-180).</param>
/// <param name="StatusReasonCategory">Why it is "en revisión" (RN-143); null otherwise.</param>
/// <param name="Verification">The result of the rule and of its methods.</param>
/// <param name="WorkSite">The work site it was recorded at.</param>
/// <param name="Municipality">The municipality of the place of capture; null without a method that locates it.</param>
/// <param name="Fingerprint">The fingerprint of its entry of the chain (05 §5.5).</param>
/// <param name="EvidenceUpload">Whether the rule asks for a selfie.</param>
/// <param name="Channel">How it arrived: <c>Web</c> today (07: <c>App</c>, <c>Kiosk</c>, <c>Web</c>, <c>Correction</c>, <c>SupervisorAssisted</c>).</param>
/// <param name="ReceivedAt">When the server received it, RFC 3339 UTC with milliseconds.</param>
/// <param name="DeviceWallClock">The clock of the client as it sent it, with its offset; never the official time.</param>
/// <param name="Offline">Whether it was captured offline; never on the web.</param>
/// <param name="WorkdayDate">The date of the workday it belongs to (<c>2027-01-15</c>), once the calculation assigns it (BLK-F1-017); null before.</param>
/// <param name="Effective">Its value in force: the original one until a correction is applied (RN-170).</param>
/// <param name="IsCorrected">Whether an applied correction changed its value in force.</param>
/// <param name="IsDisputed">Whether the worker disputes it.</param>
/// <param name="OpenCorrectionId">The correction that is open on it, or null.</param>
/// <param name="Signals">Its signals, in the order of the catalogue of 06 §3.6.1: the code only for whoever reviews punches (RN-143).</param>
internal sealed record PunchDetail(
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
    EvidenceUpload EvidenceUpload,
    string Channel,
    string ReceivedAt,
    string? DeviceWallClock,
    bool Offline,
    string? WorkdayDate,
    PunchEffective Effective,
    bool IsCorrected,
    bool IsDisputed,
    Guid? OpenCorrectionId,
    IReadOnlyList<SignalView> Signals);

/// <summary>The value in force of a punch (07 <c>PunchDetail.effective</c>).</summary>
/// <param name="Type">The type in force.</param>
/// <param name="OccurredAt">The time in force, RFC 3339 UTC with milliseconds.</param>
internal sealed record PunchEffective(string Type, string OccurredAt);

/// <summary>A signal of a punch (07 <c>SignalView</c>).</summary>
/// <param name="Code">The signal of the catalogue of 06 §3.6.1, only for whoever reviews punches; null for anyone else, who sees the category (RN-143).</param>
/// <param name="Category">Its category (07 <c>StatusReasonCategory</c>).</param>
/// <param name="Severity"><c>Info</c>, <c>Low</c>, <c>Medium</c> or <c>High</c>.</param>
internal sealed record SignalView(string? Code, string Category, string Severity);

/// <summary>The receipt of a punch (07 <c>PunchReceipt</c>, RF-MAR-012): what the worker keeps of it.</summary>
/// <param name="Folio">The readable folio.</param>
/// <param name="Type">The type, as recorded.</param>
/// <param name="OccurredAt">The official time, as recorded.</param>
/// <param name="Local">The official time on the walls of reference and of capture.</param>
/// <param name="WorkSite">The work site it was recorded at.</param>
/// <param name="Municipality">The municipality of the place of capture; null without a method that locates it.</param>
/// <param name="Method">The methods of its rule of verification, in Spanish of Mexico (<c>Geocerca + foto</c>); the channel when the rule asks for none.</param>
/// <param name="Status">The status in force (RN-180).</param>
/// <param name="Fingerprint">The fingerprint of its entry of the chain (05 §5.5).</param>
internal sealed record PunchReceipt(
    string Folio,
    string Type,
    string OccurredAt,
    LocalTimes Local,
    WorkSiteRef? WorkSite,
    string? Municipality,
    string Method,
    string Status,
    string Fingerprint);

/// <summary>
/// The answer of <c>GET /me/punch-context</c> (07 API-Me), as far as the web needs it: the work mode of the day, its channels and the methods of its rule
/// by type (RF-VER-010, RN-141), the window of RN-023 in the client, and the geofences in force with the thresholds of the location (05 §6.3; BLK-F1-010
/// part 10e). SUPUESTO: 07 gives this endpoint no schema; the rest of its row (the schedule of today and tomorrow, the offline window, the clock threshold
/// and the next action) comes with the app (BLK-F1-012), which is who needs it.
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
/// <param name="DuplicateWindowSeconds">
/// <c>P.Attendance.duplicate_window_seconds</c> of the worker now (RN-023, 0 to 60): the client does not create a punch of the same type within it after
/// another accepted one (RF-MAR-005 CA2). The server keeps one that arrives anyway, with <c>NearDuplicate</c>. Null without a relation in force.
/// </param>
/// <param name="Methods">
/// The methods the rule asks of each type of punch in that mode (07 "regla de verificación efectiva por tipo"); null without a relation in force. The web
/// offers no button for a type it cannot verify (09 §3.2: a browser takes no QR and no photo).
/// </param>
/// <param name="Location">
/// What the client needs for the location of a punch (<see cref="PunchLocationContext"/>), when some type of punch of the day asks for it (a method
/// <c>Geofence</c> or <c>FreeLocation</c>); null otherwise, and then the client does not read the location (PRV-016), and null without a relation in force.
/// </param>
internal sealed record MyPunchContext(
    string Status,
    string ServerInstant,
    string? Date,
    string? TimeZone,
    string? WorkMode,
    IReadOnlyList<string> Channels,
    int? DuplicateWindowSeconds,
    PunchTypeMethods? Methods,
    PunchLocationContext? Location);

/// <summary>
/// The location in the punch context (07 <c>GET /me/punch-context</c>: "geocercas vigentes (GeoJSON + versión)", 05 §6.3): the thresholds of RN-142 of the
/// worker today and the versions of the geofences of their work site in force now, the ones <c>POST /punches</c> evaluates. The app evaluates with them only
/// for its UX, offline included (RF-VER-002 CA3: "La app evalúa offline con la versión descargada"); the server evaluates again and its result is the one
/// that counts. The degrees are those of the zones of the work site, never of a worker.
/// </summary>
/// <param name="MaxAccuracyM"><c>Verification.max_accuracy_m</c> of the worker today: a reading less precise than this is indeterminate (RN-142).</param>
/// <param name="MarginM"><c>Verification.margin_m</c>: the metres beyond the edge a reading still counts as inside (RN-142).</param>
/// <param name="Geofences">
/// The geofences in force, by name; empty when no type of punch of the day asks for <c>Geofence</c> (only <c>FreeLocation</c>), or when the work site has
/// none (then a punch that asks for one goes to review, D18).
/// </param>
internal sealed record PunchLocationContext(int MaxAccuracyM, int MarginM, IReadOnlyList<PunchGeofence> Geofences)
{
    /// <summary>
    /// The most the rule of the day asks of the location over its types of punch (<see cref="MethodRequirement.Location"/>): <c>Geofence</c> when some
    /// type checks it, <c>Free</c> when some type only records it, <c>None</c> when no type reads it.
    /// </summary>
    /// <param name="rule">What the rule asks in the mode of the day.</param>
    public static LocationRequirement Asked(ModeRequirement rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Enum.GetValues<RulePunchType>().Select(type => rule.For(type).Location).Max();
    }
}

/// <summary>A version of a geofence in force (06 ENT-GeofenceVersion), with the GeoJSON of <c>/geofences</c> (RFC 7946).</summary>
/// <param name="GeofenceId">The geofence.</param>
/// <param name="VersionId">The version, the one a punch evaluated now keeps (06 ENT-Punch <c>GeofenceVersionId</c>).</param>
/// <param name="Name">What the zone is (<c>Edificio</c>).</param>
/// <param name="Shape"><c>Circle</c> or <c>Polygon</c>.</param>
/// <param name="Center">The center of a circle; null for a polygon.</param>
/// <param name="RadiusM">The radius of a circle, in metres; null for a polygon.</param>
/// <param name="Polygon">The polygon, its ring closed and counter-clockwise; null for a circle.</param>
/// <param name="ValidFrom">When the version started to count (RFC 3339, UTC, milliseconds).</param>
/// <param name="ValidTo">When it stops counting, if that is already known; null while open.</param>
internal sealed record PunchGeofence(
    Guid GeofenceId,
    Guid VersionId,
    string Name,
    string Shape,
    PunchGeofencePoint? Center,
    int? RadiusM,
    PunchGeofencePolygon? Polygon,
    string ValidFrom,
    string? ValidTo)
{
    /// <summary>The version as the client reads it.</summary>
    /// <param name="geofence">The version in force.</param>
    public static PunchGeofence Of(GeofenceInForce geofence)
    {
        ArgumentNullException.ThrowIfNull(geofence);
        return new(
            geofence.GeofenceId,
            geofence.VersionId,
            geofence.Name,
            geofence.Shape,
            geofence.Center is { } center ? new PunchGeofencePoint(PunchGeofencePoint.PointType, center) : null,
            geofence.RadiusM,
            geofence.Ring is { } ring ? new PunchGeofencePolygon(PunchGeofencePolygon.PolygonType, [ring]) : null,
            PunchViews.InstantText.Format(geofence.ValidFrom),
            geofence.ValidTo is { } to ? PunchViews.InstantText.Format(to) : null);
    }
}

/// <summary>A GeoJSON <c>Point</c> (RFC 7946 §3.1.2): the center of a circle.</summary>
/// <param name="Type"><c>Point</c>.</param>
/// <param name="Coordinates">Longitude and latitude, in that order (RFC 7946 §3.1.1), in degrees with at most six decimals.</param>
internal sealed record PunchGeofencePoint(string Type, IReadOnlyList<decimal> Coordinates)
{
    /// <summary>The GeoJSON type of a point.</summary>
    public const string PointType = "Point";
}

/// <summary>A GeoJSON <c>Polygon</c> (RFC 7946 §3.1.6) without holes.</summary>
/// <param name="Type"><c>Polygon</c>.</param>
/// <param name="Coordinates">One ring of positions <c>[longitude, latitude]</c>, closed and counter-clockwise.</param>
internal sealed record PunchGeofencePolygon(string Type, IReadOnlyList<IReadOnlyList<IReadOnlyList<decimal>>> Coordinates)
{
    /// <summary>The GeoJSON type of a polygon.</summary>
    public const string PolygonType = "Polygon";
}

/// <summary>
/// The methods a rule of verification asks of each type of punch on one day (RN-141: <c>Required = AND de grupos; grupo = OR de métodos</c>): every group
/// must pass, and a group passes when one of its methods does (<c>RotatingQr</c>, <c>Geofence</c>, <c>FreeLocation</c>, <c>WebIp</c>,
/// <c>SelfieEvidence</c>). An empty list asks for nothing.
/// </summary>
/// <param name="ClockIn">The groups of the start of the workday.</param>
/// <param name="ClockOut">The groups of its end.</param>
/// <param name="BreakStart">The groups of the start of a break.</param>
/// <param name="BreakEnd">The groups of its end.</param>
internal sealed record PunchTypeMethods(
    IReadOnlyList<IReadOnlyList<string>> ClockIn,
    IReadOnlyList<IReadOnlyList<string>> ClockOut,
    IReadOnlyList<IReadOnlyList<string>> BreakStart,
    IReadOnlyList<IReadOnlyList<string>> BreakEnd)
{
    /// <summary>The groups of every type of punch of <paramref name="rule"/>, each method by its name.</summary>
    /// <param name="rule">What the rule asks in the mode of the day.</param>
    public static PunchTypeMethods Of(ModeRequirement rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return new(
            Groups(rule, RulePunchType.ClockIn),
            Groups(rule, RulePunchType.ClockOut),
            Groups(rule, RulePunchType.BreakStart),
            Groups(rule, RulePunchType.BreakEnd));
    }

    private static IReadOnlyList<IReadOnlyList<string>> Groups(ModeRequirement rule, RulePunchType type) =>
        [.. rule.For(type).AllOf.Select(static IReadOnlyList<string> (group) => [.. group.Select(static method => method.ToString())])];
}
