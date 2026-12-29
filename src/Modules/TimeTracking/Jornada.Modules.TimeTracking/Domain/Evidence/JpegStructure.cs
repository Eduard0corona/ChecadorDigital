using System.Buffers.Binary;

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

    /// <summary>A second frame header, or one that is not 8-bit, has no lines or columns, or whose length does not match its 1 to 4 components; or a component
    /// with a repeated id, a sampling factor outside 1 to 4 or a quantization table outside 0 to 3.</summary>
    InvalidFrame,

    /// <summary>A frame larger than the closed profile (<see cref="JpegStructure.MaxSide"/>, <see cref="JpegStructure.MaxPixels"/>).</summary>
    DimensionsOutsideProfile,

    /// <summary>A DQT, DHT or DRI whose content does not match its length or T.81: 8-bit quantization values from 1 to 255 in tables 0 to 3; DC or AC Huffman
    /// tables 0 to 3 with at most 256 codes; a restart interval of 2 bytes.</summary>
    InvalidTable,

    /// <summary>A table used before it is defined: a quantization table of the frame before the first scan, or a Huffman table a scan selects before it.</summary>
    UndefinedTable,

    /// <summary>A scan before the frame header, one whose length does not match its 1 to 4 components, with a component that is not in the frame or repeats,
    /// with parameters the frame type does not allow, with more than 10 blocks per MCU when interleaved, or with no entropy-coded bytes.</summary>
    InvalidScan,

    /// <summary>More marker segments than <see cref="JpegStructure.MaxSegments"/>.</summary>
    TooManySegments,

    /// <summary>More scans than <see cref="JpegStructure.MaxScans"/>.</summary>
    TooManyScans,

    /// <summary>EOI before any scan.</summary>
    MissingScan,

    /// <summary>An Exif orientation other than 1: once the Exif is removed the photo would be shown rotated. The app normalizes it before signing.</summary>
    OrientationNotNormalized,

    /// <summary>An Exif whose TIFF header or first IFD does not fit in its segment, or whose orientation is not one SHORT: its orientation cannot be known.</summary>
    UnreadableExif,

    /// <summary>An embedded ICC colour profile: removing it may change the colours and the server cannot show it is equivalent to sRGB. The app converts to
    /// sRGB and embeds no profile.</summary>
    ColourProfileEmbedded,

    /// <summary>An Adobe header with fields outside the allowed ones, a second one, or a transform that does not match the components; or the removal of a
    /// JFIF header that would change how the colours are read.</summary>
    InvalidColourHeader,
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
/// A strict walk of the structure of a JPEG (ITU-T T.81 annex B) within a closed profile: SOI, marker segments with valid lengths, tables, a frame, scans
/// with their entropy-coded data, EOI. It checks the structure and the declared parameters, not that the entropy-coded data decodes: it says nothing of the
/// pixels. It finds what 05 §7.5 and SEC-043 ask to remove ("ausencia de metadatos", "eliminación de EXIF") and refuses what cannot be removed without
/// changing how the image is shown.
/// </summary>
/// <remarks>
/// <para><c>SUPUESTO:</c> what is accepted, kept, removed and refused (technical recommendation of comment 8104129849, pending formalization; block note):</para>
/// <list type="bullet">
/// <item>Accepted markers: SOF0, SOF1 and SOF2 (baseline, extended and progressive Huffman, the ones a browser shows, D31: the photo is seen only on the web),
/// DHT, DQT, DRI, SOS, APP0 to APP15, COM and EOI; restart markers only inside a scan. Anything else (arithmetic, lossless or hierarchical frames, DAC, DNL,
/// JPG<i>n</i>, reserved codes, TEM, a second SOI) is <see cref="JpegDefect.UnsupportedMarker"/>. Fill bytes (<c>FF</c>) before a marker are allowed (T.81
/// B.1.1.2) and belong to the piece of that marker.</item>
/// <item>Kept: SOI, the tables (DQT, DHT, DRI), the frame, the scans and EOI; APP0 only when it is exactly the JFIF header with allowed fields (version 1.00
/// to 1.02, units 0 to 2, densities above 0, no thumbnail), and the APP14 Adobe header (<see cref="ReadAdobe"/>), whose transform a decoder needs.</item>
/// <item>Removed (metadata): any other APP0 (JFIF with other fields, JFXX, thumbnails), APP1 (Exif once its orientation is 1 or absent; XMP), APP2 that is
/// not an ICC profile (MPF), APP13 (IPTC), the other APP segments, every COM, and the bytes after the first EOI (trailers, appended pictures; nothing reads
/// them). Removing them leaves the frame, the tables and the entropy-coded data byte for byte.</item>
/// <item>Refused, because removing them would change how the image is shown: an Exif orientation other than 1, an Exif whose orientation cannot be read, an
/// ICC profile, an Adobe header outside the allowed fields or not coherent with the frame, and a JFIF removal that turns the colours from YCbCr to RGB.</item>
/// </list>
/// The quantization tables stay, and they may tell which encoder made the image: only a re-encoding of the pixels would change them (block note). Whether the
/// entropy-coded data decodes is checked by a bounded, reviewed decoder (or an equivalent isolated validation) before the route is exposed (23c, block note).
/// </remarks>
internal static class JpegStructure
{
    /// <summary>
    /// The longest side of the closed profile, in pixels. <c>SUPUESTO:</c> the operational maximum the recommendation proposes, to be validated with devices
    /// (the app sends 640 px, 05 §7.5); a bound of the profile, not derived from the compressed size.
    /// </summary>
    public const int MaxSide = 2048;

