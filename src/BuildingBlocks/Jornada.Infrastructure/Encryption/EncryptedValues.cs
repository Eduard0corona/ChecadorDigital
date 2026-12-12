using System.Buffers.Binary;

namespace Jornada.Infrastructure.Encryption;

/// <summary>What the header of a value of <see cref="IFieldEncryptor"/> says (06 §6), without decrypting it.</summary>
public static class EncryptedValues
{
    /// <summary>
    /// The version of the data key that encrypted <paramref name="value"/>: the two bytes after the version of the format and the year of the key, big
    /// endian (<c>0x01 ‖ keyYear(2) ‖ keyVersion(2) ‖ …</c>). A column such as 06 <c>PunchLocation.KeyVersion</c> keeps it beside the value.
    /// </summary>
    /// <param name="value">A value <see cref="IFieldEncryptor.EncryptAsync"/> gave.</param>
    public static int KeyVersionOf(ReadOnlySpan<byte> value) =>
        value.Length > FieldEncryptor.HeaderSize && value[0] == FieldEncryptor.FormatVersion
            ? BinaryPrimitives.ReadUInt16BigEndian(value.Slice(1 + sizeof(ushort), sizeof(ushort)))
            : throw new ArgumentException("The value is not one of the encryption of the columns.", nameof(value));
}
