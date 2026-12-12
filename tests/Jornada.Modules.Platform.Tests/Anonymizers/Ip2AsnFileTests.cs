using System.Net;
using Jornada.Modules.Platform.Anonymizers;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Anonymizers;

/// <summary>
/// The reading of <c>ip2asn-combined.tsv</c> (05 §7.6, F12; BLK-F1-007 part 7d): only the ranges of the curated list, merged so that none overlaps another of
/// its family, and a file whose format changed is rejected instead of loaded in part.
/// </summary>
public sealed class Ip2AsnFileTests
{
    private static readonly HashSet<long> Kept = [16509, 13335];

    [Fact]
    [Trait("TST", "TST-064")]
    public async Task F12_keeps_only_the_ranges_of_the_list_merging_the_adjacent_ones_of_one_system_and_the_ones_that_overlap()
    {
        var read = await ReadAsync(
            "1.0.0.0\t1.0.0.255\t13335\tUS\tCLOUDFLARENET",
            "1.0.1.0\t1.0.3.255\t4134\tCN\tCHINANET-BACKBONE",
            "3.0.0.0\t3.0.255.255\t16509\tUS\tAMAZON-02",
            "3.1.0.0\t3.1.255.255\t16509\tUS\tAMAZON-02",
            "3.2.0.0\t3.2.0.255\t13335\tUS\tCLOUDFLARENET",
            "3.2.0.128\t3.2.1.255\t16509\tUS\tAMAZON-02",
            "187.188.0.0\t187.191.255.255\t8151\tMX\tUninet S.A. de C.V.",
            "2600:1f00::\t2600:1fff:ffff:ffff:ffff:ffff:ffff:ffff\t16509\tUS\tAMAZON-02",
            "2606:4700::\t2606:4700:ffff:ffff:ffff:ffff:ffff:ffff\t13335\tUS\tCLOUDFLARENET",
            "0.0.0.0\t0.255.255.255\t0\tNone\tNot routed");

        read.Lines.ShouldBe(10);
        read.Ranges.Select(Describe).ShouldBe([
            "4 1.0.0.0-1.0.0.255 13335",
            "4 3.0.0.0-3.1.255.255 16509",
            "4 3.2.0.0-3.2.1.255 13335",
            "6 2600:1f00::-2600:1fff:ffff:ffff:ffff:ffff:ffff:ffff 16509",
            "6 2606:4700::-2606:4700:ffff:ffff:ffff:ffff:ffff:ffff 13335",
        ]);
    }

    [Fact]
    public async Task Adjacent_ranges_of_different_systems_stay_apart_and_the_order_of_the_file_does_not_matter()
    {
        var read = await ReadAsync(
            "3.2.0.0\t3.2.0.255\t13335\tUS\tCLOUDFLARENET",
            "3.0.0.0\t3.1.255.255\t16509\tUS\tAMAZON-02",
            "255.255.255.0\t255.255.255.255\t16509\tUS\tAMAZON-02");

        read.Ranges.Select(Describe).ShouldBe([
            "4 3.0.0.0-3.1.255.255 16509",
            "4 3.2.0.0-3.2.0.255 13335",
            "4 255.255.255.0-255.255.255.255 16509",
        ]);
    }

    [Fact]
    public void The_last_range_of_a_family_merges_without_overflowing()
    {
        var merged = Ip2AsnFile.Merge([
            new AnonymizerRange(AnonymizerFamilies.IPv6, UInt128.MaxValue - 15, UInt128.MaxValue, 16509),
            new AnonymizerRange(AnonymizerFamilies.IPv6, UInt128.MaxValue - 3, UInt128.MaxValue, 16509),
        ]);

        merged.ShouldHaveSingleItem().End.ShouldBe(UInt128.MaxValue);
        merged[0].StartBytes.Length.ShouldBe(16);
    }

