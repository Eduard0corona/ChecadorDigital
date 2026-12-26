using Jornada.Modules.TimeTracking.Domain.Evidence;
using Shouldly;
using static Jornada.Modules.TimeTracking.Tests.Evidence.Jpegs;

namespace Jornada.Modules.TimeTracking.Tests.Evidence;

/// <summary>The strict walk of a JPEG (05 §7.5 "tipo real", SEC-043): what it accepts, what it refuses and what it marks as metadata.</summary>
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

    [Theory]
    [InlineData(0xC0, 1)]
    [InlineData(0xC1, 3)]
    [InlineData(0xC2, 4)]
    public void Huffman_frames_of_one_to_four_components_are_accepted(byte marker, byte components)
    {
        var image = Concat(Soi, Frame(marker, components), Scan(components), Entropy, Eoi);

        JpegStructure.Walk(image).Defect.ShouldBeNull();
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
        { "no EOI", Concat(Soi, Frame(), Scan(), Entropy), nameof(JpegDefect.Truncated) },
        { "scan ends in fill", Concat(Soi, Frame(), Scan(), Entropy, [0xFF]), nameof(JpegDefect.Truncated) },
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
        { "two frames", Concat(Soi, Frame(), Frame(0xC2), Scan(), Entropy, Eoi), nameof(JpegDefect.InvalidFrame) },
        { "12-bit frame", Concat(Soi, Frame(precision: 12), Scan(), Entropy, Eoi), nameof(JpegDefect.InvalidFrame) },
        { "no lines", Concat(Soi, Frame(lines: 0), Scan(), Entropy, Eoi), nameof(JpegDefect.InvalidFrame) },
        { "no columns", Concat(Soi, Frame(columns: 0), Scan(), Entropy, Eoi), nameof(JpegDefect.InvalidFrame) },
        { "no components", Concat(Soi, Frame(components: 0), Scan(), Entropy, Eoi), nameof(JpegDefect.InvalidFrame) },
        { "five components", Concat(Soi, Frame(components: 5), Scan(), Entropy, Eoi), nameof(JpegDefect.InvalidFrame) },
        { "frame shorter than its components", Concat(Soi, Segment(0xC0, 8, 0, 16, 0, 16, 2, 1, 0x11, 0), Scan(), Entropy, Eoi), nameof(JpegDefect.InvalidFrame) },
        { "frame with a byte too many", Concat(Soi, Segment(0xC0, 8, 0, 16, 0, 16, 1, 1, 0x11, 0, 0), Scan(), Entropy, Eoi), nameof(JpegDefect.InvalidFrame) },
        { "frame of one byte", Concat(Soi, Segment(0xC0, 8), Scan(), Entropy, Eoi), nameof(JpegDefect.InvalidFrame) },
        { "scan before the frame", Concat(Soi, Scan(), Entropy, Frame(), Eoi), nameof(JpegDefect.InvalidScan) },
        { "scan without components", Concat(Soi, Frame(), Scan(0), Entropy, Eoi), nameof(JpegDefect.InvalidScan) },
        { "scan of five components", Concat(Soi, Frame(), Scan(5), Entropy, Eoi), nameof(JpegDefect.InvalidScan) },
        { "scan with a byte too many", Concat(Soi, Frame(), Segment(0xDA, 1, 1, 0, 0, 63, 0, 0), Entropy, Eoi), nameof(JpegDefect.InvalidScan) },
        { "empty scan header", Concat(Soi, Frame(), Segment(0xDA), Entropy, Eoi), nameof(JpegDefect.InvalidScan) },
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

    public static TheoryData<string, byte[], bool> Segments => new()
    {
        { "exact JFIF", Jfif(), false },
        { "JFIF with a thumbnail", Jfif(thumbnail: 1), true },
        { "JFIF with a byte too many", Segment(0xE0, [.. Ascii("JFIF\0"), 1, 1, 0, 0, 1, 0, 1, 0, 0, 0]), true },
        { "JFIF with a thumbnail width only", Segment(0xE0, [.. Ascii("JFIF\0"), 1, 1, 0, 0, 1, 0, 1, 1, 0]), true },
        { "JFIF with a thumbnail height only", Segment(0xE0, [.. Ascii("JFIF\0"), 1, 1, 0, 0, 1, 0, 1, 0, 1]), true },
        { "APP0 of the same length that is not JFIF", Segment(0xE0, [.. Ascii("JFXX\0"), 1, 1, 0, 0, 1, 0, 1, 0, 0]), true },
        { "APP1 Exif", Segment(0xE1, [.. Ascii("Exif\0\0"), 0x4D, 0x4D]), true },
        { "APP1 XMP", Segment(0xE1, Ascii("http://ns.adobe.com/xap/1.0/\0<x:xmpmeta/>")), true },
        { "APP2 ICC", Segment(0xE2, Ascii("ICC_PROFILE\0\u0001\u0001")), true },
        { "APP2 MPF", Segment(0xE2, Ascii("MPF\0")), true },
        { "APP13 IPTC", Segment(0xED, Ascii("Photoshop 3.0\0")), true },
        { "APP15", Segment(0xEF, 1, 2), true },
        { "exact Adobe", Adobe(), false },
        { "Adobe with a byte too many", Segment(0xEE, [.. Ascii("Adobe"), 0, 100, 0, 0, 0, 0, 1, 0]), true },
        { "APP14 of the same length that is not Adobe", Segment(0xEE, [.. Ascii("Ducky"), 0, 100, 0, 0, 0, 0, 1]), true },
        { "COM", Segment(0xFE, Ascii("Phone X, 19.43 N")), true },
        { "DQT", Dqt(), false },
        { "DHT", Dht(), false },
        { "DRI", Segment(0xDD, 0, 4), false },
    };

    [Theory]
    [MemberData(nameof(Segments))]
    public void Only_the_exact_jfif_and_adobe_headers_and_the_tables_are_kept_every_other_app_segment_and_comment_is_metadata(
        string @case, byte[] segment, bool metadata)
    {
        var walk = JpegStructure.Walk(With(segment));

        walk.Defect.ShouldBeNull(@case);
        walk.Parts[2].ShouldBe(new JpegPart(segment[1], 2 + Jfif().Length, segment.Length, metadata), @case);
    }

    [Fact]
    public void The_bytes_after_eoi_are_metadata_and_none_is_added_when_eoi_is_last()
    {
        JpegStructure.Walk(Concat(With(), [0x00])).Parts[^1].ShouldBe(new JpegPart(null, With().Length, 1, true));
        JpegStructure.Walk(With()).Parts[^1].Marker.ShouldBe((byte)0xD9);
        JpegStructure.Walk(With()).HasMetadata.ShouldBeFalse();
    }

    [Fact]
    public void A_scan_ends_at_the_first_marker_that_is_not_a_restart_and_a_marker_segment_may_follow_it()
    {
        var image = Concat(Soi, Frame(0xC2), Scan(), Entropy, Dht(), Segment(0xFE, 1), Scan(), [0x01], Eoi);

        var walk = JpegStructure.Walk(image);

        walk.Defect.ShouldBeNull();
        walk.Parts.Select(static part => part.Marker).ShouldBe(new byte?[] { 0xD8, 0xC2, 0xDA, 0xC4, 0xFE, 0xDA, 0xD9 });
        walk.Parts[2].Length.ShouldBe(Scan().Length + Entropy.Length);
        walk.Parts[4].IsMetadata.ShouldBeTrue();
    }
}
