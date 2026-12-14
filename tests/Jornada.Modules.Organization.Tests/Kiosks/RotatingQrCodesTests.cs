using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Kiosks;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Kiosks;

/// <summary>
/// The rules of the rotating QR beyond the vectors (RF-VER-004, RN-142, 05 §7.3, ADR-006; BLK-F1-024 part 24a): the window of each step and its edges, the
/// tolerance of one window, the HMAC before the window, the form of the text and the arguments a caller can get wrong. The keys are test data, fixed here.
/// </summary>
public sealed class RotatingQrCodesTests
{
    // Test keys only: never the secret of a kiosk.
    private static readonly byte[] Key = [.. Enumerable.Range(0, 32).Select(static value => (byte)value)];

    private static readonly byte[] OtherKey = [.. Enumerable.Range(0, 32).Select(static value => (byte)(255 - value))];

    private static readonly Instant Morning = Instant.FromUtc(2027, 1, 15, 15, 1, 58) + Duration.FromMilliseconds(120);

    private static RotatingQrKiosk Kiosk(int stepSeconds = 30) => new("T4KQ", "8H2M", stepSeconds);

    private static Instant StartOf(long window, int stepSeconds) => Instant.FromUnixTimeSeconds(window * stepSeconds);

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(120)]
    public void RF_VER_004_a_window_starts_on_a_multiple_of_the_step_and_ends_one_tick_before_the_next(int stepSeconds)
    {
        var window = RotatingQrCodes.Window(Morning, stepSeconds);
        var start = StartOf(window, stepSeconds);

        start.ShouldBeLessThanOrEqualTo(Morning);
        RotatingQrCodes.Window(start, stepSeconds).ShouldBe(window);
        RotatingQrCodes.Window(start - Duration.Epsilon, stepSeconds).ShouldBe(window - 1);
        RotatingQrCodes.Window(start + Duration.FromSeconds(stepSeconds) - Duration.Epsilon, stepSeconds).ShouldBe(window);
        RotatingQrCodes.Window(start + Duration.FromSeconds(stepSeconds), stepSeconds).ShouldBe(window + 1);
    }

    [Fact]
    public void The_windows_before_the_epoch_round_towards_the_start_of_time()
    {
        RotatingQrCodes.Window(NodaConstants.UnixEpoch, 30).ShouldBe(0);
        RotatingQrCodes.Window(NodaConstants.UnixEpoch - Duration.Epsilon, 30).ShouldBe(-1);
        RotatingQrCodes.Window(NodaConstants.UnixEpoch - Duration.FromSeconds(30), 30).ShouldBe(-1);
        RotatingQrCodes.Window(NodaConstants.UnixEpoch - Duration.FromSeconds(30) - Duration.Epsilon, 30).ShouldBe(-2);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(120)]
    public void RN_142_a_QR_checks_the_punch_within_one_window_either_way_and_is_expired_from_two(int stepSeconds)
    {
        var kiosk = Kiosk(stepSeconds);
        var token = RotatingQrCodes.Issue(Key, kiosk, Morning);
        var start = StartOf(token.Window, stepSeconds);
        var step = Duration.FromSeconds(stepSeconds);

        foreach (var delta in Enumerable.Range(-4, 9))
        {
            var expected = Math.Abs(delta) <= 1 ? RotatingQrResult.Valid : RotatingQrResult.Expired;
            foreach (var at in new[] { start + (delta * step), start + ((delta + 1) * step) - Duration.Epsilon })
            {
                RotatingQrCodes.Verify(Key, kiosk, token, at).ShouldBe(new RotatingQrCheck(expected, token.Window), $"{delta} windows away, at {at}");
            }
        }
    }

    [Fact]
    public void RN_142_every_altered_symbol_of_the_HMAC_is_a_false_signature_and_never_names_a_window()
    {
        var kiosk = Kiosk();
        var token = RotatingQrCodes.Issue(Key, kiosk, Morning);
        var mac = token.Text[^RotatingQrToken.MacSymbols..];
        var prefix = token.Text[..^RotatingQrToken.MacSymbols];

        for (var index = 0; index < RotatingQrToken.MacSymbols; index++)
        {
            // Four steps along the alphabet keep the two zero bits of the last symbol, so every altered text is still canonical.
            var symbol = RotatingQrKiosk.Crockford[(RotatingQrKiosk.Crockford.IndexOf(mac[index], StringComparison.Ordinal) + 4) % 32];
            var altered = prefix + mac[..index] + symbol + mac[(index + 1)..];
            RotatingQrToken.TryParse(altered, out var forged).ShouldBeTrue(altered);

            RotatingQrCodes.Verify(Key, kiosk, forged, Morning).ShouldBe(new RotatingQrCheck(RotatingQrResult.SignatureInvalid, null), altered);
        }
    }

    [Fact]
    public void RN_142_the_HMAC_is_checked_before_the_window_so_a_forged_old_QR_is_a_false_signature_not_an_expired_one()
    {
        var kiosk = Kiosk();
        var genuine = RotatingQrCodes.Issue(Key, kiosk, Morning);
        var forged = RotatingQrCodes.Issue(OtherKey, kiosk, Morning);
        var muchLater = Morning + Duration.FromHours(5);

        RotatingQrCodes.Verify(Key, kiosk, genuine, muchLater).Result.ShouldBe(RotatingQrResult.Expired);
        RotatingQrCodes.Verify(Key, kiosk, forged, muchLater).ShouldBe(new RotatingQrCheck(RotatingQrResult.SignatureInvalid, null));
        RotatingQrCodes.Verify(Key, kiosk, forged, Morning).ShouldBe(new RotatingQrCheck(RotatingQrResult.SignatureInvalid, null));
    }

    [Fact]
    public void ADR_006_the_HMAC_binds_the_tenant_the_kiosk_and_the_window_so_each_change_gives_another_token()
    {
        var kiosk = Kiosk();
        var window = RotatingQrCodes.Window(Morning, 30);
        var token = RotatingQrCodes.Issue(Key, kiosk, window).Text;

        RotatingQrCodes.Issue(Key, new RotatingQrKiosk("ZZ00", "8H2M", 30), window).Text.ShouldNotBe(token);
        RotatingQrCodes.Issue(Key, new RotatingQrKiosk("T4KQ", "K7Q3", 30), window).Text[^RotatingQrToken.MacSymbols..]
            .ShouldNotBe(token[^RotatingQrToken.MacSymbols..]);
        RotatingQrCodes.Issue(Key, kiosk, window + 1).Text[^RotatingQrToken.MacSymbols..].ShouldNotBe(token[^RotatingQrToken.MacSymbols..]);
        RotatingQrCodes.Issue(OtherKey, kiosk, window).Text.ShouldNotBe(token);
        RotatingQrCodes.Issue(Key, new RotatingQrKiosk("T4KQ", "8H2M", 15), window).Text.ShouldBe(token, "the step chooses the window, it is not signed");
    }

    [Fact]
    public void RF_VER_004_a_token_is_a_short_text_of_the_alphanumeric_mode_of_a_QR_and_reads_back_to_itself()
    {
        var token = RotatingQrCodes.Issue(Key, Kiosk(), Morning);

        token.Text.Length.ShouldBe(45, "~50 characters (ADR-006)");
        token.Text.ShouldAllBe(static character => "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:".Contains(character));
        RotatingQrToken.TryParse(token.Text, out var read).ShouldBeTrue();
        read.Text.ShouldBe(token.Text);
        read.KioskShortCode.ShouldBe("8H2M");
        read.Window.ShouldBe(token.Window);
        read.Mac.ToArray().ShouldBe(token.Mac.ToArray());
        read.Mac.Length.ShouldBe(RotatingQrToken.MacLength);
    }

    [Fact]
    public void The_greatest_window_reads_and_is_far_from_any_trusted_time_without_an_overflow()
    {
        var kiosk = Kiosk(15);
        var token = RotatingQrCodes.Issue(Key, kiosk, long.MaxValue);

        token.Text.ShouldContain("." + long.MaxValue + ".");
        RotatingQrToken.TryParse(token.Text, out var read).ShouldBeTrue();
        RotatingQrCodes.Verify(Key, kiosk, read, Morning).ShouldBe(new RotatingQrCheck(RotatingQrResult.Expired, long.MaxValue));
        RotatingQrCodes.Verify(Key, kiosk, read, Instant.MinValue).ShouldBe(new RotatingQrCheck(RotatingQrResult.Expired, long.MaxValue));
        RotatingQrToken.TryParse(token.Text.Replace("." + long.MaxValue + ".", ".9223372036854775808.", StringComparison.Ordinal), out _).ShouldBeFalse();
    }

    [Fact]
    public void A_null_text_does_not_read()
    {
        RotatingQrToken.TryParse(null, out var token).ShouldBeFalse();
        token.ShouldBeNull();
        RotatingQrCheck.Malformed.ShouldBe(new RotatingQrCheck(RotatingQrResult.Malformed, null));
    }

    [Fact]
    public void A_kiosk_other_than_the_one_the_QR_names_is_a_mistake_of_the_caller_not_a_verdict()
    {
        var token = RotatingQrCodes.Issue(Key, Kiosk(), Morning);

        Should.Throw<ArgumentException>(() => RotatingQrCodes.Verify(Key, new RotatingQrKiosk("T4KQ", "K7Q3", 30), token, Morning)).ParamName.ShouldBe("kiosk");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(64)]
    public void A_secret_of_other_than_256_bits_is_refused_without_repeating_it(int length)
    {
        var secret = Enumerable.Repeat((byte)0xA7, length).ToArray();
        var token = RotatingQrCodes.Issue(Key, Kiosk(), Morning);

        var issue = Should.Throw<ArgumentException>(() => RotatingQrCodes.Issue(secret, Kiosk(), Morning));
        var verify = Should.Throw<ArgumentException>(() => RotatingQrCodes.Verify(secret, Kiosk(), token, Morning));

        foreach (var exception in new[] { issue, verify })
        {
            exception.ParamName.ShouldBe("secret");
            exception.Message.ShouldNotContain("A7", Case.Insensitive);
            exception.Message.ShouldNotContain("167");
        }
    }

    [Fact]
    public void A_QR_is_issued_only_from_the_epoch_on_and_for_a_window_of_zero_or_more()
    {
        RotatingQrCodes.Issue(Key, Kiosk(), NodaConstants.UnixEpoch).Window.ShouldBe(0);
        Should.Throw<ArgumentOutOfRangeException>(() => RotatingQrCodes.Issue(Key, Kiosk(), NodaConstants.UnixEpoch - Duration.Epsilon));
        Should.Throw<ArgumentOutOfRangeException>(() => RotatingQrCodes.Issue(Key, Kiosk(), -1L));
    }

    [Theory]
    [InlineData(14)]
    [InlineData(121)]
    [InlineData(0)]
    [InlineData(-30)]
    public void A_step_outside_15_to_120_seconds_is_refused(int stepSeconds)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new RotatingQrKiosk("T4KQ", "8H2M", stepSeconds));
        Should.Throw<ArgumentOutOfRangeException>(() => RotatingQrCodes.Window(Morning, stepSeconds));
    }

    [Theory]
    [InlineData(15)]
    [InlineData(120)]
    public void The_steps_at_the_bounds_are_valid(int stepSeconds)
    {
        new RotatingQrKiosk("T4KQ", "8H2M", stepSeconds).Step.ShouldBe(Duration.FromSeconds(stepSeconds));
    }

    [Theory]
    [InlineData("8h2m")]
    [InlineData("8H2")]
    [InlineData("8H2MX")]
    [InlineData("8I2M")]
    [InlineData("8L2M")]
    [InlineData("8O2M")]
    [InlineData("8U2M")]
    [InlineData("8H|M")]
    [InlineData("8H.M")]
    [InlineData("")]
    public void A_short_code_is_four_symbols_of_Crockfords_base32_in_capitals(string code)
    {
        RotatingQrKiosk.IsShortCode(code).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => new RotatingQrKiosk(code, "8H2M", 30)).ParamName.ShouldBe("tenantShortCode");
        Should.Throw<ArgumentException>(() => new RotatingQrKiosk("T4KQ", code, 30)).ParamName.ShouldBe("kioskShortCode");
    }

    [Fact]
    public void Neither_a_token_nor_a_kiosk_prints_more_than_it_must()
    {
        var token = RotatingQrCodes.Issue(Key, Kiosk(), Morning);

        token.ToString().ShouldBe(nameof(RotatingQrToken));
        Kiosk().ToString().ShouldNotContain(Convert.ToHexString(Key), Case.Insensitive);
    }
}
