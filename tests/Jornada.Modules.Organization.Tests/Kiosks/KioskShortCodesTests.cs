using Jornada.Modules.Organization.Domain.Kiosks;
using Jornada.Modules.Organization.Kiosks;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Kiosks;

/// <summary>
/// The short code of a kiosk (06 ENT-Kiosk <c>ShortCode</c>; BLK-F1-024 part 24b): 4 symbols of Crockford's base32 from a cryptographic source, and the
/// search of one that no kiosk of the tenant has, with a source that the tests script. The query against SQL and the unique index are tested in
/// <c>tests/Jornada.IntegrationTests/KioskSchemaTests.cs</c>.
/// </summary>
public sealed class KioskShortCodesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void A_new_short_code_is_four_symbols_of_crockford_base32_in_capitals_that_the_rotating_qr_accepts()
    {
        for (var draw = 0; draw < 1000; draw++)
        {
            var code = KioskShortCodes.New();
            code.Length.ShouldBe(RotatingQrKiosk.ShortCodeLength);
            RotatingQrKiosk.IsShortCode(code).ShouldBeTrue(code);
            new RotatingQrKiosk("T4KQ", code, KioskVocabulary.DefaultQrStepSeconds).KioskShortCode.ShouldBe(code);
        }
    }

    [Fact]
    public void The_short_codes_use_the_whole_alphabet_and_never_the_letters_it_leaves_out()
    {
        // 16 000 symbols over 32: each is expected some 500 times, and the chance that one never shows is below 10⁻²⁰⁰.
        var symbols = string.Concat(Enumerable.Range(0, 4000).Select(static _ => KioskShortCodes.New()));

        symbols.Distinct().Order().ShouldBe(RotatingQrKiosk.Crockford.Order());
        symbols.IndexOfAny(['I', 'L', 'O', 'U']).ShouldBe(-1);
    }

    [Fact]
    public void The_source_of_the_product_draws_random_short_codes_and_the_module_registers_it_once_for_the_whole_host()
    {
        RotatingQrKiosk.IsShortCode(new RandomKioskShortCodeSource().Next()).ShouldBeTrue();

        var services = new ServiceCollection().AddOrganizationModule();

        var source = services.Where(static descriptor => descriptor.ServiceType == typeof(IKioskShortCodeSource)).ShouldHaveSingleItem();
        (source.ImplementationType, source.Lifetime).ShouldBe((typeof(RandomKioskShortCodeSource), ServiceLifetime.Singleton));
    }

    [Fact]
    public async Task The_free_short_code_is_the_first_candidate_not_taken_in_the_tenant()
    {
        var checkedCodes = new List<string>();

        var code = await KioskShortCodeAllocator.FirstFreeAsync(
            new ScriptedShortCodes("K7Q3", "8H2M", "ZZZZ"),
            (candidate, _) =>
            {
                checkedCodes.Add(candidate);
                return Task.FromResult(candidate == "K7Q3");
            },
            Token);

        code.ShouldBe("8H2M");
        checkedCodes.ShouldBe(["K7Q3", "8H2M"], "each candidate is checked once, in order, and the search stops at the first free one");
    }

    [Fact]
    public async Task After_sixteen_taken_candidates_the_search_gives_up_instead_of_looping()
    {
        var checks = 0;

        var exception = await Should.ThrowAsync<InvalidOperationException>(() => KioskShortCodeAllocator.FirstFreeAsync(
            new RandomKioskShortCodeSource(),
            (_, _) =>
            {
                checks++;
                return Task.FromResult(true);
            },
            Token));

        checks.ShouldBe(KioskShortCodeAllocator.MaxTries);
        KioskShortCodeAllocator.MaxTries.ShouldBe(16);
        exception.Message.ShouldContain("16 tries");
    }

    [Theory]
    [InlineData("k7q3")]
    [InlineData("K7Q")]
    [InlineData("K7Q3X")]
    [InlineData("K7QI")]
    [InlineData("K7QU")]
    [InlineData("K7Q|")]
    [InlineData("")]
    public async Task A_candidate_that_is_not_a_short_code_is_a_fault_of_the_source_and_is_never_checked_nor_returned(string candidate)
    {
        var checks = 0;
        // A valid free code after the bad one: an allocator that skipped the bad candidate would return it instead of stopping.
        var source = new ScriptedShortCodes(candidate, "8H2M");

        var exception = await Should.ThrowAsync<InvalidOperationException>(() => KioskShortCodeAllocator.FirstFreeAsync(
            source,
            (_, _) =>
            {
                checks++;
                return Task.FromResult(false);
            },
            Token));

        exception.Message.ShouldContain("is not 4 symbols of Crockford's base32", Case.Sensitive, "the fault of the source, not running out of tries");
        source.Drawn.ShouldBe(1, "the search stops at the bad candidate and draws no other");
        checks.ShouldBe(0);
    }

    /// <summary>
    /// A source that draws the given candidates in order and counts them. After the last one it fails with <see cref="ScriptExhaustedException"/>, never
    /// with an <see cref="InvalidOperationException"/> like the faults of the allocator (or the one of an empty <c>Queue&lt;T&gt;</c>), so that running out
    /// of the script never passes for one of them.
    /// </summary>
    private sealed class ScriptedShortCodes(params string[] codes) : IKioskShortCodeSource
    {
        public int Drawn { get; private set; }

        public string Next() => Drawn < codes.Length
            ? codes[Drawn++]
            : throw new ScriptExhaustedException($"The scripted source drew all its {codes.Length} candidates and was asked for one more.");
    }

    /// <summary>A test that asked the scripted source for more candidates than it scripted.</summary>
    private sealed class ScriptExhaustedException(string message) : Exception(message);
}
