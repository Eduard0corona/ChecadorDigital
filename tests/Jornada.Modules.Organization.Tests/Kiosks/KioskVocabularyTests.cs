using Jornada.Modules.Organization.Domain.Kiosks;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Kiosks;

/// <summary>
/// The words of a kiosk (06 ENT-Kiosk, ENT-KioskPairingCode; BLK-F1-024 part 24b), from which the CHECKs of <c>org.Kiosk</c> are built: one text per set of
/// identification methods, the client <c>kiosk:{Id}</c> of 07, and the 10 minutes and 7 days of a pairing code.
/// </summary>
public sealed class KioskVocabularyTests
{
    [Fact]
    public void The_identification_methods_of_06_give_eight_texts_one_per_set_each_in_the_canonical_order()
    {
        KioskVocabulary.IdentificationMethods.ShouldBe(["Pin", "Card", "EmployeeQr"]);
        KioskVocabulary.IdentificationMethodSets.ShouldBe(
            ["", "Pin", "Card", "Pin,Card", "EmployeeQr", "Pin,EmployeeQr", "Card,EmployeeQr", "Pin,Card,EmployeeQr"], ignoreOrder: true);
        KioskVocabulary.IdentificationMethodSets.ShouldBeUnique();
        KioskVocabulary.IdentificationMethodSets.ShouldAllBe(static text => text.Length <= 64, "06: IdentificationMethods vc(64)");
    }

    [Theory]
    [InlineData(new string[0], "")]
    [InlineData(new[] { "Pin" }, "Pin")]
    [InlineData(new[] { "Card", "Pin" }, "Pin,Card")]
    [InlineData(new[] { "EmployeeQr", "Card", "Pin" }, "Pin,Card,EmployeeQr")]
    [InlineData(new[] { "EmployeeQr", "Pin" }, "Pin,EmployeeQr")]
    public void A_set_of_methods_in_any_order_has_one_text_that_the_table_admits(string[] methods, string expected)
    {
        var text = KioskVocabulary.IdentificationMethodsText(methods);

        text.ShouldBe(expected);
        KioskVocabulary.IdentificationMethodSets.ShouldContain(text);
    }

    [Theory]
    [InlineData(new[] { "Face" }, "a method outside 06")]
    [InlineData(new[] { "pin" }, "case-sensitive")]
    [InlineData(new[] { "Pin", "Pin" }, "a method twice")]
    [InlineData(new[] { "Pin,Card" }, "a text, not a method")]
    [InlineData(new[] { "" }, "an empty method")]
    public void A_method_outside_06_or_named_twice_is_refused(string[] methods, string reason) =>
        Should.Throw<ArgumentException>(() => KioskVocabulary.IdentificationMethodsText(methods), reason).ParamName.ShouldBe("methods");

    [Fact]
    public void The_client_of_a_kiosk_is_kiosk_and_its_id_in_lower_case_as_07_shows_it()
    {
        KioskVocabulary.OidcClientId(Guid.Parse("0193D0AA-5B1C-7E2F-8A3B-4C5D6E7F8091")).ShouldBe("kiosk:0193d0aa-5b1c-7e2f-8a3b-4c5d6e7f8091");
        KioskVocabulary.OidcClientId(Guid.CreateVersion7()).Length.ShouldBeLessThanOrEqualTo(100, "06: OidcClientId vc(100)");
    }

    [Fact]
    public void A_pairing_code_lives_10_minutes_and_is_kept_7_days_and_a_new_kiosk_steps_every_30_seconds()
    {
        KioskVocabulary.PairingCodeLifetime.ShouldBe(Duration.FromMinutes(10));
        KioskVocabulary.PairingCodeLifetime.ShouldBe(Duration.FromMinutes(KioskVocabulary.PairingCodeLifetimeMinutes));
        KioskVocabulary.PairingCodeRetention.ShouldBe(Duration.FromDays(7));
        KioskVocabulary.DefaultQrStepSeconds.ShouldBe(30);
        KioskVocabulary.DefaultQrStepSeconds.ShouldBeInRange(RotatingQrKiosk.MinStepSeconds, RotatingQrKiosk.MaxStepSeconds);
    }

    [Fact]
    public void Every_word_fits_its_column_of_06()
    {
        KioskVocabulary.Statuses.ShouldBe(["Pending", "Active", "Revoked"]);
        KioskVocabulary.Modes.ShouldBe(["RotatingQr", "PunchStation", "Both"]);
        KioskVocabulary.KeyStorages.ShouldBe(["StrongBox", "TEE", "SecureEnclave", "Software"]);
        new[] { KioskVocabulary.Statuses, KioskVocabulary.Modes, KioskVocabulary.KeyStorages }.SelectMany(static words => words)
            .ShouldAllBe(static word => word.Length <= 16, "06: Status, Mode and KeyStorage vc(16)");
    }
}
