using Jornada.Modules.TimeTracking.Domain.Time;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>
/// The signed envelope of version 1 (05 §6.2, 07 §7 <c>PunchEnvelope</c>) as <see cref="EnvelopeV1Reader"/> read it: every member checked against the schema,
/// with the canonical forms the server derives from the JSON it received. It carries personal data: its <see cref="ToString"/> and the ones of its parts
/// write only the name of the type, so a log or an exception that formats it never repeats a value.
/// </summary>
/// <param name="ClientPunchId">07 <c>clientPunchId</c>: the key of idempotency the device generated (RN-023).</param>
/// <param name="EmployeeId">07 <c>employeeId</c>; null when the envelope has none or carries a null.</param>
/// <param name="DeviceId">07 <c>deviceId</c>; null when the envelope has none or carries a null.</param>
/// <param name="DeviceSeq">07 <c>deviceSeq</c> (0..2^53−1); null when the envelope has none or carries a null.</param>
/// <param name="Type">07 <c>PunchType</c>.</param>
/// <param name="BreakType">07 <c>BreakType</c>; null when absent or null. Whether it agrees with <see cref="Type"/> (RN-026) is not a matter of the schema.</param>
/// <param name="SegmentKind">07 <c>SegmentKind</c>; null when absent or null.</param>
/// <param name="Time">07 <c>EnvelopeTime</c>.</param>
/// <param name="CaptureTz">07 <c>captureTz</c> as it came: the schema bounds only its length, and whether the zone is known is decided where it is used.</param>
/// <param name="Evidence">07 <c>EnvelopeEvidence</c>.</param>
/// <param name="Comment">07 <c>comment</c>; null when absent or null.</param>
/// <param name="AppVersion">07 <c>appVersion</c>; null when absent or null.</param>
/// <param name="Canonical">The canonical forms of the envelope and of its <c>time</c> block (D50), taken from the JSON received.</param>
internal sealed record EnvelopeV1(
    Guid ClientPunchId,
    Guid? EmployeeId,
    Guid? DeviceId,
    long? DeviceSeq,
    string Type,
    string? BreakType,
    string? SegmentKind,
    EnvelopeV1Time Time,
    string CaptureTz,
    EnvelopeV1Evidence Evidence,
    string? Comment,
    string? AppVersion,
    EnvelopeCanonicalForms Canonical)
{
    /// <summary>07 <c>PunchEnvelope.v</c>: the only version this reader knows.</summary>
    public const int Version = 1;

    /// <summary>07 <c>PunchType</c>, in the order of 07.</summary>
    public static IReadOnlyList<string> PunchTypes { get; } = ["ClockIn", "ClockOut", "BreakStart", "BreakEnd"];

    /// <summary>07 <c>BreakType</c>, in the order of 07.</summary>
    public static IReadOnlyList<string> BreakTypes { get; } = ["Meal", "Rest", "Personal", "Lactation", "UncountedTravel"];

    /// <summary>07 <c>SegmentKind</c> (RN-148), in the order of 07.</summary>
    public static IReadOnlyList<string> SegmentKinds { get; } = ["Work", "OrderedTravel", "Waiting", "Standby", "ToHome"];

    /// <summary>07 <c>KioskIdentification.method</c>, in the order of 07.</summary>
    public static IReadOnlyList<string> KioskMethods { get; } = ["Pin", "Card", "EmployeeQr"];

    /// <summary>
    /// What RN-007 reads of this envelope (<see cref="TrustedTimeCalculator"/>), with what the envelope cannot say: whether the capture was offline, the
    /// verdict on the seal of <c>lastSync</c>, the offset the server measured for the device and the receipt. <paramref name="token"/> is ignored when the
    /// envelope has no <c>lastSync</c>, and must be <see cref="TimeTokenVerdict.Missing"/> when its <c>timeToken</c> is null.
    /// </summary>
    /// <exception cref="ArgumentException">The verdict says a seal verified, or failed, that the envelope does not carry.</exception>
    public TrustedTimeInput ToTrustedTimeInput(bool capturedOffline, TimeTokenVerdict token, int? lastClockOffsetMs, Instant serverReceivedAt)
    {
        LastSyncClaim? lastSync = null;
        if (Time.LastSync is { } anchor)
        {
            if ((anchor.TimeToken is null) != (token == TimeTokenVerdict.Missing))
            {
                throw new ArgumentException("The verdict does not match the presence of the timeToken in the envelope.", nameof(token));
            }

            lastSync = new LastSyncClaim(anchor.ServerInstant, anchor.MonotonicNs, anchor.BootId, token);
        }

        return new TrustedTimeInput(capturedOffline, Time.DeviceWallClock, Time.MonotonicNs, Time.BootId, lastSync, lastClockOffsetMs, serverReceivedAt);
    }

    /// <inheritdoc />
    public override string ToString() => nameof(EnvelopeV1);
}

