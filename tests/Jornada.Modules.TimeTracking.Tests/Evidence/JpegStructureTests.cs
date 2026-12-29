using Jornada.Modules.TimeTracking.Domain.Evidence;
using Shouldly;
using static Jornada.Modules.TimeTracking.Tests.Evidence.Jpegs;

namespace Jornada.Modules.TimeTracking.Tests.Evidence;

/// <summary>
/// The strict walk of a JPEG within the closed profile (05 §7.5 "tipo real", SEC-043; recommendation of comment 8104129849): what it accepts, what it refuses
/// and what it marks as metadata. It checks structure and declared parameters, never that the entropy-coded data decodes.
/// </summary>
public sealed class JpegStructureTests
{
    [Fact]
    public void The_output_of_a_real_encoder_is_accepted_baseline_and_progressive_with_restart_markers()
    {
        var baseline = JpegStructure.Walk(WithMetadata);
        var progressive = JpegStructure.Walk(Progressive);

        baseline.Defect.ShouldBeNull();
        baseline.HasMetadata.ShouldBeTrue();
        progressive.Defect.ShouldBeNull();
        progressive.HasMetadata.ShouldBeFalse();
        progressive.Parts.Count(static part => part.Marker == 0xDA).ShouldBe(10);
        progressive.Parts.ShouldContain(static part => part.Marker == 0xDD);
    }

    [Fact]
    public void The_parts_cover_every_byte_once_and_in_order()
    {
        var image = Concat(With(Segment(0xFE, Ascii("note"))), [0xFF, 0xFF], [1, 2, 3]);

        var parts = JpegStructure.Walk(image).Parts;

        parts.Sum(static part => part.Length).ShouldBe(image.Length);
        parts.Select(static part => part.Offset).ShouldBe(parts.Select((_, i) => parts.Take(i).Sum(static part => part.Length)));
        parts[^1].ShouldBe(new JpegPart(null, image.Length - 5, 5, true));
    }

    [Fact]
    public void Fill_bytes_before_a_marker_are_allowed_and_belong_to_the_segment_of_that_marker()
    {
        var image = Concat(Soi, [0xFF, 0xFF], Jfif(), Dqt(), Frame(), Dht(), Scan(), Entropy, [0xFF], Eoi);

        var walk = JpegStructure.Walk(image);

        walk.Defect.ShouldBeNull();
        walk.Parts[1].ShouldBe(new JpegPart(0xE0, 2, 2 + Jfif().Length, false));
        walk.Parts[^1].ShouldBe(new JpegPart(0xD9, image.Length - 3, 3, false));
    }