    /// <summary>The most pixels (width × height) of the closed profile, 4 Mi. With <see cref="MaxSide"/> at 2048 only a 2048×2048 frame reaches it; it is a
    /// separate bound so the profile can lower one without the other.</summary>
    public const int MaxPixels = 4 * 1024 * 1024;

    /// <summary>
    /// The most marker segments (APP<i>n</i>, COM, DQT, DHT, DRI, the frame and the scans) before EOI. <c>SUPUESTO:</c> two per scan (an optimized encoder
    /// writes a DHT before each one) for <see cref="MaxScans"/> scans, plus 32 for headers, tables and metadata; a bound on the work of the walk.
    /// </summary>
    public const int MaxSegments = 96;

    /// <summary>The most scans. <c>SUPUESTO:</c> the progressive script of libjpeg has 10 scans for YCbCr and 18 for four components; a sequential image has
    /// 1 to 4.</summary>
    public const int MaxScans = 32;

    private const byte Prefix = 0xFF;
    private const byte StartOfImage = 0xD8;
    private const byte EndOfImage = 0xD9;
    private const byte StartOfScan = 0xDA;
    private const byte Baseline = 0xC0;
    private const byte Extended = 0xC1;
    private const byte Progressive = 0xC2;
    private const byte HuffmanTables = 0xC4;
    private const byte QuantizationTables = 0xDB;
    private const byte RestartInterval = 0xDD;
    private const byte Comment = 0xFE;
    private const byte App0 = 0xE0;
    private const byte App1 = 0xE1;
    private const byte App2 = 0xE2;
    private const byte App14 = 0xEE;
    private const byte App15 = 0xEF;

    /// <summary>The pieces of <paramref name="bytes"/>, or the first defect found.</summary>
    public static JpegWalk Walk(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 2 || bytes[0] != Prefix || bytes[1] != StartOfImage)
        {
            return Defective(JpegDefect.MissingStartOfImage);
        }

        var parts = new List<JpegPart> { new(StartOfImage, 0, 2, false) };
        var state = new WalkState();
        var position = 2;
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
                if (state.Scans == 0)
                {
                    return Defective(JpegDefect.MissingScan);
                }

                if (ColourDefect(state) is { } colour)
                {
                    return Defective(colour);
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

            if (++state.Segments > MaxSegments)
            {
                return Defective(JpegDefect.TooManySegments);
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

            if (Read(marker, bytes[(code + 3)..end], ref state, out var metadata) is { } defect)
            {
                return Defective(defect);
            }

            if (marker == StartOfScan)
            {
                var dataEnd = EndOfEntropyData(bytes, end);
                if (dataEnd < 0)
                {
                    return Defective(JpegDefect.Truncated);
                }

                if (dataEnd == end)
                {
                    return Defective(JpegDefect.InvalidScan);
                }

                end = dataEnd;
            }

            parts.Add(new(marker, position, end - position, metadata));
            position = end;
        }
    }

    // The accepted markers that carry a length: SOF0-2, DHT, DQT, DRI, SOS, APPn and COM.
    private static bool HasLength(byte marker) =>
        marker is Baseline or Extended or Progressive or HuffmanTables or QuantizationTables or RestartInterval or StartOfScan or Comment
        || (marker >= App0 && marker <= App15);