/// <summary>07 <c>EnvelopeTime</c>: the clocks of the device at the capture.</summary>
/// <param name="DeviceWallClock">07 <c>deviceWallClock</c> (RFC 3339), parsed; its text stays in <see cref="EnvelopeCanonicalForms.ClaimedTimeJcs"/>.</param>
/// <param name="MonotonicNs">07 <c>monotonicNs</c> (up to 20 digits); null when absent or null.</param>
/// <param name="BootId">07 <c>bootId</c>; null when absent or null.</param>
/// <param name="LastSync">07 <c>lastSync</c>; null when absent or null.</param>
internal sealed record EnvelopeV1Time(OffsetDateTime DeviceWallClock, Int128? MonotonicNs, string? BootId, EnvelopeV1LastSync? LastSync)
{
    /// <inheritdoc />
    public override string ToString() => nameof(EnvelopeV1Time);
}

/// <summary>07 <c>LastSync</c>: the anchor the device claims, with the seal of the server as it came (verified apart, 07 §4.7).</summary>
/// <param name="ServerInstant">07 <c>serverInstant</c>: exactly milliseconds and <c>Z</c>, so its canonical text is the text received.</param>
/// <param name="MonotonicNs">07 <c>monotonicNs</c> (up to 20 digits).</param>
/// <param name="BootId">07 <c>bootId</c>.</param>
/// <param name="TimeToken">07 <c>timeToken</c> as it came (at most 128 characters); null when absent or null.</param>
internal sealed record EnvelopeV1LastSync(Instant ServerInstant, Int128 MonotonicNs, string BootId, string? TimeToken)
{
    /// <inheritdoc />
    public override string ToString() => nameof(EnvelopeV1LastSync);
}

/// <summary>07 <c>EnvelopeEvidence</c>: what the device attached; each member null when absent or null.</summary>
/// <param name="Location">07 <c>location</c>.</param>
/// <param name="Qr">07 <c>qr</c> (<c>JQR1.</c> or <c>JEQ1.</c>), as it came.</param>
/// <param name="SelfieSha256">07 <c>selfieSha256</c> (43 characters of base64url), as it came.</param>
/// <param name="KioskIdentification">07 <c>kioskIdentification</c>.</param>
internal sealed record EnvelopeV1Evidence(EnvelopeV1Location? Location, string? Qr, string? SelfieSha256, EnvelopeV1Kiosk? KioskIdentification)
{
    /// <inheritdoc />
    public override string ToString() => nameof(EnvelopeV1Evidence);
}

/// <summary>
/// 07 <c>LocationEvidence</c>. The coordinates stay as the texts of the schema (the patterns of 07, without a range): their ranges and the reading of the fix
/// are the matter of the evaluation of the location (<see cref="LocationReading"/>), not of the schema.
/// </summary>
/// <param name="Lat">07 <c>lat</c>, as it came.</param>
/// <param name="Lon">07 <c>lon</c>, as it came.</param>
/// <param name="AccuracyM">07 <c>accuracyM</c> (0..100000).</param>
/// <param name="FixAt">07 <c>fixAt</c>.</param>
/// <param name="Mocked">07 <c>mocked</c>.</param>
/// <param name="Approximate">07 <c>approximate</c>.</param>
internal sealed record EnvelopeV1Location(string Lat, string Lon, int AccuracyM, Instant FixAt, bool Mocked, bool Approximate)
{
    /// <inheritdoc />
    public override string ToString() => nameof(EnvelopeV1Location);
}

/// <summary>07 <c>KioskIdentification</c>, as it came.</summary>
/// <param name="Method">07 <c>method</c>.</param>
/// <param name="EmployeeNumber">07 <c>employeeNumber</c>; null when absent or null.</param>
/// <param name="PinCipher">07 <c>pinCipher</c>; null when absent or null.</param>
/// <param name="CardToken">07 <c>cardToken</c>; null when absent or null.</param>
internal sealed record EnvelopeV1Kiosk(string Method, string? EmployeeNumber, string? PinCipher, string? CardToken)
{
    /// <inheritdoc />
    public override string ToString() => nameof(EnvelopeV1Kiosk);
}

/// <summary>
/// The canonical forms the server derives from the JSON it received (07 §4.3, D50, RN-007 step 0), never from the values it parsed: what the signature covers
/// and what the ledger and the claimed time keep.
/// </summary>
/// <param name="EnvelopeJcs">UTF-8 of <c>JCS(envelope)</c>: the bytes the ES256 signature covers.</param>
/// <param name="EnvelopeSha256">SHA-256 of <see cref="EnvelopeJcs"/> (06 ENT-Punch <c>EnvelopeSha256</c>, b32).</param>
/// <param name="ClaimedTimeJcs">UTF-8 of <c>JCS(envelope.time)</c> (06 ENT-Punch <c>ClaimedTimeJcs</c>, varbinary(2000)), kept intact (D50).</param>
/// <param name="ClaimedTimeJcsSha256">SHA-256 of <see cref="ClaimedTimeJcs"/> (06 ENT-Punch <c>ClaimedTimeJcsSha256</c>, b32).</param>
internal sealed record EnvelopeCanonicalForms(
    ReadOnlyMemory<byte> EnvelopeJcs,
    ReadOnlyMemory<byte> EnvelopeSha256,
    ReadOnlyMemory<byte> ClaimedTimeJcs,
    ReadOnlyMemory<byte> ClaimedTimeJcsSha256)
{
    /// <inheritdoc />
    public override string ToString() => nameof(EnvelopeCanonicalForms);
}
