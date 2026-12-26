namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>
/// Why <see cref="EnvelopeV1Reader"/> refused an envelope. The first seven are the restricted profile of JCS (05 §5.3, ADR-021 §3) with the names of the
/// reference implementation of BLK-F0-002, so the device and the server speak of the same failure; the rest are the schema of 07 §7.
/// </summary>
internal enum EnvelopeErrorKind
{
    /// <summary>The bytes are not UTF-8, or not one JSON value (RFC 8259), or nest deeper than 64 levels.</summary>
    InvalidJson,

    /// <summary>A number has a fraction or an exponent (<c>1.0</c> and <c>1E2</c> included): the profile has only integers.</summary>
    FloatingPointNumber,

    /// <summary>The number <c>-0</c>, which JCS would write <c>0</c>.</summary>
    NegativeZero,

    /// <summary>An integer outside ±(2^53−1).</summary>
    IntegerOutOfSafeRange,

    /// <summary>A key that is not ASCII. The path is the one of the object that holds it.</summary>
    NonAsciiKey,

    /// <summary>A key repeated in one object, however it was spelled. The path is the one of the object that holds it.</summary>
    DuplicateKey,

    /// <summary>A key or a string with a UTF-16 surrogate without its pair. For a key, the path is the one of the object that holds it.</summary>
    LoneSurrogate,

    /// <summary>A member, or the envelope, of a JSON type the schema does not allow there.</summary>
    WrongType,

    /// <summary>A required member is absent.</summary>
    MissingMember,

    /// <summary>A member the schema does not have (<c>additionalProperties: false</c>). The path is the one of the object that holds it.</summary>
    UnknownMember,

    /// <summary><c>v</c> is an integer other than 1.</summary>
    UnsupportedVersion,

    /// <summary>A string outside the <c>enum</c> of the schema.</summary>
    NotInEnum,

    /// <summary>A string longer than the <c>maxLength</c> of the schema, counted in Unicode code points.</summary>
    TooLong,

    /// <summary>A string that does not match the <c>pattern</c> or the <c>format</c> of the schema (a UUID, an instant, a date and time).</summary>
    InvalidFormat,

    /// <summary>An integer outside the <c>minimum</c> and <c>maximum</c> of the schema, or a date and time beyond what an instant can hold.</summary>
    OutOfRange,
}

/// <summary>
/// The refusal of an envelope: 07 §4.4 <c>Rejected</c> with the reason <c>MalformedEnvelope</c>. It carries only the kind and a JSON path built from the names
/// of the schema: a key the schema does not have at that place is written <see cref="EnvelopeRefusal.MaskedKey"/>, so no value and no name the device chose
/// reaches a message, a log or <c>RejectedSubmission</c> (ADR-021 §3, invariant 9).
/// </summary>
/// <param name="Kind">The first violation found: the profile before the schema, and in the schema <c>v</c> first, then the members in the order of 07.</param>
/// <param name="Path">Where it is, such as <c>$.time.lastSync.serverInstant</c>.</param>
internal sealed record EnvelopeRefusal(EnvelopeErrorKind Kind, string Path)
{
    /// <summary>The segment of the path for a key the schema does not have at that place.</summary>
    public const string MaskedKey = "<key>";

    /// <summary>The reason of 07 §4.4 and 06 ENT-RejectedSubmission.</summary>
    public const string Reason = "MalformedEnvelope";

    /// <inheritdoc />
    public override string ToString() => $"{Kind} at {Path}";
}
