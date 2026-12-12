using Jornada.Modules.Platform.Maps;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Maps;

/// <summary>
/// The one range of bytes of a <c>Range</c> header that the map asks the archive PMTiles for (RFC 9110 §14.1.2, ADR-022; BLK-F1-010 part 10f-1), and the
/// blocks of glyphs of its style.
/// </summary>
public sealed class ByteRangeTests
{
    [Theory]
    [InlineData("bytes=0-16383", 0L, 16383L)]
    [InlineData("bytes=127-127", 127L, 127L)]
    [InlineData("bytes=500-", 500L, null)]
    [InlineData("bytes=-500", null, 500L)]
    [InlineData("bytes=999999999999999-999999999999999", 999999999999999L, 999999999999999L)]
    public void One_range_of_bytes_is_read_as_it_is_written(string header, long? first, long? last) =>
        ByteRange.Parse(header).ShouldBe(new ByteRange(first, last));

    [Theory]
    [InlineData(null)] // no Range: the API never serves the whole archive
    [InlineData("")]
    [InlineData("bytes=")]
    [InlineData("bytes=-")]
    [InlineData("bytes=10-5")] // the first byte after the last one
    [InlineData("bytes=-0")] // a suffix of no bytes
    [InlineData("bytes=0-99,200-299")] // several ranges: no multipart answer
    [InlineData("items=0-99")]
    [InlineData("Bytes=0-99")]
    [InlineData("bytes = 0-99")]
    [InlineData("bytes=0-99 ")]
    [InlineData("bytes=0-99\n")]
    [InlineData("bytes=+0-99")]
    [InlineData("bytes=٠-٩٩")] // digits that are not ASCII
    [InlineData("bytes=1000000000000000-1000000000000001")] // 16 digits: more than a long without overflow
    public void A_header_that_is_not_one_range_of_bytes_is_none(string? header) => ByteRange.Parse(header).ShouldBeNull();

    [Fact]
    public void A_closed_range_knows_its_length_and_the_open_ones_depend_on_the_size_of_the_blob()
    {
        new ByteRange(0, 16383).ClosedLength.ShouldBe(16384);
        new ByteRange(127, 127).ClosedLength.ShouldBe(1);
        new ByteRange(500, null).ClosedLength.ShouldBeNull();
        new ByteRange(null, 500).ClosedLength.ShouldBeNull();
    }

    [Theory]
    [InlineData(0L, 99L, 1000L, 0L, 100L)]
    [InlineData(900L, 1999L, 1000L, 900L, 100L)] // a last byte after the end stops at the end
    [InlineData(999L, 999L, 1000L, 999L, 1L)]
    [InlineData(500L, null, 1000L, 500L, 500L)] // to the end
    [InlineData(null, 100L, 1000L, 900L, 100L)] // the last 100 bytes
    [InlineData(null, 5000L, 1000L, 0L, 1000L)] // a suffix longer than the blob is the whole blob
    public void A_range_within_a_blob_is_its_offset_and_its_length(long? first, long? last, long total, long offset, long length) =>
        new ByteRange(first, last).Within(total).ShouldBe((offset, length));

    [Theory]
    [InlineData(1000L, 1000L, 1000L)] // starts at the end
    [InlineData(5000L, null, 1000L)] // starts after it
    [InlineData(0L, 99L, 0L)] // an empty blob has no byte to give
    [InlineData(null, 100L, 0L)]
    public void A_range_that_starts_at_the_end_or_after_it_is_not_satisfiable(long? first, long? last, long total) =>
        new ByteRange(first, last).Within(total).ShouldBeNull();

    [Theory]
    [InlineData("0-255")]
    [InlineData("256-511")]
    [InlineData("65280-65535")]
    public void A_block_of_256_code_points_from_a_multiple_of_256_is_a_block_of_glyphs(string range) => MapEndpoints.GlyphBlock(range).ShouldBe(range);

    [Theory]
    [InlineData("0-256")] // not 256 code points
    [InlineData("1-256")] // not from a multiple of 256
    [InlineData("65536-65791")] // out of the basic multilingual plane
    [InlineData("00-255")]
    [InlineData("0-255.pbf")]
    [InlineData("../0-255")]
    [InlineData("-255")]
    [InlineData("")]
    public void Any_other_block_is_not_one(string range) => MapEndpoints.GlyphBlock(range).ShouldBeNull();
}
