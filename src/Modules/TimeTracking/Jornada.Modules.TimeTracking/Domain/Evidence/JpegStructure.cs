namespace Jornada.Modules.TimeTracking.Domain.Evidence;

/// <summary>Why bytes are not a JPEG the walk accepts (05 §7.5 "verificación de tipo real"). A code, never a byte of the image.</summary>
internal enum JpegDefect
{
    /// <summary>The bytes do not start with SOI (<c>FF D8</c>).</summary>
    MissingStartOfImage,

    /// <summary>The bytes end inside a segment, inside a scan or before EOI.</summary>
    Truncated,

    /// <summary>A byte other than <c>FF</c> where a marker starts.</summary>
    MarkerExpected,

    /// <summary>A marker outside the accepted ones, or out of its place (a second SOI, a restart marker outside a scan, <c>FF 00</c>).</summary>
    UnsupportedMarker,

    /// <summary>A segment whose length is less than 2 (the length counts its own two bytes).</summary>
    InvalidSegmentLength,

    /// <summary>A second frame header, or one that is not 8-bit, has no lines or columns, or whose length does not match its 1 to 4 components.</summary>
    InvalidFrame,

    /// <summary>A scan before the frame header, or one whose length does not match its 1 to 4 components.</summary>
    InvalidScan,

    /// <summary>EOI before any scan.</summary>
    MissingScan,
}

/// <summary>A piece of a JPEG, in order: the bytes from <see cref="Offset"/> on, <see cref="Length"/> of them, fill bytes before its marker included.</summary>
/// <param name="Marker">The code of its marker (<c>0xE1</c> for APP1); null for the bytes after EOI.</param>
/// <param name="Offset">Where it starts.</param>
/// <param name="Length">How many bytes it has; a scan includes its entropy-coded data.</param>
/// <param name="IsMetadata">Whether the server removes it before storing the image (<see cref="JpegStructure"/>).</param>
internal readonly record struct JpegPart(byte? Marker, int Offset, int Length, bool IsMetadata);

/// <summary>The result of a walk: the pieces of a JPEG, or why the bytes are not one (then no pieces).</summary>
/// <param name="Defect">Why the bytes are not a JPEG; null when they are.</param>
/// <param name="Parts">The pieces, which cover every byte once and in order; empty with a defect.</param>
internal sealed record JpegWalk(JpegDefect? Defect, IReadOnlyList<JpegPart> Parts)
{
    /// <summary>Whether the walk found something to remove.</summary>
    public bool HasMetadata => Parts.Any(static part => part.IsMetadata);
}

/// <summary>
/// A strict walk of the structure of a JPEG (ITU-T T.81 annex B), without decoding a pixel: SOI, marker segments with valid lengths, a frame, scans with their
/// entropy-coded data, EOI. It finds what 05 §7.5 and SEC-043 ask to remove ("ausencia de metadatos", "eliminación de EXIF") and nothing else is changed.
/// </summary>
/// <remarks>
/// <para><c>SUPUESTO:</c> what is accepted, kept and removed (the walk does not decode, so it only checks the structure):</para>
/// <list type="bullet">
/// <item>Accepted markers: SOF0, SOF1 and SOF2 (baseline, extended and progressive Huffman, the ones a browser shows, D31: the photo is seen only on the web),
/// DHT, DQT, DRI, SOS, APP0 to APP15, COM and EOI; restart markers only inside a scan. Anything else (arithmetic, lossless or hierarchical frames, DAC, DNL,
/// JPG<i>n</i>, reserved codes, TEM, a second SOI) is <see cref="JpegDefect.UnsupportedMarker"/>. Fill bytes (<c>FF</c>) before a marker are allowed (T.81
/// B.1.1.2) and belong to the piece of that marker.</item>
/// <item>Kept: SOI, the tables (DQT, DHT, DRI), the frame, the scans and EOI; APP0 only when it is exactly the JFIF header without a thumbnail (length 16,
/// <c>JFIF\0</c>, no thumbnail lines or columns), and APP14 only when it is exactly the Adobe header (length 14, <c>Adobe</c>), whose color transform a decoder
/// needs.</item>
/// <item>Removed (metadata): every other APP segment (APP1 Exif and XMP, with GPS, device and time; APP2 ICC profile and MPF; APP13 IPTC; a JFIF thumbnail or
/// JFXX; the rest), every COM, and the bytes after EOI (trailers and appended pictures). Removing them changes no pixel.</item>
/// </list>
/// The quantization tables stay, and they may tell which encoder made the image: only a re-encoding of the pixels would change them (block note).
/// </remarks>
internal static class JpegStructure
{
    private const byte Prefix = 0xFF;
    private const byte StartOfImage = 0xD8;
    private const byte EndOfImage = 0xD9;
    private const byte StartOfScan = 0xDA;
    private const byte Comment = 0xFE;
    private const byte App0 = 0xE0;
    private const byte App14 = 0xEE;

