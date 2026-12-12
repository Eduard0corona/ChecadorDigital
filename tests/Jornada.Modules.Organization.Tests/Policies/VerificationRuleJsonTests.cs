using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Verification;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>
/// The text of a rule of verification (06 ENT-VerificationRule <c>ExpressionJson</c>): its variants by mode and by type of punch (RN-141), its channels,
/// and what is refused (phase 2, unknown or repeated fields).
/// </summary>
public sealed class VerificationRuleJsonTests
{
    /// <summary>A work site that punches only at its kiosk with a selfie (RF-VER-010 CA1) and whose hybrid workers use the browser on remote days (CA2).</summary>
    private const string KioskPlant = """
        {"byWorkMode":{
          "OnSite":{"allowedChannels":["Kiosk"],"default":{"allOf":[{"anyOf":["SelfieEvidence"]}]}},
          "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
          "Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]},
                   "ClockIn":{"allOf":[{"anyOf":["FreeLocation"]},{"anyOf":["SelfieEvidence"]}]}}}}
        """;

    [Fact]
    public void A_rule_is_read_with_its_variants_by_mode_and_by_type_of_punch()
    {
        var reading = VerificationRuleJson.Parse(KioskPlant);

        reading.Errors.ShouldBeEmpty();
        var rule = reading.Definition.ShouldNotBeNull();
        rule.Allows(RuleWorkMode.OnSite, PunchChannel.Web).ShouldBeFalse();
        rule.Allows(RuleWorkMode.OnSite, PunchChannel.Kiosk).ShouldBeTrue();
        rule.Allows(RuleWorkMode.Remote, PunchChannel.Web).ShouldBeTrue();
        rule.For(RuleWorkMode.Remote, RulePunchType.ClockIn).AllOf.ShouldBeEmpty();
        rule.For(RuleWorkMode.Field, RulePunchType.ClockIn).Methods.ShouldBe([VerificationMethod.FreeLocation, VerificationMethod.SelfieEvidence], ignoreOrder: true);
        rule.For(RuleWorkMode.Field, RulePunchType.ClockOut).Methods.ShouldBe([VerificationMethod.FreeLocation]);
        rule.For(RuleWorkMode.Field).Location().ShouldBe(LocationRequirement.Free);
    }

    [Fact]
    public void Writing_and_reading_a_rule_gives_the_same_rule_and_the_same_text()
    {
        var rule = VerificationRuleJson.Parse(KioskPlant).Definition.ShouldNotBeNull();
        var text = VerificationRuleJson.Write(rule);

        text.ShouldStartWith("""{"byWorkMode":{"OnSite":{"allowedChannels":["Kiosk"],"default":{"allOf":[{"anyOf":["SelfieEvidence"]}]}}""");
        var again = VerificationRuleJson.Parse(text).Definition.ShouldNotBeNull();
        VerificationRuleJson.Write(again).ShouldBe(text);
        const string Expected = """
            {"byWorkMode":{"OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["RotatingQr","Geofence"]}]}},"Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},"Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}}}
            """;
        VerificationRuleJson.Write(DefaultVerificationRule.Definition).ShouldBe(Expected);
    }

    [Fact]
    public void Every_mode_is_required_and_hybrid_is_not_a_mode_of_the_day()
    {
        var reading = VerificationRuleJson.Parse("""
            {"byWorkMode":{"OnSite":{"allowedChannels":["App"],"default":{"allOf":[]}},"Hybrid":{"allowedChannels":["App"],"default":{"allOf":[]}}}}
            """);

        reading.Definition.ShouldBeNull();
        Paths(reading).ShouldBe(["byWorkMode.Field", "byWorkMode.Hybrid", "byWorkMode.Remote"]);
        reading.Errors.Single(error => error.Path == "byWorkMode.Hybrid").Message.ShouldContain("tipo de su día");
    }

