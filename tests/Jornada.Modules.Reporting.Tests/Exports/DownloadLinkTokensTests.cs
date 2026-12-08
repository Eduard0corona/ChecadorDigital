using System.Buffers.Text;
using System.Security.Cryptography;
using Jornada.Modules.Reporting.Domain.Exports;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The download links of an export (D39, SEC-054, TST-086 at unit level): at most 24 hours, never after the file, and only for the file, the user and the
/// tenant they were issued to.
/// </summary>
public sealed class DownloadLinkTokensTests
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static readonly Instant Issued = Instant.FromUtc(2027, 7, 15, 18, 0, 0).PlusNanoseconds(400_000_000);
    private static readonly Instant FileExpires = Instant.FromUtc(2027, 7, 22, 18, 0);
    private static readonly DownloadLinkClaims Claims = new(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "jornadas.csv");

    [Fact]
    public void A_link_lasts_at_most_24_hours_and_answers_expired_from_its_expiry_on()
    {
        var link = DownloadLinkTokens.Issue(Key, Claims, Issued, FileExpires);

        link.ExpiresAt.ShouldBe(Issued + Duration.FromHours(24));
        DownloadLinkTokens.Verify(Key, link.Token, Claims, Issued).ShouldBe(DownloadLinkVerdict.Valid);
        DownloadLinkTokens.Verify(Key, link.Token, Claims, link.ExpiresAt - Duration.FromTicks(1)).ShouldBe(DownloadLinkVerdict.Valid);
        DownloadLinkTokens.Verify(Key, link.Token, Claims, link.ExpiresAt).ShouldBe(DownloadLinkVerdict.Expired);
        DownloadLinkTokens.Verify(Key, link.Token, Claims, Issued + Duration.FromHours(24) + Duration.FromSeconds(1)).ShouldBe(DownloadLinkVerdict.Expired);
    }

    [Fact]
    public void A_link_is_rounded_down_to_the_millisecond_so_it_never_lasts_more_than_24_hours()
    {
        var odd = Issued.PlusNanoseconds(123_456);

        var link = DownloadLinkTokens.Issue(Key, Claims, odd, FileExpires);

        link.ExpiresAt.ShouldBe(Issued + Duration.FromHours(24));
        (link.ExpiresAt - odd).ShouldBeLessThanOrEqualTo(Duration.FromHours(24));
    }

    [Fact]
    public void A_link_never_outlives_its_file_and_agrees_with_the_file_at_its_last_instant()
    {
        var lastHour = FileExpires - Duration.FromMinutes(30);

        var link = DownloadLinkTokens.Issue(Key, Claims, lastHour, FileExpires);

        link.ExpiresAt.ShouldBe(FileExpires);
        foreach (var instant in new[] { FileExpires - Duration.FromMilliseconds(1), FileExpires - Duration.FromTicks(1), FileExpires, FileExpires + Duration.FromSeconds(1) })
        {
            var open = DownloadLinkTokens.Verify(Key, link.Token, Claims, instant) == DownloadLinkVerdict.Valid;
            open.ShouldBe(ExportJobs.FilesAvailable(ExportJobStatus.Completed, FileExpires, instant), $"{instant}: the link opens exactly while the file exists");
        }

        Should.Throw<InvalidOperationException>(() => DownloadLinkTokens.Issue(Key, Claims, FileExpires, FileExpires));
        Should.Throw<InvalidOperationException>(() => DownloadLinkTokens.Issue(Key, Claims, FileExpires + Duration.FromSeconds(1), FileExpires));
    }

    [Fact]
    public void In_the_last_millisecond_of_a_file_a_link_is_still_issued_in_force()
    {
        var last = FileExpires - Duration.FromNanoseconds(400_000);

        var link = DownloadLinkTokens.Issue(Key, Claims, last, FileExpires);

        link.ExpiresAt.ShouldBe(FileExpires);
        DownloadLinkTokens.Verify(Key, link.Token, Claims, last).ShouldBe(DownloadLinkVerdict.Valid);
    }

    [Fact]
    public void A_link_that_would_be_born_expired_is_not_issued()
    {
        // Only a file whose expiry is not a whole millisecond (06 ExpiresAtUtc is datetime2(3), so never one read from the database) leaves a link
        // rounded down to before now: it is refused instead of issued expired.
        var file = FileExpires.PlusNanoseconds(500_000);

        Should.Throw<InvalidOperationException>(() => DownloadLinkTokens.Issue(Key, Claims, FileExpires.PlusNanoseconds(100_000), file));
    }

    [Fact]
    public void A_link_is_issued_again_whenever_it_is_asked_for_and_each_one_works()
    {
        var first = DownloadLinkTokens.Issue(Key, Claims, Issued, FileExpires);
        var later = Issued + Duration.FromHours(30);

        var second = DownloadLinkTokens.Issue(Key, Claims, later, FileExpires);

        DownloadLinkTokens.Verify(Key, first.Token, Claims, later).ShouldBe(DownloadLinkVerdict.Expired);
        DownloadLinkTokens.Verify(Key, second.Token, Claims, later).ShouldBe(DownloadLinkVerdict.Valid);
    }

    [Fact]
    public void A_link_does_not_open_another_file_another_export_another_user_or_another_tenant()
    {
        var link = DownloadLinkTokens.Issue(Key, Claims, Issued, FileExpires);

        foreach (var other in new[]
        {
            Claims with { FileName = "marcajes.csv" },
            Claims with { ExportJobId = Guid.CreateVersion7() },
            Claims with { UserId = Guid.CreateVersion7() },
            Claims with { TenantId = Guid.CreateVersion7() },
        })
        {
            DownloadLinkTokens.Verify(Key, link.Token, other, Issued).ShouldBe(DownloadLinkVerdict.Invalid);
        }
    }

    [Fact]
    public void A_forged_or_altered_token_is_invalid_even_when_it_would_be_expired()
    {
        var link = DownloadLinkTokens.Issue(Key, Claims, Issued, FileExpires);
        var bytes = Base64Url.DecodeFromChars(link.Token);
        var later = (byte[])bytes.Clone();
        later[8]++;
        var flipped = (byte[])bytes.Clone();
        flipped[^1] ^= 1;
        var otherKey = RandomNumberGenerator.GetBytes(32);

        DownloadLinkTokens.Verify(Key, Base64Url.EncodeToString(later), Claims, Issued).ShouldBe(DownloadLinkVerdict.Invalid);
        DownloadLinkTokens.Verify(Key, Base64Url.EncodeToString(flipped), Claims, Issued).ShouldBe(DownloadLinkVerdict.Invalid);
        DownloadLinkTokens.Verify(otherKey, link.Token, Claims, Issued).ShouldBe(DownloadLinkVerdict.Invalid);
        DownloadLinkTokens.Verify(otherKey, link.Token, Claims, Issued + Duration.FromDays(3)).ShouldBe(DownloadLinkVerdict.Invalid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no es un token")]
    [InlineData("AQ")]
    [InlineData("AQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Something_that_is_not_a_token_is_invalid(string? token) =>
        DownloadLinkTokens.Verify(Key, token, Claims, Issued).ShouldBe(DownloadLinkVerdict.Invalid);

    [Fact]
    public void A_token_of_another_version_is_invalid()
    {
        var bytes = Base64Url.DecodeFromChars(DownloadLinkTokens.Issue(Key, Claims, Issued, FileExpires).Token);
        bytes[0] = 2;

        DownloadLinkTokens.Verify(Key, Base64Url.EncodeToString(bytes), Claims, Issued).ShouldBe(DownloadLinkVerdict.Invalid);
    }

    [Fact]
    public void The_token_is_safe_in_a_query_string_and_carries_no_identifier()
    {
        var token = DownloadLinkTokens.Issue(Key, Claims, Issued, FileExpires).Token;

        token.ShouldAllBe(static character => char.IsAsciiLetterOrDigit(character) || character == '-' || character == '_');
        Base64Url.DecodeFromChars(token).Length.ShouldBe(1 + sizeof(long) + 32);
    }

    [Fact]
    public void A_short_key_is_refused()
    {
        var shortKey = new byte[DownloadLinkTokens.MinKeyLength - 1];

        Should.Throw<InvalidOperationException>(() => DownloadLinkTokens.Issue(shortKey, Claims, Issued, FileExpires));
        Should.Throw<InvalidOperationException>(() => DownloadLinkTokens.Verify(shortKey, "x", Claims, Issued));
    }
}
