using Jornada.Modules.Platform.Contracts.Features;
using Jornada.Modules.Platform.Features;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Features;

/// <summary>
/// The mark of the cutover of 19h to 4i read from its global row of <c>plat.FeatureFlag</c> (06 ENT-ApprovalRoute, «Corte de 19h a 4i»; BLK-F2-004 part
/// 4i-3b-1, decision of the owner of 31 December 2026, option (a)): a row that is off, a value that is not exactly a JSON string with an instant in UTC,
/// or an instant after now, is "sin marca"; never a guess.
/// </summary>
public sealed class ApprovalsCutoverTests
{
    private static readonly Instant Now = Instant.FromUtc(2027, 1, 20, 18, 0);

    [Fact]
    public void SUPUESTO_218_an_instant_in_utc_at_or_before_now_is_the_mark_and_a_row_that_is_off_never_is()
    {
        ApprovalsCutover.Read(true, "\"2027-01-20T06:00:00Z\"", Now).ShouldBe(Instant.FromUtc(2027, 1, 20, 6, 0));
        ApprovalsCutover.Read(true, "\"2027-01-20T18:00:00Z\"", Now).ShouldBe(Now, "the very instant of the read counts");
        ApprovalsCutover.Read(true, "\"2027-01-20T06:00:00.123456789Z\"", Now)
            .ShouldBe(Instant.FromUtc(2027, 1, 20, 6, 0).PlusNanoseconds(123_456_789), "up to nine digits of fractions");
        ApprovalsCutover.Read(true, " \"2027-01-20T06:00:00Z\" ", Now).ShouldBe(Instant.FromUtc(2027, 1, 20, 6, 0), "blanks around the JSON value are JSON");

        // The same value with Enabled = 0 (decision of the owner, option (a)).
        ApprovalsCutover.Read(false, "\"2027-01-20T06:00:00Z\"", Now).ShouldBeNull();
    }

    [Fact]
    public void SUPUESTO_218_an_instant_after_now_is_not_a_mark_yet()
    {
        ApprovalsCutover.Read(true, "\"2027-01-20T18:00:00.001Z\"", Now).ShouldBeNull();
        ApprovalsCutover.Read(true, "\"2027-02-01T00:00:00Z\"", Now).ShouldBeNull();

        // Control of the same shape: the same value read once its instant has come.
        ApprovalsCutover.Read(true, "\"2027-02-01T00:00:00Z\"", Instant.FromUtc(2027, 2, 1, 0, 0)).ShouldBe(Instant.FromUtc(2027, 2, 1, 0, 0));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("\"2027-01-20T06:00:00Z")]
    [InlineData("\"2027-01-20T06:00:00Z\" \"2027-01-20T06:00:00Z\"")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("1800000000")]
    [InlineData("{\"at\":\"2027-01-20T06:00:00Z\"}")]
    [InlineData("[\"2027-01-20T06:00:00Z\"]")]
    [InlineData("\"2027-01-20T06:00:00\"")]
    [InlineData("\"2027-01-20T06:00:00z\"")]
    [InlineData("\"2027-01-20T06:00:00+00:00\"")]
    [InlineData("\"2027-01-20T00:00:00-06:00\"")]
    [InlineData("\"2027-01-20T06:00Z\"")]
    [InlineData("\"2027-01-20\"")]
    [InlineData("\"2027-01-20 06:00:00Z\"")]
    [InlineData("\"2027-01-20T06:00:00.1234567891Z\"")]
    [InlineData("\"2027-02-30T06:00:00Z\"")]
    [InlineData("\"2027-01-20T24:00:00Z\"")]
    [InlineData("\"\"")]
    [InlineData("\"\\uD800\"")]
    public void SUPUESTO_218_a_value_that_is_not_exactly_a_json_string_with_an_instant_in_utc_is_no_mark(string? valueJson)
    {
        ApprovalsCutover.Read(true, valueJson, Now).ShouldBeNull();

        // Control of the same shape: the canonical value of the same row is the mark.
        ApprovalsCutover.Read(true, "\"2027-01-20T06:00:00Z\"", Now).ShouldNotBeNull();
    }

    [Fact]
    public void SUPUESTO_218_an_unpaired_surrogate_stored_as_is_in_the_text_is_no_mark()
    {
        // Review 5107761369 of #599: the character U+D800 itself, not its escape, inside the JSON string; ISJSON lets it through and the transcoding to
        // UTF-8 rejects it. Unreadable, so no mark; built from the char so that the source holds no unpaired surrogate.
        var valueJson = "\"" + (char)0xD800 + "\"";
        ApprovalsCutover.Read(true, valueJson, Now).ShouldBeNull();

        // Control of the same shape: the same quotes around the canonical instant are the mark.
        ApprovalsCutover.Read(true, "\"" + "2027-01-20T06:00:00Z" + "\"", Now).ShouldNotBeNull();
    }

    [Fact]
    public void The_global_row_is_the_one_06_names_and_the_module_registers_the_reader_for_the_scope()
    {
        (ApprovalsCutover.Key, ApprovalsCutover.GlobalScope).ShouldBe(("Approvals.v2_cutover_completed", "Global"));

        var services = new ServiceCollection().AddPlatformModule();
        var descriptor = services.Single(static service => service.ServiceType == typeof(IApprovalsCutover));
        (descriptor.ImplementationType, descriptor.Lifetime).ShouldBe((typeof(ApprovalsCutover), ServiceLifetime.Scoped), "the context of the scope, no cache");
    }
}