    // Checks a segment and says whether it is metadata.
    private static JpegDefect? Read(byte marker, ReadOnlySpan<byte> payload, ref WalkState state, out bool metadata)
    {
        metadata = false;
        switch (marker)
        {
            case Baseline or Extended or Progressive:
                if (state.Frame is not null || !IsValidFrame(payload))
                {
                    return JpegDefect.InvalidFrame;
                }

                if (Lines(payload) > MaxSide || Columns(payload) > MaxSide || (long)Lines(payload) * Columns(payload) > MaxPixels)
                {
                    return JpegDefect.DimensionsOutsideProfile;
                }

                state.Frame = payload.ToArray();
                state.FrameMarker = marker;
                return null;
            case QuantizationTables:
                return ReadQuantization(payload, ref state.Quantization) ? null : JpegDefect.InvalidTable;
            case HuffmanTables:
                return ReadHuffman(payload, ref state.DcTables, ref state.AcTables) ? null : JpegDefect.InvalidTable;
            case RestartInterval:
                return payload.Length == 2 ? null : JpegDefect.InvalidTable;
            case StartOfScan:
                return ReadScan(payload, ref state);
            case App0:
                metadata = !ReadJfif(payload, ref state);
                return null;
            case App14:
                return ReadAdobe(payload, ref state, out metadata);
            default:
                // COM and the other APPn are metadata; an Exif or an ICC profile first says whether the image may be stored without it.
                metadata = true;
                return marker switch
                {
                    App1 => ReadExif(payload),
                    App2 when payload.StartsWith("ICC_PROFILE\0"u8) => JpegDefect.ColourProfileEmbedded,
                    _ => null,
                };
        }
    }

    private static int Lines(ReadOnlySpan<byte> frame) => BinaryPrimitives.ReadUInt16BigEndian(frame[1..]);

    private static int Columns(ReadOnlySpan<byte> frame) => BinaryPrimitives.ReadUInt16BigEndian(frame[3..]);

    // T.81 B.2.2: P (8 here), Y > 0 (no DNL), X > 0, Nf from 1 to 4 and Lf = 8 + 3 Nf (the payload is Lf − 2); each component with its own id, H and V
    // from 1 to 4 and Tq from 0 to 3.
    private static bool IsValidFrame(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 6 || frame[0] != 8 || Lines(frame) == 0 || Columns(frame) == 0 || frame[5] is < 1 or > 4 || frame.Length != 6 + (3 * frame[5]))
        {
            return false;
        }

        for (var i = 0; i < frame[5]; i++)
        {
            var sampling = frame[7 + (3 * i)];
            if (sampling >> 4 is < 1 or > 4 || (sampling & 0x0F) is < 1 or > 4 || frame[8 + (3 * i)] > 3 || IndexOf(frame[6..], 3, frame[6 + (3 * i)]) != i)
            {
                return false;
            }
        }