    public static TheoryData<string, byte[]> Accepted => new()
    {
        { "baseline, one component", Image(Frame(), Scan()) },
        { "extended, three components", Image(Frame(0xC1, 3), Scan(3)) },
        { "progressive, four components in a DC scan", Image(Frame(0xC2, 4), Scan(4, se: 0)) },
        { "2048×2048, the bound of the profile", Image(Frame(lines: 2048, columns: 2048), Scan()) },
        { "sampling 4×4", Image(Segment(0xC0, 8, 0, 16, 0, 16, 1, 1, 0x44, 0), Scan()) },
        { "interleaved scan of 10 blocks", Image(Segment(0xC0, 8, 0, 16, 0, 16, 3, 1, 0x22, 0, 2, 0x22, 0, 3, 0x21, 0), Scan(3)) },
        { "quantization table after the frame", Concat(Soi, Frame(), Dqt(), Dht(), Scan(), Entropy, Eoi) },
        { "extended with Huffman tables 3", Concat(Soi, Dqt(), Dht(3, 3), Frame(0xC1), Segment(0xDA, 1, 1, 0x33, 0, 63, 0), Entropy, Eoi) },
        { "progressive first and refinement scans", Image(Frame(0xC2), Scan(se: 0, approximation: 0x01), Scan(ss: 1, approximation: 0x01), Scan(se: 0, approximation: 0x10), Scan(ss: 1, approximation: 0x10)) },
        { "a DC refinement scan uses no Huffman table", Image(Frame(0xC2), Scan(se: 0), Segment(0xDA, 1, 1, 0x33, 0, 0, 0x10)) },
        { "an AC scan uses no DC table", Image(Frame(0xC2), Scan(se: 0), Segment(0xDA, 1, 1, 0x30, 1, 63, 0)) },
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public void Huffman_frames_and_scans_with_defined_tables_and_parameters_of_their_type_are_accepted(string @case, byte[] image)
    {
        JpegStructure.Walk(image).Defect.ShouldBeNull(@case);
    }

    public static TheoryData<string, byte[], string> Defective => new()
    {
        { "empty", [], nameof(JpegDefect.MissingStartOfImage) },
        { "one byte", [0xFF], nameof(JpegDefect.MissingStartOfImage) },
        { "PNG", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], nameof(JpegDefect.MissingStartOfImage) },
        { "EOI first", Concat(Eoi, Soi), nameof(JpegDefect.MissingStartOfImage) },
        { "SOI alone", Soi, nameof(JpegDefect.Truncated) },
        { "fill to the end", Concat(Soi, [0xFF, 0xFF]), nameof(JpegDefect.Truncated) },
        { "length cut", Concat(Soi, [0xFF, 0xE0, 0x00]), nameof(JpegDefect.Truncated) },
        { "segment past the end", Concat(Soi, [0xFF, 0xE0, 0x00, 0x10, 0x4A]), nameof(JpegDefect.Truncated) },
        { "no EOI", Image(Frame(), Scan())[..^2], nameof(JpegDefect.Truncated) },
        { "scan ends in fill", Concat(Image(Frame(), Scan())[..^2], [0xFF]), nameof(JpegDefect.Truncated) },
        { "image ends after a segment", Concat(Soi, Frame()), nameof(JpegDefect.Truncated) },
        { "garbage instead of a marker", Concat(Soi, [0x00, 0xFF, 0xD9]), nameof(JpegDefect.MarkerExpected) },
        { "garbage after a segment", Concat(Soi, Jfif(), [0x41], Frame(), Scan(), Entropy, Eoi), nameof(JpegDefect.MarkerExpected) },
        { "lossless SOF3", Concat(Soi, Segment(0xC3, 8, 0, 16, 0, 16, 1, 1, 0x11, 0)), nameof(JpegDefect.UnsupportedMarker) },
        { "arithmetic SOF9", Concat(Soi, Segment(0xC9, 8, 0, 16, 0, 16, 1, 1, 0x11, 0)), nameof(JpegDefect.UnsupportedMarker) },
        { "hierarchical SOF5", Concat(Soi, Segment(0xC5, 8, 0, 16, 0, 16, 1, 1, 0x11, 0)), nameof(JpegDefect.UnsupportedMarker) },
        { "DAC", Concat(Soi, Segment(0xCC, 0, 0)), nameof(JpegDefect.UnsupportedMarker) },
        { "DNL", Concat(Soi, Segment(0xDC, 0, 16)), nameof(JpegDefect.UnsupportedMarker) },
        { "JPG13", Concat(Soi, Segment(0xFD, 0)), nameof(JpegDefect.UnsupportedMarker) },
        { "second SOI", Concat(Soi, Soi), nameof(JpegDefect.UnsupportedMarker) },
        { "restart outside a scan", Concat(Soi, [0xFF, 0xD3]), nameof(JpegDefect.UnsupportedMarker) },
        { "TEM", Concat(Soi, [0xFF, 0x01]), nameof(JpegDefect.UnsupportedMarker) },
        { "reserved", Concat(Soi, [0xFF, 0x02, 0x00, 0x02]), nameof(JpegDefect.UnsupportedMarker) },
        { "stuffed byte outside a scan", Concat(Soi, [0xFF, 0x00]), nameof(JpegDefect.UnsupportedMarker) },
        { "length 0", Concat(Soi, [0xFF, 0xE1, 0x00, 0x00]), nameof(JpegDefect.InvalidSegmentLength) },
        { "length 1", Concat(Soi, [0xFF, 0xFE, 0x00, 0x01, 0x00]), nameof(JpegDefect.InvalidSegmentLength) },
        { "two frames", Image(Frame(), Frame(0xC2), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "12-bit frame", Image(Frame(precision: 12), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "no lines", Image(Frame(lines: 0), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "no columns", Image(Frame(columns: 0), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "no components", Image(Frame(components: 0), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "five components", Image(Frame(components: 5), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "frame shorter than its components", Image(Segment(0xC0, 8, 0, 16, 0, 16, 2, 1, 0x11, 0), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "frame with a byte too many", Image(Segment(0xC0, 8, 0, 16, 0, 16, 1, 1, 0x11, 0, 0), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "frame of one byte", Image(Segment(0xC0, 8), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "repeated component id", Image(Segment(0xC0, 8, 0, 16, 0, 16, 2, 1, 0x11, 0, 1, 0x11, 0), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "horizontal sampling 0", Image(Segment(0xC0, 8, 0, 16, 0, 16, 1, 1, 0x01, 0), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "horizontal sampling 5", Image(Segment(0xC0, 8, 0, 16, 0, 16, 1, 1, 0x51, 0), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "vertical sampling 0", Image(Segment(0xC0, 8, 0, 16, 0, 16, 1, 1, 0x10, 0), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "vertical sampling 5", Image(Segment(0xC0, 8, 0, 16, 0, 16, 1, 1, 0x15, 0), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "quantization table 4 in the frame", Image(Segment(0xC0, 8, 0, 16, 0, 16, 1, 1, 0x11, 4), Scan()), nameof(JpegDefect.InvalidFrame) },
        { "2049 lines", Image(Frame(lines: 2049), Scan()), nameof(JpegDefect.DimensionsOutsideProfile) },
        { "2049 columns", Image(Frame(columns: 2049), Scan()), nameof(JpegDefect.DimensionsOutsideProfile) },
        { "65535×65535", Image(Frame(lines: 65535, columns: 65535), Scan()), nameof(JpegDefect.DimensionsOutsideProfile) },
        { "16-bit quantization values", Concat(Soi, Segment(0xDB, [0x10, .. Enumerable.Repeat((byte)1, 128)]), Eoi), nameof(JpegDefect.InvalidTable) },
        { "Pq 1 with the length of an 8-bit table", Concat(Soi, Segment(0xDB, [0x10, .. Enumerable.Repeat((byte)1, 64)]), Eoi), nameof(JpegDefect.InvalidTable) },
        { "quantization table 4", Concat(Soi, Dqt(4), Eoi), nameof(JpegDefect.InvalidTable) },
        { "quantization value 0", Concat(Soi, Segment(0xDB, [0, .. Enumerable.Repeat((byte)1, 63), 0]), Eoi), nameof(JpegDefect.InvalidTable) },
        { "DQT with a byte too many", Concat(Soi, Segment(0xDB, [0, .. Enumerable.Repeat((byte)1, 64), 1]), Eoi), nameof(JpegDefect.InvalidTable) },
        { "empty DQT", Concat(Soi, Segment(0xDB), Eoi), nameof(JpegDefect.InvalidTable) },
        { "Huffman class 2", Concat(Soi, Segment(0xC4, [0x20, 1, .. new byte[15], 0]), Eoi), nameof(JpegDefect.InvalidTable) },
        { "Huffman table 4", Concat(Soi, Segment(0xC4, [0x04, 1, .. new byte[15], 0]), Eoi), nameof(JpegDefect.InvalidTable) },
        { "257 Huffman codes", Concat(Soi, Segment(0xC4, [0x00, 255, 2, .. new byte[14], .. new byte[257]]), Eoi), nameof(JpegDefect.InvalidTable) },
        { "Huffman values missing", Concat(Soi, Segment(0xC4, [0x00, 2, .. new byte[15], 0]), Eoi), nameof(JpegDefect.InvalidTable) },
        { "Huffman counts cut", Concat(Soi, Segment(0xC4, [0x00, 1, .. new byte[14]]), Eoi), nameof(JpegDefect.InvalidTable) },
        { "empty DHT", Concat(Soi, Segment(0xC4), Eoi), nameof(JpegDefect.InvalidTable) },
        { "DRI of 3 bytes", Concat(Soi, Segment(0xDD, 0, 4, 0), Eoi), nameof(JpegDefect.InvalidTable) },
        { "quantization table not defined", Concat(Soi, Dqt(1), Dht(), Frame(), Scan(), Entropy, Eoi), nameof(JpegDefect.UndefinedTable) },
        { "quantization table defined after the first scan", Concat(Soi, Dht(), Frame(), Scan(), Entropy, Dqt(), Eoi), nameof(JpegDefect.UndefinedTable) },
        { "DC table not defined", Concat(Soi, Dqt(), Dht(dc: 1), Frame(), Scan(), Entropy, Eoi), nameof(JpegDefect.UndefinedTable) },
        { "AC table not defined", Concat(Soi, Dqt(), Dht(ac: 1), Frame(), Scan(), Entropy, Eoi), nameof(JpegDefect.UndefinedTable) },
        { "Huffman tables defined after their scan", Concat(Soi, Dqt(), Frame(), Scan(), Entropy, Dht(), Eoi), nameof(JpegDefect.UndefinedTable) },
        { "progressive DC scan without its DC table", Concat(Soi, Dqt(), Dht(dc: 1), Frame(0xC2), Scan(se: 0), Entropy, Eoi), nameof(JpegDefect.UndefinedTable) },
        { "progressive AC scan without its AC table", Concat(Soi, Dqt(), Dht(ac: 1), Frame(0xC2), Scan(ss: 1), Entropy, Eoi), nameof(JpegDefect.UndefinedTable) },
        { "scan before the frame", Concat(Soi, Scan(), Entropy, Frame(), Eoi), nameof(JpegDefect.InvalidScan) },
        { "scan without components", Image(Frame(), Scan(0)), nameof(JpegDefect.InvalidScan) },
        { "scan of five components", Image(Frame(), Scan(5)), nameof(JpegDefect.InvalidScan) },
        { "scan with a byte too many", Image(Frame(), Segment(0xDA, 1, 1, 0, 0, 63, 0, 0)), nameof(JpegDefect.InvalidScan) },
        { "empty scan header", Image(Frame(), Segment(0xDA)), nameof(JpegDefect.InvalidScan) },
        { "baseline scan selecting Huffman tables 2", Concat(Soi, Dqt(), Dht(2, 2), Frame(), Segment(0xDA, 1, 1, 0x22, 0, 63, 0), Entropy, Eoi), nameof(JpegDefect.InvalidScan) },
        { "baseline scan with Se 0", Image(Frame(), Scan(se: 0)), nameof(JpegDefect.InvalidScan) },
        { "extended scan with Ss 1", Image(Frame(0xC1), Scan(ss: 1)), nameof(JpegDefect.InvalidScan) },
        { "baseline scan with Ah 1", Image(Frame(), Scan(approximation: 0x10)), nameof(JpegDefect.InvalidScan) },
        { "baseline scan with Al 1", Image(Frame(), Scan(approximation: 0x01)), nameof(JpegDefect.InvalidScan) },
        { "progressive DC scan with Se 63", Image(Frame(0xC2), Scan()), nameof(JpegDefect.InvalidScan) },
        { "progressive AC scan of two components", Image(Frame(0xC2, 2), Scan(2, se: 0), Scan(2, ss: 1)), nameof(JpegDefect.InvalidScan) },
        { "progressive AC scan with Ss after Se", Image(Frame(0xC2), Scan(ss: 5, se: 4)), nameof(JpegDefect.InvalidScan) },
        { "progressive AC scan past 63", Image(Frame(0xC2), Scan(ss: 1, se: 64)), nameof(JpegDefect.InvalidScan) },
        { "progressive Ah 14", Image(Frame(0xC2), Scan(se: 0, approximation: 0xE0)), nameof(JpegDefect.InvalidScan) },
        { "progressive Al 14", Image(Frame(0xC2), Scan(se: 0, approximation: 0x0E)), nameof(JpegDefect.InvalidScan) },
        { "scan component not in the frame", Image(Frame(), Segment(0xDA, 1, 2, 0, 0, 63, 0)), nameof(JpegDefect.InvalidScan) },
        { "scan component repeated", Image(Frame(0xC0, 2), Segment(0xDA, 2, 1, 0, 1, 0, 0, 63, 0)), nameof(JpegDefect.InvalidScan) },
        { "interleaved scan of 12 blocks", Image(Segment(0xC0, 8, 0, 16, 0, 16, 3, 1, 0x22, 0, 2, 0x22, 0, 3, 0x22, 0), Scan(3)), nameof(JpegDefect.InvalidScan) },
        { "EOI right after the scan header", Concat(Soi, Dqt(), Dht(), Frame(), Scan(), Eoi, Entropy, Eoi), nameof(JpegDefect.InvalidScan) },
        { "EOI before a scan", Concat(Soi, Jfif(), Dqt(), Frame(), Eoi), nameof(JpegDefect.MissingScan) },
    };

    [Theory]
    [MemberData(nameof(Defective))]
    public void Bytes_that_are_not_a_jpeg_of_the_accepted_kind_are_refused_with_the_first_defect(string @case, byte[] bytes, string defect)
    {
        var walk = JpegStructure.Walk(bytes);

        walk.Defect.ShouldBe(Enum.Parse<JpegDefect>(defect), @case);
        walk.Parts.ShouldBeEmpty();
    }

    [Fact]
    public void The_closed_profile_bounds_sides_pixels_segments_and_scans_whatever_the_compressed_size()
    {
        (JpegStructure.MaxSide, JpegStructure.MaxPixels, JpegStructure.MaxSegments, JpegStructure.MaxScans).ShouldBe((2048, 4_194_304, 96, 32));

        // With() has five segments besides the metadata.
        JpegStructure.Walk(With([.. Enumerable.Repeat(Segment(0xFE, 1), 91)])).Defect.ShouldBeNull();
        JpegStructure.Walk(With([.. Enumerable.Repeat(Segment(0xFE, 1), 92)])).Defect.ShouldBe(JpegDefect.TooManySegments);
        JpegStructure.Walk(Image(Frame(0xC2), [.. Enumerable.Repeat(Scan(se: 0), 32)])).Defect.ShouldBeNull();
        JpegStructure.Walk(Image(Frame(0xC2), [.. Enumerable.Repeat(Scan(se: 0), 33)])).Defect.ShouldBe(JpegDefect.TooManyScans);
    }

    public static TheoryData<string, byte[], bool> Segments => new()
    {
        { "exact JFIF", Jfif(), false },
        { "JFIF 1.02 with dots per centimetre", Jfif(minor: 2, units: 2, xDensity: 300, yDensity: 300), false },
        { "JFIF with a thumbnail", Jfif(thumbnail: 1), true },
        { "JFIF with a byte too many", Segment(0xE0, [.. Ascii("JFIF\0"), 1, 1, 0, 0, 1, 0, 1, 0, 0, 0]), true },
        { "JFIF with a thumbnail width only", Segment(0xE0, [.. Ascii("JFIF\0"), 1, 1, 0, 0, 1, 0, 1, 1, 0]), true },
        { "JFIF with a thumbnail height only", Segment(0xE0, [.. Ascii("JFIF\0"), 1, 1, 0, 0, 1, 0, 1, 0, 1]), true },
        { "JFIF version 2.00", Jfif(major: 2, minor: 0), true },
        { "JFIF version 1.03", Jfif(minor: 3), true },
        { "JFIF units 3", Jfif(units: 3), true },
        { "JFIF horizontal density 0", Jfif(xDensity: 0), true },
        { "JFIF vertical density 0", Jfif(yDensity: 0), true },
        { "APP0 of the same length that is not JFIF", Segment(0xE0, [.. Ascii("JFXX\0"), 1, 1, 0, 0, 1, 0, 1, 0, 0]), true },
        { "APP1 Exif with orientation 1", Exif(), true },
        { "APP1 Exif without orientation", Exif(tag: 0x0131, type: 2, count: 2, value: 0x4100), true },
        { "APP1 XMP", Segment(0xE1, Ascii("http://ns.adobe.com/xap/1.0/\0<x:xmpmeta/>")), true },
        { "APP2 MPF", Segment(0xE2, Ascii("MPF\0")), true },
        { "APP13 IPTC", Segment(0xED, Ascii("Photoshop 3.0\0")), true },
        { "APP15", Segment(0xEF, 1, 2), true },
        { "exact Adobe", Adobe(), false },
        { "Adobe with the Blend flag", Adobe(flags0: 0x8000), false },
        { "APP14 Adobe shorter than its header", Segment(0xEE, [.. Ascii("Adobe"), 0, 100, 0, 0, 0, 0]), true },
        { "APP14 of the same length that is not Adobe", Segment(0xEE, [.. Ascii("Ducky"), 0, 100, 0, 0, 0, 0, 1]), true },
        { "COM", Segment(0xFE, Ascii("Phone X, 19.43 N")), true },
        { "DQT", Dqt(), false },
        { "DHT", Dht(), false },
        { "DRI", Segment(0xDD, 0, 4), false },
    };

    [Theory]
    [MemberData(nameof(Segments))]
    public void Only_the_allowed_jfif_and_adobe_headers_and_the_tables_are_kept_every_other_app_segment_and_comment_is_metadata(
        string @case, byte[] segment, bool metadata)
    {
        var walk = JpegStructure.Walk(With(segment));

        walk.Defect.ShouldBeNull(@case);
        walk.Parts[2].ShouldBe(new JpegPart(segment[1], 2 + Jfif().Length, segment.Length, metadata), @case);
    }

    public static TheoryData<string, byte[], string> Unremovable => new()
    {
        { "Exif orientation 6 of a real encoder, little-endian", Rotated6, nameof(JpegDefect.OrientationNotNormalized) },
        { "Exif orientation 8 of a real encoder, big-endian", Rotated8, nameof(JpegDefect.OrientationNotNormalized) },
        { "Exif orientation 3", With(Exif(value: 3)), nameof(JpegDefect.OrientationNotNormalized) },
        { "Exif orientation 0", With(Exif(value: 0)), nameof(JpegDefect.OrientationNotNormalized) },
        { "orientation that is not a SHORT", With(Exif(type: 4)), nameof(JpegDefect.UnreadableExif) },
        { "orientation with two values", With(Exif(count: 2)), nameof(JpegDefect.UnreadableExif) },
        { "Exif without a TIFF header", With(Segment(0xE1, Ascii("Exif\0\0MM"))), nameof(JpegDefect.UnreadableExif) },
        { "Exif with another byte order", With(Segment(0xE1, [.. Ascii("Exif\0\0XX\0*"), 0, 0, 0, 8, 0, 0])), nameof(JpegDefect.UnreadableExif) },
        { "Exif whose TIFF is not 42", With(Segment(0xE1, [.. Ascii("Exif\0\0MM\0+"), 0, 0, 0, 8, 0, 0])), nameof(JpegDefect.UnreadableExif) },
        { "IFD0 inside the TIFF header", With(Segment(0xE1, [.. Ascii("Exif\0\0MM\0*"), 0, 0, 0, 4, 0, 0])), nameof(JpegDefect.UnreadableExif) },
        { "IFD0 past the segment", With(Segment(0xE1, [.. Ascii("Exif\0\0MM\0*"), 0, 0, 0, 9, 0, 0])), nameof(JpegDefect.UnreadableExif) },
        { "IFD0 entries past the segment", With(Segment(0xE1, [.. Ascii("Exif\0\0MM\0*"), 0, 0, 0, 8, 0, 2, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 1, 0, 0])), nameof(JpegDefect.UnreadableExif) },
        { "ICC profile of a real encoder (Display P3)", DisplayP3, nameof(JpegDefect.ColourProfileEmbedded) },
        { "ICC profile", With(Segment(0xE2, Ascii("ICC_PROFILE\0\u0001\u0001"))), nameof(JpegDefect.ColourProfileEmbedded) },
        { "Adobe version 101", With(Segment(0xEE, [.. Ascii("Adobe"), 0, 101, 0, 0, 0, 0, 0])), nameof(JpegDefect.InvalidColourHeader) },
        { "Adobe flags0 0x4000", With(Adobe(flags0: 0x4000)), nameof(JpegDefect.InvalidColourHeader) },
        { "Adobe flags1 1", With(Segment(0xEE, [.. Ascii("Adobe"), 0, 100, 0, 0, 0, 1, 0])), nameof(JpegDefect.InvalidColourHeader) },
        { "Adobe transform 3", With(Adobe(3)), nameof(JpegDefect.InvalidColourHeader) },
        { "Adobe with a byte too many", With(Segment(0xEE, [.. Ascii("Adobe"), 0, 100, 0, 0, 0, 0, 0, 0])), nameof(JpegDefect.InvalidColourHeader) },
        { "two Adobe headers", With(Adobe(), Adobe()), nameof(JpegDefect.InvalidColourHeader) },
    };

    [Theory]
    [MemberData(nameof(Unremovable))]
    public void A_segment_whose_removal_would_change_how_the_image_is_shown_is_refused_not_stripped(string @case, byte[] bytes, string defect)
    {
        JpegStructure.Walk(bytes).Defect.ShouldBe(Enum.Parse<JpegDefect>(defect), @case);
    }

    public static TheoryData<string, byte[], bool> ColourHeaders => new()
    {
        { "Adobe 0 with one component", Colour(1, Adobe(0)), true },
        { "Adobe 0 with three components", Colour(3, Adobe(0)), true },
        { "Adobe 0 with four components", Colour(4, Adobe(0)), true },
        { "Adobe 0 with two components", Colour(2, Adobe(0)), false },
        { "Adobe 1 with three components", Colour(3, Adobe(1)), true },
        { "Adobe 1 with one component", Colour(1, Adobe(1)), false },
        { "Adobe 1 with four components", Colour(4, Adobe(1)), false },
        { "Adobe 2 with four components", Colour(4, Adobe(2)), true },
        { "Adobe 2 with three components", Colour(3, Adobe(2)), false },
        { "removed JFIF, Adobe 0, three components", Colour(3, Jfif(units: 3), Adobe(0)), false },
        { "removed JFIF, Adobe 1, three components", Colour(3, Jfif(units: 3), Adobe(1)), true },
        { "removed JFIF next to a kept one, Adobe 0", Colour(3, Jfif(), Jfif(units: 3), Adobe(0)), true },
        { "removed JFIF, Adobe 0, one component", Colour(1, Jfif(units: 3), Adobe(0)), true },
        { "removed JFIF, components 1, 2, 3", Colour(3, Jfif(units: 3)), true },
        { "removed JFIF, components R, G, B", Rgb(Jfif(units: 3)), false },
        { "kept JFIF, components R, G, B", Rgb(Jfif()), true },
        { "no JFIF, components R, G, B", Rgb(), true },
    };

    [Theory]
    [MemberData(nameof(ColourHeaders))]
    public void The_adobe_transform_must_match_the_components_and_removing_jfif_must_not_turn_ycbcr_into_rgb(string @case, byte[] image, bool accepted)
    {
        JpegStructure.Walk(image).Defect.ShouldBe(accepted ? null : JpegDefect.InvalidColourHeader, @case);
    }

    [Fact]
    public void The_bytes_after_eoi_are_metadata_and_none_is_added_when_eoi_is_last()
    {
        JpegStructure.Walk(Concat(With(), [0x00])).Parts[^1].ShouldBe(new JpegPart(null, With().Length, 1, true));
        JpegStructure.Walk(With()).Parts[^1].Marker.ShouldBe((byte)0xD9);
        JpegStructure.Walk(With()).HasMetadata.ShouldBeFalse();
    }

    [Fact]
    public void An_eoi_inside_a_segment_is_data_of_that_segment_and_the_image_goes_on_to_its_own_eoi()
    {
        var walk = JpegStructure.Walk(With(Segment(0xFE, 0xFF, 0xD9)));

        walk.Defect.ShouldBeNull();
        walk.Parts.Count(static part => part.Marker == 0xD9).ShouldBe(1);
        walk.Parts[^1].Marker.ShouldBe((byte)0xD9);
    }

    [Fact]
    public void A_scan_ends_at_the_first_marker_that_is_not_a_restart_and_a_marker_segment_may_follow_it()
    {
        var image = Concat(Soi, Dqt(), Frame(0xC2), Dht(), Scan(se: 0), Entropy, Dht(), Segment(0xFE, 1), Scan(ss: 1), [0x01], Eoi);

        var walk = JpegStructure.Walk(image);

        walk.Defect.ShouldBeNull();
        walk.Parts.Select(static part => part.Marker).ShouldBe(new byte?[] { 0xD8, 0xDB, 0xC2, 0xC4, 0xDA, 0xC4, 0xFE, 0xDA, 0xD9 });
        walk.Parts[4].Length.ShouldBe(Scan().Length + Entropy.Length);
        walk.Parts[6].IsMetadata.ShouldBeTrue();
    }

    // A baseline JPEG whose three components have the ids R, G and B, with headers before its tables.
    private static byte[] Rgb(params byte[][] headers) =>
        Concat([Soi, .. headers, Dqt(), Dht(), Segment(0xC0, 8, 0, 16, 0, 16, 3, 82, 0x11, 0, 71, 0x11, 0, 66, 0x11, 0), Segment(0xDA, 3, 82, 0, 71, 0, 66, 0, 0, 63, 0), Entropy, Eoi]);
}
