using System.Collections.Frozen;
using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.Organization.Domain.Verification;

/// <summary>
/// The rule of a worker for whom no level of the tenant sets <c>Verification.rule_id</c>: the verification by default of each mode (02 §4.1), the same for
/// every tenant, new or not (PRV-016, PRV-037).
/// <list type="bullet">
/// <item><b>OnSite:</b> from the app, the rotating QR of the kiosk <b>or</b> the geofence of the work site. The shared kiosk and the browser with its IP
/// ranges are alternatives of 02 §4.1, not defaults: a tenant that uses them says so in its rule.</item>
/// <item><b>Remote:</b> from the browser or the app, with no method and no location (PRV-016: "el método por defecto no captura coordenadas"; LFT 330-I).
/// The IP ranges and a geofence at the declared home are optional (02 §4.1, 08 §4.3) and need a rule of the tenant.</item>
/// <item><b>Field:</b> from the app, with the location recorded and not restricted (02 §4.1).</item>
/// <item>No mode asks for a photo, and none for biometrics (PRV-037; D11).</item>
/// </list>
/// </summary>
internal static class DefaultVerificationRule
{
    /// <summary>The rule.</summary>
    public static VerificationRuleDefinition Definition { get; } = new(
        OnSite: Mode([PunchChannel.App], [[VerificationMethod.RotatingQr, VerificationMethod.Geofence]]),
        Remote: Mode([PunchChannel.Web, PunchChannel.App], []),
        Field: Mode([PunchChannel.App], [[VerificationMethod.FreeLocation]]));

    private static ModeRequirement Mode(PunchChannel[] channels, VerificationMethod[][] groups) =>
        new(channels, new MethodRequirement([.. groups]), FrozenDictionary<RulePunchType, MethodRequirement>.Empty);
}
