namespace Jornada.Modules.FxR7Violator.Contracts.IntegrationEvents;

/// <summary>Violates rule 7 with byte sequences: a photo, a signature and a document can travel as bytes and carry personal data.</summary>
/// <param name="UserId">An identifier: allowed.</param>
/// <param name="Photo">A byte array: not allowed.</param>
/// <param name="Thumbnail">A memory of bytes: not allowed.</param>
/// <param name="Signature">A collection of bytes: not allowed.</param>
/// <param name="Priority">A single byte is a number: allowed.</param>
public sealed record FxPhotoUploadedV1(Guid UserId, byte[] Photo, ReadOnlyMemory<byte> Thumbnail, IReadOnlyList<byte> Signature, byte Priority);
