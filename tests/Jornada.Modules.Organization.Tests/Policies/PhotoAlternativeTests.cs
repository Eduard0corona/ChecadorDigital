using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Verification;
using Jornada.Modules.Organization.Policies;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>
/// The method alternative to the photo (D27, RF-VER-008, BLK-F1-023 part 23f): the rule in force for the worker less the photo. It asks for no photo and
/// no face, offers no channel the rule in force does not offer, and keeps every other method it asks for; it may ask for more in place of the photo.
/// </summary>
public sealed class PhotoAlternativeTests
{
    /// <summary>A plant with the QR or the zone and the photo on site from the app, the browser without a method on remote days, and the field with the photo at the clock-in.</summary>
    private const string Plant = """
        {"byWorkMode":{
          "OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["RotatingQr","Geofence"]},{"anyOf":["SelfieEvidence"]}]}},
          "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
          "Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]},
                   "ClockIn":{"allOf":[{"anyOf":["FreeLocation"]},{"anyOf":["SelfieEvidence"]}]}}}}
        """;

    /// <summary>The plant less the photo: what human resources assign by default.</summary>
    private const string PlantWithoutPhoto = """
        {"byWorkMode":{
          "OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["RotatingQr","Geofence"]}]}},
          "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
          "Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}}}
        """;

    [Fact]
    public void RF_VER_008_CA1_the_rule_in_force_less_the_photo_is_the_alternative()
    {
        PhotoAlternative.Check(Rule(Plant), Rule(PlantWithoutPhoto)).ShouldBeNull();
        PhotoAlternative.AsksForPhoto(Rule(Plant)).ShouldBeTrue();
        PhotoAlternative.AsksForPhoto(Rule(PlantWithoutPhoto)).ShouldBeFalse();
    }

    [Fact]
    public void RF_VER_008_CA1_the_alternative_may_ask_for_another_method_in_place_of_the_photo()
    {
        // "QR rotativo … según la política del centro o grupo": the QR alone on site, and the QR of the kiosk in the field in place of the photo.
        var stricter = Rule("""
            {"byWorkMode":{
              "OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["RotatingQr"]}]}},
              "Remote":{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["WebIp"]}]}},
              "Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]},{"anyOf":["RotatingQr","Geofence"]}]}}}}
            """);

        PhotoAlternative.Check(Rule(Plant), stricter).ShouldBeNull();
    }

    [Fact]
    public void RF_VER_008_CA1_a_rule_that_still_asks_for_the_photo_in_some_mode_or_type_of_punch_is_not_the_alternative()
    {
        // The photo only at the clock-in in the field, as a variant of its own.
        var field = """{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]},"ClockIn":{"allOf":[{"anyOf":["FreeLocation","SelfieEvidence"]}]}}""";
        var photoAtClockIn = Rule(Mode(App, OnSiteWithoutPhoto), RemoteDefault, field);

        PhotoAlternative.Check(Rule(Plant), photoAtClockIn).ShouldBe(new PhotoAlternativeRefusal(PhotoAlternativeReason.AsksForPhoto, RuleWorkMode.Field, RulePunchType.ClockIn));
        PhotoAlternative.Check(Rule(Plant), Rule(Plant))!.Reason.ShouldBe(PhotoAlternativeReason.AsksForPhoto);
    }

    [Theory]
    [InlineData("""["App","Kiosk"]""")]
    [InlineData("""["Web"]""")]
    public void An_alternative_never_offers_a_channel_the_rule_in_force_does_not(string channels)
    {
        var wider = Rule(Mode(channels, OnSiteWithoutPhoto), RemoteDefault, FieldDefault);

        PhotoAlternative.Check(Rule(Plant), wider).ShouldBe(new PhotoAlternativeRefusal(PhotoAlternativeReason.WidensChannels, RuleWorkMode.OnSite, null));
    }

    [Fact]
    public void An_alternative_may_offer_fewer_channels()
    {
        var narrower = Rule(Mode(App, OnSiteWithoutPhoto), Mode("""["Web"]""", Nothing), FieldDefault);

        PhotoAlternative.Check(Rule(Plant), narrower).ShouldBeNull();
    }

    [Theory]
    // The zone is gone from the group "QR o zona" on site: a punch with only the QR passes both rules, so the alternative is narrower and keeps the group.
    [InlineData("""{"allOf":[{"anyOf":["RotatingQr"]}]}""", true)]
    // Nothing on site: the group "QR o zona" is dropped.
    [InlineData("""{"allOf":[]}""", false)]
    // The free location in place of the zone: a punch away from the work site would pass.
    [InlineData("""{"allOf":[{"anyOf":["RotatingQr","FreeLocation"]}]}""", false)]
    // The browser network in place of the QR or the zone.
    [InlineData("""{"allOf":[{"anyOf":["WebIp"]}]}""", false)]
    public void An_alternative_keeps_every_method_the_rule_in_force_asks_for_besides_the_photo(string onSite, bool keeps)
    {
        var alternative = Rule(Mode(App, onSite), RemoteDefault, FieldDefault);

        var refusal = PhotoAlternative.Check(Rule(Plant), alternative);

        if (keeps)
        {
            refusal.ShouldBeNull();
        }
        else
        {
            refusal.ShouldBe(new PhotoAlternativeRefusal(PhotoAlternativeReason.DropsMethods, RuleWorkMode.OnSite, RulePunchType.ClockIn));
        }
    }

