using System.Collections.Frozen;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Verification;
using Jornada.Modules.Organization.Policies;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>
/// The method alternative to the photo (D27, RF-VER-008, BLK-F1-023 part 23f; recommendation to question 15): exactly the rule in force for the worker
/// less the photo. In each mode, the same channels; for each type of punch, the same groups of methods once the photo and the face are out of them; no
/// method, group or channel more or fewer. A rule in force without the photo has nothing to replace.
/// </summary>
public sealed class PhotoAlternativeTests
{
    /// <summary>A plant with the QR or the zone and the photo on site from the app, the browser or the app without a method on remote days, and the field with the photo at the clock-in.</summary>
    private const string Plant = """
        {"byWorkMode":{
          "OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["RotatingQr","Geofence"]},{"anyOf":["SelfieEvidence"]}]}},
          "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
          "Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]},
                   "ClockIn":{"allOf":[{"anyOf":["FreeLocation"]},{"anyOf":["SelfieEvidence"]}]}}}}
        """;

    /// <summary>The plant less the photo: its only alternative.</summary>
    private const string PlantWithoutPhoto = """
        {"byWorkMode":{
          "OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["RotatingQr","Geofence"]}]}},
          "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
          "Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}}}
        """;

    /// <summary>A rule with the photo in every mode, on two channels each: the QR or the zone and the photo; the network or the photo; the location and the photo.</summary>
    private const string Everywhere = """
        {"byWorkMode":{
          "OnSite":{"allowedChannels":["App","Kiosk"],"default":{"allOf":[{"anyOf":["RotatingQr","Geofence"]},{"anyOf":["SelfieEvidence"]}]}},
          "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[{"anyOf":["WebIp","SelfieEvidence"]}]}},
          "Field":{"allowedChannels":["App","Kiosk"],"default":{"allOf":[{"anyOf":["FreeLocation"]},{"anyOf":["SelfieEvidence"]}]}}}}
        """;

    [Fact]
    public void RF_VER_008_CA1_the_rule_in_force_less_the_photo_is_the_alternative()
    {
        PhotoAlternative.Check(Rule(Plant), Rule(PlantWithoutPhoto)).ShouldBeNull();
        PhotoAlternative.AsksForPhoto(Rule(Plant)).ShouldBeTrue();
        PhotoAlternative.AsksForPhoto(Rule(PlantWithoutPhoto)).ShouldBeFalse();
    }

    [Fact]
    public void RF_VER_008_CA1_every_mode_and_type_of_punch_comes_out_without_the_photo()
    {
        // "QR o zona" on site; "red o foto" is the network alone on remote days; the location in the field.
        PhotoAlternative.Check(Rule(Everywhere), Alternative()).ShouldBeNull();
    }

