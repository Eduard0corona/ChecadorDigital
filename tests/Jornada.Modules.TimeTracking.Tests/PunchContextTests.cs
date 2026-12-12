using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Punches;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The methods of the rule of the day by type of punch that <c>GET /me/punch-context</c> gives (07 "regla de verificación efectiva por tipo", RN-141;
/// BLK-F1-007 part 7e-2): the web offers no button for a type it cannot verify (09 §3.2). And its location (05 §6.3, BLK-F1-010 part 10e): whether the
/// day asks for one, and the geofences in force as GeoJSON with their version.
/// </summary>
public sealed class PunchContextTests
{
    [Fact]
    public void The_methods_of_each_type_are_its_variant_or_the_default_as_groups_of_names_in_the_order_of_the_rule()
    {
        var rule = new ModeRequirement(
            [PunchChannel.App, PunchChannel.Web],
            new MethodRequirement([[VerificationMethod.WebIp]]),
            new Dictionary<RulePunchType, MethodRequirement>
            {
                [RulePunchType.ClockIn] = new([[VerificationMethod.RotatingQr, VerificationMethod.Geofence], [VerificationMethod.SelfieEvidence]]),
                [RulePunchType.BreakEnd] = MethodRequirement.Nothing,
            });

        var methods = PunchTypeMethods.Of(rule);

        methods.ClockIn.ShouldBe([["RotatingQr", "Geofence"], ["SelfieEvidence"]]);
        methods.ClockOut.ShouldBe([["WebIp"]], "a type without a variant takes the default");
        methods.BreakStart.ShouldBe([["WebIp"]]);
        methods.BreakEnd.ShouldBeEmpty("a variant that asks for nothing");
    }

    [Fact]
    public void PRV_016_the_location_is_asked_for_when_some_type_of_punch_reads_it_and_the_geofence_wins_over_a_free_reading()
    {
        static LocationRequirement Asked(MethodRequirement fallback, RulePunchType? type = null, MethodRequirement? variant = null) =>
            PunchLocationContext.Asked(new ModeRequirement(
                [PunchChannel.App],
                fallback,
                type is { } punchType ? new Dictionary<RulePunchType, MethodRequirement> { [punchType] = variant! } : new Dictionary<RulePunchType, MethodRequirement>()));

        Asked(new([[VerificationMethod.WebIp]])).ShouldBe(LocationRequirement.None, "no method reads it: the app does not ask for it");
        Asked(MethodRequirement.Nothing, RulePunchType.BreakEnd, new([[VerificationMethod.WebIp, VerificationMethod.FreeLocation]]))
            .ShouldBe(LocationRequirement.Free, "one type is enough, and a method of a group of OR still reads it");
        Asked(new([[VerificationMethod.FreeLocation]]), RulePunchType.ClockIn, new([[VerificationMethod.RotatingQr, VerificationMethod.Geofence]]))
            .ShouldBe(LocationRequirement.Geofence);
        Asked(new([[VerificationMethod.Geofence]]), RulePunchType.ClockIn, MethodRequirement.Nothing)
            .ShouldBe(LocationRequirement.Geofence, "the default still covers the other types");
    }

    [Fact]
    public void RF_VER_002_a_geofence_in_force_is_given_as_the_GeoJSON_of_geofences_with_its_version_and_its_period()
    {
        var circleId = Guid.Parse("0193a0b1-0000-7000-8000-00000000c1c1");
        var polygonId = Guid.Parse("0193a0b1-0000-7000-8000-00000000b0b0");
        var from = Instant.FromUtc(2027, 1, 15, 15, 2, 11) + Duration.FromMilliseconds(482);
        var circle = new GeofenceInForce(circleId, polygonId, "Edificio", "Circle", [-107.394012m, 24.809065m], 150, null, from, null);
        IReadOnlyList<IReadOnlyList<decimal>> ring = [[-107.395m, 24.808m], [-107.393m, 24.808m], [-107.393m, 24.81m], [-107.395m, 24.808m]];
        var polygon = new GeofenceInForce(polygonId, circleId, "Estacionamiento", "Polygon", null, null, ring, from, from + Duration.FromDays(1));

        Json(PunchGeofence.Of(circle)).ShouldBe(
            $$"""{"geofenceId":"{{circleId}}","versionId":"{{polygonId}}","name":"Edificio","shape":"Circle","center":{"type":"Point","coordinates":[-107.394012,24.809065]},"radiusM":150,"polygon":null,"validFrom":"2027-01-15T15:02:11.482Z","validTo":null}""");
        Json(PunchGeofence.Of(polygon)).ShouldBe(
            $$"""{"geofenceId":"{{polygonId}}","versionId":"{{circleId}}","name":"Estacionamiento","shape":"Polygon","center":null,"radiusM":null,"polygon":{"type":"Polygon","coordinates":[[[-107.395,24.808],[-107.393,24.808],[-107.393,24.81],[-107.395,24.808]]]},"validFrom":"2027-01-15T15:02:11.482Z","validTo":"2027-01-16T15:02:11.482Z"}""",
            "one ring, as the polygon of /geofences, and the end of the version when it is known");
    }

    private static string Json(PunchGeofence geofence) => JsonSerializer.Serialize(geofence, JsonSerializerOptions.Web);
}
