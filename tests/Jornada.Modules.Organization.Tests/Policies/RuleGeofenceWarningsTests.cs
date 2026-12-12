using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Verification;
using Jornada.Modules.Organization.Policies;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>
/// Which rules of verification warn about a work site without a geofence (BLK-F1-010 part 10b-3, RF-ADM-003 CA2): those that name <c>Geofence</c> in some
/// mode, by default or for a type of punch, alone or as one way of a group; never the free location.
/// </summary>
public sealed class RuleGeofenceWarningsTests
{
    [Theory]
    [InlineData("""{"allOf":[{"anyOf":["Geofence"]}]}""", "", true)]
    [InlineData("""{"allOf":[{"anyOf":["RotatingQr","Geofence"]},{"anyOf":["SelfieEvidence"]}]}""", "", true)]
    [InlineData("""{"allOf":[]}""", """
        "ClockIn":{"allOf":[{"anyOf":["Geofence"]}]}
        """, true)]
    [InlineData("""{"allOf":[{"anyOf":["FreeLocation"]}]}""", """
        "ClockOut":{"allOf":[{"anyOf":["FreeLocation"]},{"anyOf":["SelfieEvidence"]}]}
        """, false)]
    [InlineData("""{"allOf":[{"anyOf":["RotatingQr","WebIp"]}]}""", "", false)]
    [InlineData("""{"allOf":[]}""", "", false)]
    public void RF_ADM_003_CA2_a_rule_asks_for_a_geofence_when_some_mode_names_it(string fieldDefault, string fieldVariants, bool asks)
    {
        var rule = Rule(fieldDefault, fieldVariants);

        RuleGeofenceWarnings.AsksForGeofence(rule).ShouldBe(asks);
    }

    [Theory]
    [InlineData("OnSite", false)]
    [InlineData("Remote", false)]
    [InlineData("Field", false)]
    [InlineData("OnSite", true)]
    [InlineData("Remote", true)]
    [InlineData("Field", true)]
    public void RF_ADM_003_CA2_the_geofence_of_any_mode_counts_on_site_remote_or_in_the_field(string mode, bool forATypeOfPunch)
    {
        // The geofence only in that mode, by default or only for the clock-out; the other two modes ask nothing.
        var asks = forATypeOfPunch
            ? """{"allowedChannels":["App"],"default":{"allOf":[]},"ClockOut":{"allOf":[{"anyOf":["Geofence"]}]}}"""
            : """{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["Geofence"]}]}}""";
        const string nothing = """{"allowedChannels":["App"],"default":{"allOf":[]}}""";
        string Of(string each) => each == mode ? asks : nothing;
        var reading = VerificationRuleJson.Parse($$$"""
            {"byWorkMode":{"OnSite":{{{Of("OnSite")}}},"Remote":{{{Of("Remote")}}},"Field":{{{Of("Field")}}}}}
            """);
        reading.Errors.ShouldBeEmpty();

        RuleGeofenceWarnings.AsksForGeofence(reading.Definition.ShouldNotBeNull()).ShouldBeTrue();
    }

    [Fact]
    public void The_message_names_the_work_site_and_says_its_punches_go_to_review()
    {
        var message = RuleGeofenceWarnings.Message("Planta Norte");

        message.ShouldContain("«Planta Norte»");
        message.ShouldContain("geocerca activa");
        message.ShouldContain("en revisión");
    }

    /// <summary>
    /// A rule that asks nothing on site nor remote, and in the field what <paramref name="fieldDefault"/> says and its variants by type of punch, written as
    /// the members of the mode (empty for none).
    /// </summary>
    private static VerificationRuleDefinition Rule(string fieldDefault, string fieldVariants)
    {
        var variants = fieldVariants.Trim();
        var field = variants.Length == 0
            ? $$$"""{"allowedChannels":["App"],"default":{{{fieldDefault}}}}"""
            : $$$"""{"allowedChannels":["App"],"default":{{{fieldDefault}}},{{{variants}}}}""";
        var reading = VerificationRuleJson.Parse($$$"""
            {"byWorkMode":{
              "OnSite":{"allowedChannels":["Kiosk"],"default":{"allOf":[]}},
              "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
              "Field":{{{field}}}}}
            """);
        reading.Errors.ShouldBeEmpty();
        return reading.Definition.ShouldNotBeNull();
    }
}