    [Fact]
    public void RF_VER_008_CA1_the_order_of_the_groups_and_of_their_methods_says_nothing()
    {
        var reordered = Rule("""
            {"byWorkMode":{
              "Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}},
              "OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["Geofence","RotatingQr"]}]}},
              "Remote":{"allowedChannels":["App","Web"],"default":{"allOf":[]}}}}
            """);

        PhotoAlternative.Check(Rule(Plant), reordered).ShouldBeNull();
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
    [InlineData("OnSite")]
    [InlineData("Remote")]
    [InlineData("Field")]
    public void An_alternative_never_adds_a_channel_in_any_mode(string mode)
    {
        var alternative = Alternative(mode, channels: """["App","Kiosk","Web"]""");

        PhotoAlternative.Check(Rule(Everywhere), alternative).ShouldBe(new PhotoAlternativeRefusal(PhotoAlternativeReason.ChangesChannels, Enum.Parse<RuleWorkMode>(mode), null));
    }

    [Theory]
    [InlineData("OnSite", """["App"]""")]
    [InlineData("OnSite", """["Kiosk"]""")]
    [InlineData("Remote", """["Web"]""")]
    [InlineData("Remote", """["App"]""")]
    [InlineData("Field", """["Kiosk"]""")]
    public void An_alternative_never_drops_a_channel_in_any_mode(string mode, string channels)
    {
        // Fewer channels is not "without penalty": a channel the worker used to punch from would have no button (question 15).
        var alternative = Alternative(mode, channels: channels);

        PhotoAlternative.Check(Rule(Everywhere), alternative).ShouldBe(new PhotoAlternativeRefusal(PhotoAlternativeReason.ChangesChannels, Enum.Parse<RuleWorkMode>(mode), null));
    }

    [Fact]
    public void An_alternative_never_drops_the_only_channel_of_a_mode()
    {
        // The reader of the rules refuses a mode without channels; the check refuses it on its own too.
        var plant = Rule(PlantWithoutPhoto);
        var noChannel = plant with { OnSite = plant.OnSite with { Channels = [] } };

        PhotoAlternative.Check(Rule(Plant), noChannel).ShouldBe(new PhotoAlternativeRefusal(PhotoAlternativeReason.ChangesChannels, RuleWorkMode.OnSite, null));
    }

    [Theory]
    // The zone alone in place of "QR o zona": a way fewer, the QR of the kiosk no longer passes.
    [InlineData("OnSite", """{"allOf":[{"anyOf":["Geofence"]}]}""")]
    // The zone besides "QR o zona": a geofence the worker was not asked for (question 15: "exige geocerca adicional donde antes no").
    [InlineData("OnSite", """{"allOf":[{"anyOf":["RotatingQr","Geofence"]},{"anyOf":["Geofence"]}]}""")]
    // A method more in the group: the free location would pass away from the work site.
    [InlineData("OnSite", """{"allOf":[{"anyOf":["RotatingQr","Geofence","FreeLocation"]}]}""")]
    // Nothing on site: the group is dropped.
    [InlineData("OnSite", """{"allOf":[]}""")]
    // The location besides the network on remote days: a group more, and a capture of the location the worker never had.
    [InlineData("Remote", """{"allOf":[{"anyOf":["WebIp"]},{"anyOf":["FreeLocation"]}]}""")]
    // The GPS dropped in the field.
    [InlineData("Field", """{"allOf":[]}""")]
    // The geofence in place of the free location in the field.
    [InlineData("Field", """{"allOf":[{"anyOf":["Geofence"]}]}""")]
    public void An_alternative_asks_for_the_same_groups_of_methods_no_more_and_no_fewer(string mode, string requirement)
    {
        var alternative = Alternative(mode, requirement: requirement);

        PhotoAlternative.Check(Rule(Everywhere), alternative)
            .ShouldBe(new PhotoAlternativeRefusal(PhotoAlternativeReason.ChangesMethods, Enum.Parse<RuleWorkMode>(mode), RulePunchType.ClockIn));
    }

    [Theory]
    [InlineData("ClockIn")]
    [InlineData("ClockOut")]
    [InlineData("BreakStart")]
    [InlineData("BreakEnd")]
    public void A_variant_by_type_of_punch_is_compared_for_every_type(string type)
    {
        // The alternative asks for the zone besides the location at one type of punch in the field only: a method more there.
        var field = $$$"""{"allowedChannels":["App","Kiosk"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]},"{{{type}}}":{"allOf":[{"anyOf":["FreeLocation"]},{"anyOf":["Geofence"]}]}}""";
        var alternative = Rule(Mode("""["App","Kiosk"]""", OnSiteWithoutPhoto), Mode("""["Web","App"]""", """{"allOf":[{"anyOf":["WebIp"]}]}"""), field);

        PhotoAlternative.Check(Rule(Everywhere), alternative)
            .ShouldBe(new PhotoAlternativeRefusal(PhotoAlternativeReason.ChangesMethods, RuleWorkMode.Field, Enum.Parse<RulePunchType>(type)));
    }

    [Fact]
    public void A_variant_by_type_of_punch_of_the_rule_in_force_is_kept_too()
    {
        // The plant asks for the free location at every punch in the field; an alternative that asks nothing at the clock-out drops it there.
        var field = """{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]},"ClockOut":{"allOf":[]}}""";
        var nothingAtClockOut = Rule(Mode(App, OnSiteWithoutPhoto), RemoteDefault, field);

        PhotoAlternative.Check(Rule(Plant), nothingAtClockOut)
            .ShouldBe(new PhotoAlternativeRefusal(PhotoAlternativeReason.ChangesMethods, RuleWorkMode.Field, RulePunchType.ClockOut));
    }

    [Fact]
    public void A_rule_in_force_without_the_photo_has_nothing_to_replace()
    {
        var refusal = new PhotoAlternativeRefusal(PhotoAlternativeReason.NoPhotoToReplace, null, null);

        PhotoAlternative.AsksForPhoto(DefaultVerificationRule.Definition).ShouldBeFalse();
        PhotoAlternative.Check(DefaultVerificationRule.Definition, DefaultVerificationRule.Definition).ShouldBe(refusal);
        PhotoAlternative.Check(Rule(PlantWithoutPhoto), Rule(PlantWithoutPhoto)).ShouldBe(refusal);

        // Whatever the rule offered: nothing is replaced, so nothing is assigned as the alternative.
        PhotoAlternative.Check(Rule(PlantWithoutPhoto), Rule(Plant)).ShouldBe(refusal);
    }

    [Fact]
    public void The_face_verification_counts_as_the_photo()
    {
        PhotoAlternative.PhotoMethods.ShouldBe([VerificationMethod.SelfieEvidence, VerificationMethod.FaceVerification], ignoreOrder: true);

        // Phase 2: a rule in force with the face on site has something to replace; the alternative takes the face out, and one that keeps it is refused.
        var face = Definition([[VerificationMethod.RotatingQr], [VerificationMethod.FaceVerification]]);
        var withoutFace = Definition([[VerificationMethod.RotatingQr]]);
        PhotoAlternative.AsksForPhoto(face).ShouldBeTrue();
        PhotoAlternative.Check(face, withoutFace).ShouldBeNull();
        PhotoAlternative.Check(face, face)!.Reason.ShouldBe(PhotoAlternativeReason.AsksForPhoto);
        PhotoAlternative.Check(withoutFace, withoutFace)!.Reason.ShouldBe(PhotoAlternativeReason.NoPhotoToReplace);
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

    [Theory]
    [InlineData("NoPhotoToReplace", null, null, "no hay nada que reemplazar")]
    [InlineData("AsksForPhoto", "Field", "ClockIn", "pide la foto de evidencia (en campo, entrada)")]
    [InlineData("ChangesChannels", "OnSite", null, "no permite exactamente los mismos canales que la regla vigente del trabajador (presencial)")]
    [InlineData("ChangesMethods", "Remote", "BreakEnd", "no pide exactamente los mismos métodos que la regla vigente del trabajador sin la foto (teletrabajo, fin de pausa)")]
    public void The_refusal_says_why_in_words_and_never_asks_the_worker_for_anything(string reason, string? mode, string? type, string message)
    {
        var refusal = new PhotoAlternativeRefusal(
            Enum.Parse<PhotoAlternativeReason>(reason), mode is null ? null : Enum.Parse<RuleWorkMode>(mode), type is null ? null : Enum.Parse<RulePunchType>(type));

        var words = PhotoAlternativeAssignment.Message(refusal);

        words.ShouldContain(message);
        if (refusal.Reason != PhotoAlternativeReason.NoPhotoToReplace)
        {
            // The configuration is for whoever administers to correct: a rule equal to the one in force without the photo.
            words.ShouldContain("quien administra la organización debe crear una igual a la vigente pero sin la foto; el trabajador no tiene que hacer nada");
        }
    }

    [Theory]
    [InlineData("Verification", "rule_id", "Employee", true)]
    [InlineData("Verification", "rule_id", "WorkSite", false)]
    [InlineData("Verification", "rule_id", "PolicyGroup", false)]
    [InlineData("Verification", "margin_m", "Employee", false)]
    [InlineData("Attendance", "grace_in_minutes", "Employee", false)]
    [InlineData("Verification", "rule_id", null, false)]
    public void Only_the_rule_of_one_worker_may_be_the_alternative(string policy, string key, string? scopeType, bool fits)
    {
        PhotoAlternativeAssignment.Fits(policy, key, scopeType).ShouldBe(fits);
    }

    /// <summary>
    /// A reason of the configuration that the database (CI_AS, without the spaces at the end) would read as the marker of the alternative is the marker:
    /// in other case or width it would let an administrator forge the preference of a worker. Another accent, or another text, is not.
    /// </summary>
    [Theory]
    [InlineData("Método alternativo a la foto de evidencia (D27): se asigna sin motivo.", true)]
    [InlineData("método alternativo a la foto de evidencia (d27): se asigna sin motivo.", true)]
    [InlineData("MÉTODO ALTERNATIVO A LA FOTO DE EVIDENCIA (D27): SE ASIGNA SIN MOTIVO.", true)]
    [InlineData("Método alternativo a la foto de evidencia (Ｄ２７): se asigna sin motivo.", true)]
    [InlineData("Método alternativo a la foto de evidencia (D27): se asigna sin motivo.  ", true)]
    [InlineData("Metodo alternativo a la foto de evidencia (D27): se asigna sin motivo.", false)]
    [InlineData(" Método alternativo a la foto de evidencia (D27): se asigna sin motivo.", false)]
    [InlineData("Método alternativo a la foto de evidencia (D27).", false)]
    [InlineData(null, false)]
    public void A_reason_the_database_reads_as_the_marker_is_the_marker(string? reason, bool marker)
    {
        PhotoAlternativeAssignment.IsMarker(reason).ShouldBe(marker);
    }

    private const string App = """["App"]""";
    private const string OnSiteWithoutPhoto = """{"allOf":[{"anyOf":["RotatingQr","Geofence"]}]}""";
    private const string RemoteDefault = """{"allowedChannels":["Web","App"],"default":{"allOf":[]}}""";

    /// <summary><see cref="Everywhere"/> less the photo, with the channels or the requirement of <paramref name="mode"/> changed when given.</summary>
    private static VerificationRuleDefinition Alternative(string? mode = null, string? channels = null, string? requirement = null)
    {
        var modes = new Dictionary<string, (string Channels, string Requirement)>(StringComparer.Ordinal)
        {
            ["OnSite"] = ("""["App","Kiosk"]""", OnSiteWithoutPhoto),
            ["Remote"] = ("""["Web","App"]""", """{"allOf":[{"anyOf":["WebIp"]}]}"""),
            ["Field"] = ("""["App","Kiosk"]""", """{"allOf":[{"anyOf":["FreeLocation"]}]}"""),
        };
        if (mode is not null)
        {
            var (oldChannels, oldRequirement) = modes[mode];
            modes[mode] = (channels ?? oldChannels, requirement ?? oldRequirement);
        }

        return Rule(
            Mode(modes["OnSite"].Channels, modes["OnSite"].Requirement),
            Mode(modes["Remote"].Channels, modes["Remote"].Requirement),
            Mode(modes["Field"].Channels, modes["Field"].Requirement));
    }

    /// <summary>A rule of the app on site with <paramref name="onSite"/>, nothing remote and the location in the field, written as the domain holds it.</summary>
    private static VerificationRuleDefinition Definition(VerificationMethod[][] onSite) => new(
        new ModeRequirement([PunchChannel.App], new MethodRequirement([.. onSite]), FrozenDictionary<RulePunchType, MethodRequirement>.Empty),
        new ModeRequirement([PunchChannel.Web], MethodRequirement.Nothing, FrozenDictionary<RulePunchType, MethodRequirement>.Empty),
        new ModeRequirement([PunchChannel.App], new MethodRequirement([[VerificationMethod.FreeLocation]]), FrozenDictionary<RulePunchType, MethodRequirement>.Empty));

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