    [Fact]
    public void Phase_2_is_refused_with_its_reason()
    {
        // PRV-037 and D11: no biometrics in the MVP; 06 ENT-Punch: the punch assisted by a supervisor is phase 2.
        var reading = VerificationRuleJson.Parse(Replace("""["SelfieEvidence"]""", """["FaceVerification"]""").Replace("""["Kiosk"]""", """["Kiosk","SupervisorAssisted"]""", StringComparison.Ordinal));

        reading.Definition.ShouldBeNull();
        reading.Errors.ShouldContain(error => error.Path == "byWorkMode.OnSite.default.allOf[0].anyOf[0]" && error.Message.Contains("fase 2", StringComparison.Ordinal));
        reading.Errors.ShouldContain(error => error.Path == "byWorkMode.OnSite.allowedChannels[1]" && error.Message.Contains("fase 2", StringComparison.Ordinal));
    }

    [Fact]
    public void A_mode_without_channels_and_a_group_without_methods_are_refused()
    {
        var reading = VerificationRuleJson.Parse(Replace("""["Kiosk"]""", "[]")
            .Replace("\"default\":{\"allOf\":[{\"anyOf\":[\"SelfieEvidence\"]}]}", "\"default\":{\"allOf\":[{\"anyOf\":[]}]}", StringComparison.Ordinal));

        Paths(reading).ShouldBe(["byWorkMode.OnSite.allowedChannels", "byWorkMode.OnSite.default.allOf[0].anyOf"]);
    }

    [Fact]
    public void Repeated_channels_methods_and_fields_and_unknown_names_are_refused()
    {
        var reading = VerificationRuleJson.Parse("""
            {"byWorkMode":{
              "OnSite":{"allowedChannels":["App","App","Phone"],"default":{"allOf":[{"anyOf":["Geofence","Geofence","Nfc"]}]},"Lunch":{"allOf":[]}},
              "Remote":{"allowedChannels":["Web"],"default":{"allOf":[]},"default":{"allOf":[]}},
              "Field":{"allowedChannels":["App"],"default":{"allOf":[],"block":true}}},
             "failureAction":"Block"}
            """);

        Paths(reading).ShouldBe(
        [
            "byWorkMode.Field.default.block",
            "byWorkMode.OnSite.Lunch",
            "byWorkMode.OnSite.allowedChannels[1]",
            "byWorkMode.OnSite.allowedChannels[2]",
            "byWorkMode.OnSite.default.allOf[0].anyOf[1]",
            "byWorkMode.OnSite.default.allOf[0].anyOf[2]",
            "byWorkMode.Remote.default",
            "failureAction",
        ]);
    }

    [Fact]
    public void Text_that_is_not_a_rule_is_refused()
    {
        Paths(VerificationRuleJson.Parse("{")).ShouldBe([string.Empty]);
        Paths(VerificationRuleJson.Parse("[]")).ShouldBe([string.Empty]);
        Paths(VerificationRuleJson.Parse("{}")).ShouldBe(["byWorkMode"]);
        Paths(VerificationRuleJson.Parse("""{"byWorkMode":{"OnSite":1,"Remote":{"default":{"allOf":{}}},"Field":{"allowedChannels":"App","default":{}}}}""")).ShouldBe(
        [
            "byWorkMode.Field.allowedChannels",
            "byWorkMode.Field.default.allOf",
            "byWorkMode.OnSite",
            "byWorkMode.Remote.allowedChannels",
            "byWorkMode.Remote.default.allOf",
        ]);
    }

    [Fact]
    public void A_requirement_has_at_most_five_groups()
    {
        var six = string.Join(',', Enumerable.Repeat("""{"anyOf":["Geofence"]}""", 6));

        Paths(VerificationRuleJson.Parse(Replace("""[{"anyOf":["SelfieEvidence"]}]""", $"[{six}]"))).ShouldBe(["byWorkMode.OnSite.default.allOf"]);
    }

    private static string Replace(string from, string to) => KioskPlant.Replace(from, to, StringComparison.Ordinal);

    private static List<string> Paths(VerificationRuleReading reading) =>
        [.. reading.Errors.Select(static error => error.Path).Order(StringComparer.Ordinal)];
}

internal static class ModeRequirementTestExtensions
{
    /// <summary>The location the default of a mode asks for.</summary>
    public static LocationRequirement Location(this ModeRequirement mode) => mode.Default.Location;
}
