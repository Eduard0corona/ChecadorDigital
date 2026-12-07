using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>
/// The reading of the phone when it punches (RF-VER-001: latitude, longitude, accuracy, the time of the fix and whether it is simulated), as 07
/// <c>LocationEvidence</c> gives it. Its degrees are personal data (PRV-015): its text never shows them, and they are kept only encrypted in
/// <c>time.PunchLocation</c> (06), with their commitment in the punch and in the chain (05 §5.3, D34).
/// </summary>
internal sealed partial class LocationReading
{
    /// <summary>The coarsest accuracy 07 accepts, in metres.</summary>
    public const int MaxAccuracyM = 100_000;

    /// <summary>The length of the salt of the commitment (06 <c>PunchLocation.Salt b32</c>).</summary>
    public const int SaltLength = 32;

    private static readonly InstantPattern FixPattern = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    private LocationReading(string latitudeText, string longitudeText, decimal latitude, decimal longitude, int accuracyM, Instant fixAt, bool mocked, bool approximate)
    {
        LatitudeText = latitudeText;
        LongitudeText = longitudeText;
        Latitude = latitude;
        Longitude = longitude;
        AccuracyM = accuracyM;
        FixAt = fixAt;
        Mocked = mocked;
        Approximate = approximate;
    }

    /// <summary>The latitude exactly as the phone wrote it (07 <c>lat</c>): what the commitment and the cipher cover.</summary>
    public string LatitudeText { get; }

    /// <summary>The longitude exactly as the phone wrote it (07 <c>lon</c>).</summary>
    public string LongitudeText { get; }

    /// <summary>The latitude, −90 to 90.</summary>
    public decimal Latitude { get; }

    /// <summary>The longitude, −180 to 180.</summary>
    public decimal Longitude { get; }

    /// <summary>The accuracy the phone reported, in metres (06 <c>PunchLocation.AccuracyM</c>).</summary>
    public int AccuracyM { get; }

    /// <summary>When the phone took the fix (07 <c>fixAt</c>), by its own clock.</summary>
    public Instant FixAt { get; }

    /// <summary>The phone said the location is simulated (06 <c>IsMocked</c>: <c>mocked</c>, <c>isMock</c> on Android).</summary>
    public bool Mocked { get; }

    /// <summary>The person allowed only an approximate location (06 <c>IsApproximate</c>: "precise location" off on iOS or Android).</summary>
    public bool Approximate { get; }

    /// <summary>
    /// The reading of 07 <c>LocationEvidence</c>, or null with the fields that do not follow it: <c>lat</c> and <c>lon</c> by their patterns and within the
    /// globe, <c>accuracyM</c> from 0 to 100,000, and <c>fixAt</c> an instant in UTC with milliseconds. A malformed reading is a malformed envelope, refused
    /// before the punch exists (RN-143 <c>MalformedEnvelope</c>).
    /// </summary>
    /// <param name="latitude">07 <c>lat</c>.</param>
    /// <param name="longitude">07 <c>lon</c>.</param>
    /// <param name="accuracyM">07 <c>accuracyM</c>.</param>
    /// <param name="fixAt">07 <c>fixAt</c>.</param>
    /// <param name="mocked">07 <c>mocked</c>.</param>
    /// <param name="approximate">07 <c>approximate</c>.</param>
    /// <param name="invalid">The names of the fields that do not follow 07, in its order; empty when the reading is valid.</param>
    public static LocationReading? Parse(string? latitude, string? longitude, int accuracyM, string? fixAt, bool mocked, bool approximate, out IReadOnlyList<string> invalid)
    {
        var fields = new List<string>();
        invalid = fields;
        var lat = Degrees(latitude, LatitudeShape(), 90);
        if (lat is null)
        {
            fields.Add("lat");
        }

        var lon = Degrees(longitude, LongitudeShape(), 180);
        if (lon is null)
        {
            fields.Add("lon");
        }

        if (accuracyM is < 0 or > MaxAccuracyM)
        {
            fields.Add("accuracyM");
        }

        var fix = Fix(fixAt);
        if (fix is null)
        {
            fields.Add("fixAt");
        }

        return fields.Count == 0 ? new LocationReading(latitude!, longitude!, lat!.Value, lon!.Value, accuracyM, fix!.Value, mocked, approximate) : null;
    }