    [Fact]
    public async Task A_line_with_a_carriage_return_or_without_the_last_newline_is_read()
    {
        var read = await Ip2AsnFile.ReadAsync(
            new StringReader("3.0.0.0\t3.0.0.255\t16509\tUS\tAMAZON-02\r\n3.0.1.0\t3.0.1.255\t16509"), Kept, TestContext.Current.CancellationToken);

        read.Lines.ShouldBe(2);
        read.Ranges.Select(Describe).ShouldBe(["4 3.0.0.0-3.0.1.255 16509"]);
    }

    [Theory]
    [InlineData("3.0.0.0 3.0.0.255 16509 US AMAZON-02", "separated by tabs")]
    [InlineData("3.0.0.0\t3.0.0.255", "separated by tabs")]
    [InlineData("3.0.0.0\t3.0.0.255\tAS16509\tUS\tAMAZON-02", "not a number of 32 bits")]
    [InlineData("3.0.0.0\t3.0.0.255\t4294967296\tUS\tX", "not a number of 32 bits")]
    [InlineData("3.0.0.0\t3.0.0.255\t-16509\tUS\tX", "not a number of 32 bits")]
    [InlineData("", "separated by tabs")]
    [InlineData("3.0.0.255\t3.0.0.0\t16509\tUS\tAMAZON-02", "in order")]
    [InlineData("3.0.0.0\t2600:1f00::\t16509\tUS\tAMAZON-02", "of one family")]
    [InlineData("3.0\t3.0.0.255\t16509\tUS\tAMAZON-02", "of one family")]
    [InlineData("003.0.0.0\t3.0.0.255\t16509\tUS\tAMAZON-02", "of one family")]
    [InlineData("::ffff:3.0.0.0\t::ffff:3.0.0.255\t16509\tUS\tAMAZON-02", "of one family")]
    [InlineData("fe80::1%3\tfe80::2\t16509\tUS\tAMAZON-02", "of one family")]
    [InlineData("amazon\t3.0.0.255\t16509\tUS\tAMAZON-02", "of one family")]
    public async Task A_file_whose_format_changed_is_rejected_with_the_line_and_the_reason(string line, string reason)
    {
        var exception = await Should.ThrowAsync<InvalidDataException>(() => ReadAsync("1.0.0.0\t1.0.0.255\t13335\tUS\tCLOUDFLARENET", line));

        exception.Message.ShouldContain("Line 2 ");
        exception.Message.ShouldContain(reason);
    }

    [Fact]
    public async Task The_addresses_of_a_system_outside_the_list_are_not_read()
    {
        // Only the kept lines are read further: a range of another system that .NET could not read does not reject the file.
        var read = await ReadAsync("unknown\tunknown\t4134\tCN\tCHINANET-BACKBONE", "3.0.0.0\t3.0.0.255\t16509\tUS\tAMAZON-02");

        read.Ranges.Select(Describe).ShouldBe(["4 3.0.0.0-3.0.0.255 16509"]);
    }

    [Fact]
    public async Task A_line_longer_than_the_limit_is_not_a_line_of_the_file()
    {
        var exception = await Should.ThrowAsync<InvalidDataException>(
            () => ReadAsync("3.0.0.0\t3.0.0.255\t16509\tUS\t" + new string('A', Ip2AsnFile.MaxLineLength)));

        exception.Message.ShouldContain($"longer than {Ip2AsnFile.MaxLineLength} characters");
    }

    [Fact]
    public async Task The_bounded_stream_refuses_to_give_more_than_its_limit()
    {
        await using var bounded = new BoundedReadStream(new MemoryStream(new byte[100]), 64);
        var buffer = new byte[48];

        await bounded.ReadExactlyAsync(buffer, TestContext.Current.CancellationToken);
        await Should.ThrowAsync<InvalidDataException>(async () => await bounded.ReadExactlyAsync(buffer, TestContext.Current.CancellationToken));
    }

    private static Task<Ip2AsnRead> ReadAsync(params string[] lines) =>
        Ip2AsnFile.ReadAsync(new StringReader(string.Join('\n', lines) + "\n"), Kept, TestContext.Current.CancellationToken);

    private static string Describe(AnonymizerRange range) =>
        $"{range.Family} {new IPAddress(range.StartBytes)}-{new IPAddress(range.EndBytes)} {range.Asn}";
}
