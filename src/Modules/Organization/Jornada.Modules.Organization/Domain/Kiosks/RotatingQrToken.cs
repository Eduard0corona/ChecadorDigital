using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Jornada.Modules.Organization.Domain.Kiosks;

/// <summary>
/// The text of a rotating QR in its one canonical form (05 §7.3, ADR-006 decision 1): <c>JQR1.{kioskShort}.{window}.{mac}</c>, where <c>window</c> is a
/// decimal integer without sign or leading zeros and <c>mac</c> the 128 bits of the truncated HMAC in 26 symbols of Crockford's base32. Every character is
/// a capital, a digit or a dot, so the whole text fits the alphanumeric mode of a QR code (45 characters with a step of 30 s), and one token has exactly
/// one text: the text itself is what a later part compares to find the same code used twice (<c>QrTokenReplayed</c>, part 24g).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> "base32" is Crockford's alphabet (<c>0-9 A-Z</c> without I, L, O and U), most significant bit first, without padding: the 26th symbol
/// carries the last 3 bits and two zero bits, and a text whose two last bits are not zero is not canonical. ADR-006 and 05 §7.3 say "base32" without an
/// alphabet; every other base32 of the product is Crockford's (the short codes of tenant and kiosk in this same text, the fingerprint of the receipt,
/// the folio, the activation codes), and padding (<c>=</c>) is not in the alphanumeric mode of a QR.
/// </para>
/// <para>
/// Reading is strict and never throws: no lowercase, no alias symbol (<c>O</c>, <c>I</c>, <c>L</c>), no space, no padding, no field missing or extra.
/// A genuine kiosk renders exactly this form and a scanner returns exactly what the QR holds, so anything else did not come from a kiosk.
/// </para>
/// </remarks>
internal sealed class RotatingQrToken
{
    /// <summary>The prefix and version of the format.</summary>
    public const string Prefix = "JQR1";

    /// <summary>The separator of the fields of the text.</summary>
    public const char Separator = '.';

    /// <summary>The bytes of the truncated HMAC (ADR-006: "trunc128").</summary>
    public const int MacLength = 16;

    /// <summary>The symbols of the HMAC in the text: 128 bits in groups of 5.</summary>
    public const int MacSymbols = 26;

    /// <summary>The most digits of a window: those of the greatest <see cref="long"/>.</summary>
    public const int MaxWindowDigits = 19;

    /// <summary>The longest text.</summary>
    public const int MaxLength = 4 + 1 + RotatingQrKiosk.ShortCodeLength + 1 + MaxWindowDigits + 1 + MacSymbols;

    private const int MinLength = 4 + 1 + RotatingQrKiosk.ShortCodeLength + 1 + 1 + 1 + MacSymbols;

    private readonly byte[] mac;

    private RotatingQrToken(string kioskShortCode, long window, byte[] mac, string text)
    {
        KioskShortCode = kioskShortCode;
        Window = window;
        this.mac = mac;
        Text = text;
    }

    /// <summary>The short code of the kiosk the QR names.</summary>
    public string KioskShortCode { get; }

    /// <summary>The window it was issued for (06 ENT-Punch <c>QrWindow</c>), 0 or more.</summary>
    public long Window { get; }

    /// <summary>The truncated HMAC it carries.</summary>
    public ReadOnlySpan<byte> Mac => mac;

    /// <summary>Its text, in the canonical form.</summary>
    public string Text { get; }

    /// <summary>A token read from <paramref name="text"/>; false when the text is not one in its canonical form (never an exception).</summary>
    /// <param name="text">What the app scanned (07 <c>evidence.qr</c>).</param>
    /// <param name="token">The token; null when false.</param>
    public static bool TryParse(string? text, [NotNullWhen(true)] out RotatingQrToken? token)
    {
        token = null;
        if (text is null || text.Length is < MinLength or > MaxLength)
        {
            return false;
        }

        var fields = text.Split(Separator);
        if (fields.Length != 4
            || !string.Equals(fields[0], Prefix, StringComparison.Ordinal)
            || !RotatingQrKiosk.IsShortCode(fields[1])
            || !TryParseWindow(fields[2], out var window)
            || !TryDecodeMac(fields[3], out var mac))
        {
            return false;
        }

        token = new RotatingQrToken(fields[1], window, mac, text);
        return true;
    }

    /// <summary>The token of a kiosk for a window and its truncated HMAC.</summary>
    /// <param name="kioskShortCode">The short code of the kiosk, already valid.</param>
    /// <param name="window">The window, 0 or more.</param>
    /// <param name="mac">The truncated HMAC, <see cref="MacLength"/> bytes.</param>
    internal static RotatingQrToken Create(string kioskShortCode, long window, ReadOnlySpan<byte> mac)
    {
        if (!RotatingQrKiosk.IsShortCode(kioskShortCode))
        {
            throw new ArgumentException("The short code of the kiosk has 4 symbols of Crockford's base32 in capitals.", nameof(kioskShortCode));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(window);
        if (mac.Length != MacLength)
        {
            throw new ArgumentException("The truncated HMAC of a rotating QR has 16 bytes.", nameof(mac));
        }

        var text = string.Join(Separator, Prefix, kioskShortCode, window.ToString(CultureInfo.InvariantCulture), EncodeMac(mac));
        return new RotatingQrToken(kioskShortCode, window, mac.ToArray(), text);
    }

    /// <summary>The type only: a token is not personal data, but a valid one is presence for a minute and a half, so it is not printed by accident.</summary>
    public override string ToString() => nameof(RotatingQrToken);

    // A window: ASCII digits, no sign, no leading zeros ("0" itself is the window that starts at the epoch), within a long.
    private static bool TryParseWindow(string field, out long window)
    {
        window = 0;
        return field.Length is >= 1 and <= MaxWindowDigits
            && field.All(char.IsAsciiDigit)
            && (field.Length == 1 || field[0] != '0')
            && long.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out window);
    }

    // 128 bits, most significant first: 25 symbols of 5 bits and a 26th with the last 3 bits followed by two zero bits.
    private static string EncodeMac(ReadOnlySpan<byte> mac)
    {
        var bits = BinaryPrimitives.ReadUInt128BigEndian(mac);
        Span<char> symbols = stackalloc char[MacSymbols];
        for (var index = 0; index < MacSymbols - 1; index++)
        {
            symbols[index] = RotatingQrKiosk.Crockford[(int)((bits >> (128 - (5 * (index + 1)))) & 0b1_1111)];
        }

        symbols[MacSymbols - 1] = RotatingQrKiosk.Crockford[(int)(bits & 0b111) << 2];
        return new string(symbols);
    }

    private static bool TryDecodeMac(string field, [NotNullWhen(true)] out byte[]? mac)
    {
        mac = null;
        if (field.Length != MacSymbols)
        {
            return false;
        }

        UInt128 bits = 0;
        for (var index = 0; index < MacSymbols; index++)
        {
            var value = RotatingQrKiosk.Crockford.IndexOf(field[index], StringComparison.Ordinal);
            if (value < 0)
            {
                return false;
            }

            if (index < MacSymbols - 1)
            {
                bits = (bits << 5) | (uint)value;
            }
            else if ((value & 0b11) != 0)
            {
                // The two bits after the 128 are padding: only zeros are canonical.
                return false;
            }
            else
            {
                bits = (bits << 3) | (uint)(value >> 2);
            }
        }

        mac = new byte[MacLength];
        BinaryPrimitives.WriteUInt128BigEndian(mac, bits);
        return true;
    }
}