    /// <summary>
    /// The reading kept as <see cref="Message"/> (decrypted from <c>time.PunchLocation</c>, BLK-F1-018 part 18d), or null when the text is not one: the four
    /// fields in their order, each by the rules of <see cref="Parse"/>, and the text the reading writes back the same.
    /// </summary>
    /// <param name="message">The text of the cipher.</param>
    /// <param name="mocked">06 <c>PunchLocation.IsMocked</c>, which the text does not carry.</param>
    /// <param name="approximate">06 <c>PunchLocation.IsApproximate</c>.</param>
    public static LocationReading? FromMessage(string message, bool mocked, bool approximate)
    {
        ArgumentNullException.ThrowIfNull(message);
        var parts = message.Split('|');
        if (parts.Length != 4
            || !parts[0].StartsWith("lat=", StringComparison.Ordinal)
            || !parts[1].StartsWith("lon=", StringComparison.Ordinal)
            || !parts[2].StartsWith("acc=", StringComparison.Ordinal)
            || !parts[3].StartsWith("fix=", StringComparison.Ordinal)
            || !int.TryParse(parts[2].AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var accuracy))
        {
            return null;
        }

        var reading = Parse(parts[0][4..], parts[1][4..], accuracy, parts[3][4..], mocked, approximate, out _);
        return reading is not null && reading.Message == message ? reading : null;
    }

    /// <summary>
    /// 07 <c>fixAt</c> as an instant, or null when it is not one of 07 (<c>^\d{4}-\d{2}-\d{2}T…\.\d{3}Z$</c>): the field <c>uuuu</c> of NodaTime also reads a
    /// sign (<c>-2027-…</c>), so the text must be the one the pattern writes back, and its year from 2 to 9998, as <c>RecordPunch.WallClock</c> asks of the
    /// time of the envelope (a year before 1 cannot become a <c>DateTime</c>).
    /// </summary>
    private static Instant? Fix(string? fixAt)
    {
        if (fixAt is null || FixPattern.Parse(fixAt) is not { Success: true } parsed || FixPattern.Format(parsed.Value) != fixAt)
        {
            return null;
        }

        return parsed.Value.InUtc().Year is < 2 or > 9998 ? null : parsed.Value;
    }

    /// <summary>
    /// The text the commitment and the cipher cover (05 §5.3, 06 <c>CoordinatesCipher</c>): <c>lat={lat}|lon={lon}|acc={accuracyM}|fix={fixAt}</c>, each
    /// value exactly as the phone wrote it. <c>SUPUESTO</c> (BLK-F1-010 part 10a-2): <c>fix</c> keeps the milliseconds of 07 <c>Instant</c>
    /// (<c>2027-01-15T15:01:55.000Z</c>), the one form 07 accepts and the one of the chain; the example of 05 §5.3 writes it without them.
    /// </summary>
    public string Message => string.Create(
        CultureInfo.InvariantCulture,
        $"lat={LatitudeText}|lon={LongitudeText}|acc={AccuracyM}|fix={FixPattern.Format(FixAt)}");

    /// <summary>
    /// <c>HMAC-SHA256(key = salt, msg = UTF-8(Message))</c> (05 §5.3, ADR-004): the <c>LocationCommitment</c> of the punch and the <c>locationCommitment</c>
    /// of its entry. While the salt and the cipher exist they prove the original reading; once the retention deletes them (D34), nothing can recover it.
    /// </summary>
    /// <param name="salt">The random salt of 32 bytes kept beside the cipher.</param>
    public byte[] Commitment(byte[] salt)
    {
        ArgumentNullException.ThrowIfNull(salt);
        if (salt.Length != SaltLength)
        {
            throw new ArgumentException("The salt of a commitment has 32 bytes.", nameof(salt));
        }

        return HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(Message));
    }

    /// <summary>The name of the type, never the degrees.</summary>
    public override string ToString() => nameof(LocationReading);

    private static decimal? Degrees(string? text, Regex shape, int limit) =>
        text is not null
        && shape.IsMatch(text)
        && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
        && Math.Abs(value) <= limit
            ? value
            : null;

    // 07 LocationEvidence: lat '^-?[0-9]{1,2}\.[0-9]{1,7}$', lon '^-?[0-9]{1,3}\.[0-9]{1,7}$'. \z, not $, so a final line break does not pass.
    [GeneratedRegex(@"\A-?[0-9]{1,2}\.[0-9]{1,7}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex LatitudeShape();

    [GeneratedRegex(@"\A-?[0-9]{1,3}\.[0-9]{1,7}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex LongitudeShape();
}
