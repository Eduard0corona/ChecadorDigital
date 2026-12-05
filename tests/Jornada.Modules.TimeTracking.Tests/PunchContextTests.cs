using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Punches;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The methods of the rule of the day by type of punch that <c>GET /me/punch-context</c> gives (07 "regla de verificación efectiva por tipo", RN-141;
/// BLK-F1-007 part 7e-2): the web offers no button for a type it cannot verify (09 §3.2).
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
}
