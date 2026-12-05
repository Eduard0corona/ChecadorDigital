using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// What the notes of a punch share (06 ENT-PunchNote): a new note with its salt and its commitment, for the comment of the envelope (RF-MAR-001) and the note
/// of the worker (D30); and, for the note of the worker, its view and its 404.
/// </summary>
internal static class PunchNotes
{
    /// <summary>The length of the salt of a commitment (06: b32).</summary>
    public const int SaltLength = 32;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// A new note of <paramref name="kind"/> about <paramref name="subject"/>: the text exactly as written, a random salt of 32 bytes and its
    /// <see cref="Commitment"/>. Its fact (the punch, the annotation) carries the same commitment into the chain; the note never enters it.
    /// </summary>
    /// <exception cref="ArgumentException">The text is not well-formed UTF-16 (a lone surrogate).</exception>
    public static PunchNote New(string kind, EmployeeId employee, Guid subject, string text, UserId author, DateTime createdAtUtc, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        return new PunchNote
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            EmployeeId = employee,
            Kind = kind,
            SubjectId = subject,
            Text = text,
            Salt = salt,
            Commitment = Commitment(salt, text),
            AuthorUserId = author,
            CreatedAtUtc = createdAtUtc,
        };
    }

    /// <summary>
    /// <c>HMAC-SHA256(key = salt, msg = UTF-8(text))</c> (05 §5.3, ADR-004): the commitment of a note, over its text exactly as kept (no trimming nor
    /// normalization), so the text and the salt of the row prove it while they exist.
    /// </summary>
    /// <exception cref="ArgumentException">The text is not well-formed UTF-16 (a lone surrogate).</exception>
    public static byte[] Commitment(byte[] salt, string text)
    {
        ArgumentNullException.ThrowIfNull(salt);
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return HMACSHA256.HashData(salt, StrictUtf8.GetBytes(text));
        }
        catch (EncoderFallbackException exception)
        {
            throw new ArgumentException("A note is well-formed UTF-16.", nameof(text), exception);
        }
    }

    /// <summary>Whether the text has a UTF-8 form (no lone surrogate).</summary>
    public static bool IsWellFormed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            _ = StrictUtf8.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    public static PunchAnnotationView View(PunchAnnotation annotation, string? text) =>
        new(annotation.Id, annotation.PunchId, text, PunchViews.InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(annotation.RecordedAtUtc, DateTimeKind.Utc))));

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay un marcaje con ese id a tu alcance.");
}