        return true;
    }

    // T.81 B.2.4.1: one or more tables, each Pq/Tq and 64 values; Pq = 0 (8-bit values, the only ones an 8-bit frame uses), Tq from 0 to 3, values from 1.
    private static bool ReadQuantization(ReadOnlySpan<byte> payload, ref int defined)
    {
        if (payload.IsEmpty)
        {
            return false;
        }

        while (!payload.IsEmpty)
        {
            if (payload[0] > 3 || payload.Length < 65 || payload.Slice(1, 64).Contains((byte)0))
            {
                return false;
            }

            defined |= 1 << payload[0];
            payload = payload[65..];
        }

        return true;
    }

    // T.81 B.2.4.2: one or more tables, each Tc/Th, 16 counts and as many values as they add up to (at most 256); Tc 0 (DC) or 1 (AC), Th from 0 to 3.
    private static bool ReadHuffman(ReadOnlySpan<byte> payload, ref int dc, ref int ac)
    {
        if (payload.IsEmpty)
        {
            return false;
        }

        while (!payload.IsEmpty)
        {
            if (payload.Length < 17 || payload[0] >> 4 > 1 || (payload[0] & 0x0F) > 3)
            {
                return false;
            }

            var codes = 0;
            foreach (var count in payload.Slice(1, 16))
            {
                codes += count;
            }

            if (codes > 256 || payload.Length < 17 + codes)
            {
                return false;
            }

            ref var tables = ref payload[0] >> 4 == 0 ? ref dc : ref ac;
            tables |= 1 << (payload[0] & 0x0F);
            payload = payload[(17 + codes)..];
        }

        return true;
    }

    // T.81 B.2.3 and G.1.1.1: Ns from 1 to 4 and Ls = 6 + 2 Ns; components of the frame, each at most once. Sequential (SOF0, SOF1): Ss = 0, Se = 63,
    // Ah = Al = 0. Progressive (SOF2): a DC scan has Ss = Se = 0, an AC scan 1 ≤ Ss ≤ Se ≤ 63 and one component; Ah and Al up to 13. At most 10 blocks per
    // MCU when interleaved. Defined before it: the quantization tables of the frame (at the first scan) and the Huffman tables it uses (SOF0: 0 or 1; a DC
    // refinement scan uses none, an AC scan only its AC table).
    private static JpegDefect? ReadScan(ReadOnlySpan<byte> scan, ref WalkState state)
    {
        if (state.Frame is null || scan.Length < 1 || scan[0] is < 1 or > 4 || scan.Length != 4 + (2 * scan[0]))
        {
            return JpegDefect.InvalidScan;
        }

        if (++state.Scans > MaxScans)
        {
            return JpegDefect.TooManyScans;
        }

        ReadOnlySpan<byte> frame = state.Frame;
        for (var i = 0; state.Scans == 1 && i < frame[5]; i++)
        {
            if (!IsDefined(state.Quantization, frame[8 + (3 * i)]))
            {
                return JpegDefect.UndefinedTable;
            }
        }

        var count = scan[0];
        var components = scan.Slice(1, 2 * count);
        int ss = scan[1 + (2 * count)], se = scan[2 + (2 * count)], ah = scan[3 + (2 * count)] >> 4, al = scan[3 + (2 * count)] & 0x0F;
        var sequential = state.FrameMarker != Progressive;
        var allowed = sequential
            ? ss == 0 && se == 63 && ah == 0 && al == 0
            : ah <= 13 && al <= 13 && (ss == 0 ? se == 0 : se >= ss && se <= 63 && count == 1);
        if (!allowed)
        {
            return JpegDefect.InvalidScan;
        }

        var usesDc = sequential || (ss == 0 && ah == 0);
        var usesAc = sequential || ss > 0;
        var blocks = 0;
        for (var j = 0; j < count; j++)
        {
            var index = IndexOf(frame[6..], 3, components[2 * j]);
            int dc = components[(2 * j) + 1] >> 4, ac = components[(2 * j) + 1] & 0x0F;
            if (index < 0 || IndexOf(components, 2, components[2 * j]) != j || (state.FrameMarker == Baseline && (dc > 1 || ac > 1)))
            {
                return JpegDefect.InvalidScan;
            }

            if ((usesDc && !IsDefined(state.DcTables, dc)) || (usesAc && !IsDefined(state.AcTables, ac)))
            {
                return JpegDefect.UndefinedTable;
            }

            var sampling = frame[7 + (3 * index)];
            blocks += (sampling >> 4) * (sampling & 0x0F);
        }

        return count > 1 && blocks > 10 ? JpegDefect.InvalidScan : null;
    }

    // The index of the first entry (of `stride` bytes, the first one an id) with this id; −1 when none has it.
    private static int IndexOf(ReadOnlySpan<byte> entries, int stride, byte id)
    {
        for (var i = 0; i * stride < entries.Length; i++)
        {
            if (entries[i * stride] == id)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsDefined(int tables, int id) => ((tables >> id) & 1) != 0;

    // libjpeg reads an APP0 as JFIF when it starts with JFIF\0 and has at least 14 bytes. It is kept only as the exact header with allowed fields; any other is
    // metadata, and its removal is checked at EOI (ColourDefect). True when kept.
    private static bool ReadJfif(ReadOnlySpan<byte> payload, ref WalkState state)
    {
        if (payload.Length < 14 || !payload.StartsWith("JFIF\0"u8))
        {
            return false;
        }

        var kept = payload.Length == 14
            && payload[5] == 1
            && payload[6] <= 2
            && payload[7] <= 2
            && BinaryPrimitives.ReadUInt16BigEndian(payload[8..]) > 0
            && BinaryPrimitives.ReadUInt16BigEndian(payload[10..]) > 0
            && payload[12] == 0
            && payload[13] == 0;
        state.JfifKept |= kept;
        state.JfifRemoved |= !kept;
        return kept;
    }

    /// <summary>
    /// libjpeg reads an APP14 as the Adobe header when it starts with <c>Adobe</c> and has at least 12 bytes; any other APP14 is metadata. The Adobe header is
    /// kept only exactly as allowed: version 100, flags0 0 or <c>0x8000</c> (the encoder used Blend, Adobe TN 5116; decoders ignore it), flags1 0, transform 0
    /// (none), 1 (YCbCr) or 2 (YCCK), and only one; its coherence with the frame is checked at EOI. Any other is refused, because removing it would change how
    /// the colours are read.
    /// </summary>
    private static JpegDefect? ReadAdobe(ReadOnlySpan<byte> payload, ref WalkState state, out bool metadata)
    {
        metadata = payload.Length < 12 || !payload.StartsWith("Adobe"u8);
        if (metadata)
        {
            return null;
        }

        if (state.AdobeTransform is not null
            || payload.Length != 12
            || BinaryPrimitives.ReadUInt16BigEndian(payload[5..]) != 100
            || BinaryPrimitives.ReadUInt16BigEndian(payload[7..]) is not (0 or 0x8000)
            || BinaryPrimitives.ReadUInt16BigEndian(payload[9..]) != 0
            || payload[11] > 2)
        {
            return JpegDefect.InvalidColourHeader;
        }

        state.AdobeTransform = payload[11];
        return null;
    }

    // At EOI. The Adobe transform must match the components: 0 with 1, 3 or 4; 1 (YCbCr) with 3; 2 (YCCK) with 4. libjpeg-turbo (the decoder of Chromium and
    // Firefox) reads three components as YCbCr under JFIF and, without it, as RGB under Adobe transform 0 or with the ids R, G, B: removing the only JFIF
    // header would then change the colours.
    private static JpegDefect? ColourDefect(in WalkState state)
    {
        var frame = state.Frame!;
        var components = frame[5];
        var coherent = state.AdobeTransform switch
        {
            null => true,
            0 => components is 1 or 3 or 4,
            1 => components == 3,
            _ => components == 4,
        };
        var turnsRgb = state.JfifRemoved
            && !state.JfifKept
            && components == 3
            && (state.AdobeTransform == 0 || (state.AdobeTransform is null && frame[6] == 'R' && frame[9] == 'G' && frame[12] == 'B'));
        return coherent && !turnsRgb ? null : JpegDefect.InvalidColourHeader;
    }

    /// <summary>
    /// <c>SUPUESTO:</c> an Exif APP1 (<c>Exif\0\0</c> and a TIFF header, CIPA DC-008) is read only as far as the orientation (tag <c>0x0112</c> of IFD0, one
    /// SHORT), in either byte order and within the segment. A value other than 1 would show HR the photo rotated once the Exif is removed, so it is refused;
    /// so is an Exif whose header or IFD0 does not fit, because its orientation cannot be known. An APP1 that is not Exif (XMP) is only metadata.
    /// </summary>
    private static JpegDefect? ReadExif(ReadOnlySpan<byte> payload)
    {
        if (!payload.StartsWith("Exif\0\0"u8))
        {
            return null;
        }

        var tiff = payload[6..];
        var little = tiff.StartsWith("II*\0"u8);
        if (tiff.Length < 8 || (!little && !tiff.StartsWith("MM\0*"u8)))
        {
            return JpegDefect.UnreadableExif;
        }

        long ifd = little ? BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..]) : BinaryPrimitives.ReadUInt32BigEndian(tiff[4..]);
        if (ifd < 8 || ifd > tiff.Length - 2)
        {
            return JpegDefect.UnreadableExif;
        }

        var directory = tiff[(int)ifd..];
        var entries = U16(directory, little);
        if (directory.Length < 2 + (12 * entries))
        {
            return JpegDefect.UnreadableExif;
        }

        for (var i = 0; i < entries; i++)
        {
            var entry = directory.Slice(2 + (12 * i), 12);
            if (U16(entry, little) != 0x0112)
            {
                continue;
            }

            var count = little ? BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]) : BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
            if (U16(entry[2..], little) != 3 || count != 1)
            {
                return JpegDefect.UnreadableExif;
            }

            if (U16(entry[8..], little) != 1)
            {
                return JpegDefect.OrientationNotNormalized;
            }
        }

        return null;
    }

    private static int U16(ReadOnlySpan<byte> bytes, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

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

    private static JpegWalk Defective(JpegDefect defect) => new(defect, []);

    // What the walk has seen so far. The tables are bit masks: bit i is set when table i is defined.
    private struct WalkState
    {
        public byte[]? Frame;
        public byte FrameMarker;
        public int Segments;
        public int Scans;
        public int Quantization;
        public int DcTables;
        public int AcTables;
        public byte? AdobeTransform;
        public bool JfifKept;
        public bool JfifRemoved;
    }
}