    [Fact]
    public void A_variant_by_type_of_punch_of_the_rule_in_force_is_kept_too()
    {
        // The plant asks for the free location at every punch in the field; an alternative that asks nothing at the clock-out drops it there.
        var field = """{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]},"ClockOut":{"allOf":[]}}""";
        var nothingAtClockOut = Rule(Mode(App, OnSiteWithoutPhoto), RemoteDefault, field);

        PhotoAlternative.Check(Rule(Plant), nothingAtClockOut)
            .ShouldBe(new PhotoAlternativeRefusal(PhotoAlternativeReason.DropsMethods, RuleWorkMode.Field, RulePunchType.ClockOut));
    }

    [Fact]
    public void The_photo_comes_out_of_each_group_and_a_group_of_the_photo_alone_is_gone()
    {
        var requirement = new MethodRequirement(
        [
            [VerificationMethod.RotatingQr, VerificationMethod.SelfieEvidence],
            [VerificationMethod.SelfieEvidence],
            [VerificationMethod.FaceVerification],
            [VerificationMethod.Geofence],
        ]);

        var without = PhotoAlternative.WithoutPhoto(requirement);

        without.Count.ShouldBe(2);
        without[0].ShouldBe([VerificationMethod.RotatingQr], ignoreOrder: true);
        without[1].ShouldBe([VerificationMethod.Geofence], ignoreOrder: true);
    }

    [Fact]
    public void The_face_verification_counts_as_the_photo()
    {
        PhotoAlternative.PhotoMethods.ShouldBe([VerificationMethod.SelfieEvidence, VerificationMethod.FaceVerification], ignoreOrder: true);
    }

    [Fact]
    public void The_default_rule_of_the_platform_asks_for_no_photo_and_is_its_own_alternative()
    {
        PhotoAlternative.AsksForPhoto(DefaultVerificationRule.Definition).ShouldBeFalse();
        PhotoAlternative.Check(DefaultVerificationRule.Definition, DefaultVerificationRule.Definition).ShouldBeNull();
    }

    [Theory]
    [InlineData("AsksForPhoto", "pide la foto de evidencia (en campo)")]
    [InlineData("WidensChannels", "permite un canal que la regla vigente del trabajador no permite (en campo)")]
    [InlineData("DropsMethods", "deja de pedir un método que la regla vigente del trabajador pide además de la foto (en campo, ClockIn)")]
    public void The_refusal_says_why_in_words(string reason, string message)
    {
        var refusal = new PhotoAlternativeRefusal(Enum.Parse<PhotoAlternativeReason>(reason), RuleWorkMode.Field, RulePunchType.ClockIn);

        PhotoAlternativeAssignment.Message(refusal).ShouldBe(message);
    }

    [Theory]
    [InlineData("Verification", "rule_id", "Employee", true)]
    [InlineData("Verification", "rule_id", "WorkSite", false)]
    [InlineData("Verification", "rule_id", "PolicyGroup", false)]
    [InlineData("Verification", "margin_m", "Employee", false)]
    [InlineData("Attendance", "grace_in_minutes", "Employee", false)]
    [InlineData("Verification", "rule_id", null, false)]
    public void Only_the_rule_of_one_worker_may_go_without_a_reason(string policy, string key, string? scopeType, bool fits)
    {
        PhotoAlternativeAssignment.Fits(policy, key, scopeType).ShouldBe(fits);
    }

    private const string App = """["App"]""";
    private const string Nothing = """{"allOf":[]}""";
    private const string OnSiteWithoutPhoto = """{"allOf":[{"anyOf":["RotatingQr","Geofence"]}]}""";
    private const string RemoteDefault = """{"allowedChannels":["Web","App"],"default":{"allOf":[]}}""";
    private const string FieldDefault = """{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}""";

    /// <summary>A mode with its channels and its requirement by default.</summary>
    private static string Mode(string channels, string requirement) => $$$"""{"allowedChannels":{{{channels}}},"default":{{{requirement}}}}""";

    /// <summary>A rule from its three modes.</summary>
    private static VerificationRuleDefinition Rule(string onSite, string remote, string field) =>
        Rule($$$"""{"byWorkMode":{"OnSite":{{{onSite}}},"Remote":{{{remote}}},"Field":{{{field}}}}}""");

    private static VerificationRuleDefinition Rule(string json)
    {
        var reading = VerificationRuleJson.Parse(json);
        reading.Errors.ShouldBeEmpty();
        return reading.Definition.ShouldNotBeNull();
    }
}