    /// <summary>The pieces of <paramref name="bytes"/>, or the first defect found.</summary>
    public static JpegWalk Walk(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 2 || bytes[0] != Prefix || bytes[1] != StartOfImage)
        {
            return Defective(JpegDefect.MissingStartOfImage);
        }

        var parts = new List<JpegPart> { new(StartOfImage, 0, 2, false) };
        var position = 2;
        var frameSeen = false;
        var scanSeen = false;
        while (true)
        {
            if (position >= bytes.Length)
            {
                return Defective(JpegDefect.Truncated);
            }

            if (bytes[position] != Prefix)
            {
                return Defective(JpegDefect.MarkerExpected);
            }

            var code = position;
            while (code < bytes.Length && bytes[code] == Prefix)
            {
                code++;
            }

            if (code == bytes.Length)
            {
                return Defective(JpegDefect.Truncated);
            }

            var marker = bytes[code];
            if (marker == EndOfImage)
            {
                if (!scanSeen)
                {
                    return Defective(JpegDefect.MissingScan);
                }

                parts.Add(new(marker, position, code + 1 - position, false));
                if (code + 1 < bytes.Length)
                {
                    parts.Add(new(null, code + 1, bytes.Length - code - 1, true));
                }

                return new(null, parts);
            }

            if (!HasLength(marker))
            {
                return Defective(JpegDefect.UnsupportedMarker);
            }

            if (code + 2 >= bytes.Length)
            {
                return Defective(JpegDefect.Truncated);
            }

            var length = (bytes[code + 1] << 8) | bytes[code + 2];
            if (length < 2)
            {
                return Defective(JpegDefect.InvalidSegmentLength);
            }

            var end = code + 1 + length;
            if (end > bytes.Length)
            {
                return Defective(JpegDefect.Truncated);
            }

            var payload = bytes[(code + 3)..end];
            if (IsFrame(marker))
            {
                if (frameSeen || !IsValidFrame(payload))
                {
                    return Defective(JpegDefect.InvalidFrame);
                }

                frameSeen = true;
            }
            else if (marker == StartOfScan)
            {
                if (!frameSeen || !IsValidScan(payload))
                {
                    return Defective(JpegDefect.InvalidScan);
                }

                scanSeen = true;
                end = EndOfEntropyData(bytes, end);
                if (end < 0)
                {
                    return Defective(JpegDefect.Truncated);
                }
            }

            parts.Add(new(marker, position, end - position, IsMetadata(marker, payload)));
            position = end;
        }
    }

    // The accepted markers that carry a length: SOF0-2, DHT, DQT, DRI, SOS, APPn and COM.
    private static bool HasLength(byte marker) =>
        IsFrame(marker) || marker is 0xC4 or 0xDB or 0xDD or StartOfScan or Comment || (marker >= App0 && marker <= 0xEF);

    private static bool IsFrame(byte marker) => marker is 0xC0 or 0xC1 or 0xC2;

    // T.81 B.2.2: P (8 here), Y > 0 (no DNL), X > 0, Nf from 1 to 4, and Lf = 8 + 3 Nf (the payload is Lf − 2).
    private static bool IsValidFrame(ReadOnlySpan<byte> payload) =>
        payload.Length >= 6
        && payload[0] == 8
        && ((payload[1] << 8) | payload[2]) > 0
        && ((payload[3] << 8) | payload[4]) > 0
        && payload[5] is >= 1 and <= 4
        && payload.Length == 6 + (3 * payload[5]);

    // T.81 B.2.3: Ns from 1 to 4 and Ls = 6 + 2 Ns (the payload is Ls − 2).
    private static bool IsValidScan(ReadOnlySpan<byte> payload) =>
        payload.Length >= 1 && payload[0] is >= 1 and <= 4 && payload.Length == 4 + (2 * payload[0]);

    // Where the entropy-coded data of a scan ends: at the first fill byte of the next marker that is not a restart marker. FF 00 is a stuffed byte of the data
    // (also after fill bytes, as libjpeg reads it). −1 when the bytes end first.
    private static int EndOfEntropyData(ReadOnlySpan<byte> bytes, int start)
    {
        var position = start;
        while (position < bytes.Length)
        {
            if (bytes[position] != Prefix)
            {
                position++;
                continue;
            }

            var next = position;
            while (next < bytes.Length && bytes[next] == Prefix)
            {
                next++;
            }

            if (next == bytes.Length)
            {
                return -1;
            }

            if (bytes[next] != 0x00 && bytes[next] is < 0xD0 or > 0xD7)
            {
                return position;
            }

            position = next + 1;
        }

        return -1;
    }

    private static bool IsMetadata(byte marker, ReadOnlySpan<byte> payload) => marker switch
    {
        Comment => true,
        App0 => !(payload.Length == 14 && payload.StartsWith("JFIF\0"u8) && payload[12] == 0 && payload[13] == 0),
        App14 => !(payload.Length == 12 && payload.StartsWith("Adobe"u8)),
        _ => marker >= App0 && marker <= 0xEF,
    };

    private static JpegWalk Defective(JpegDefect defect) => new(defect, []);
}
