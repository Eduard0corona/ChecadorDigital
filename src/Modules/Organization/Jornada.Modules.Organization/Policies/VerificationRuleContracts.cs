using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jornada.Modules.Organization.Policies;

/// <summary>A rule of verification as the administrator writes it (RF-VER-010, RN-141).</summary>
/// <param name="Name">A name unique in the tenant, 1 to 100 characters.</param>
/// <param name="Expression">
/// The rule (06 ENT-VerificationRule <c>ExpressionJson</c>): for each work mode of the day (<c>OnSite</c>, <c>Remote</c>, <c>Field</c>), its
/// <c>allowedChannels</c>, its <c>default</c> requirement and, optionally, one for a type of punch (<c>ClockIn</c>, <c>ClockOut</c>, <c>BreakStart</c>,
/// <c>BreakEnd</c>). A requirement is <c>{"allOf":[{"anyOf":["RotatingQr","Geofence"]},{"anyOf":["SelfieEvidence"]}]}</c>: every group, and one method of
/// each.
/// </param>
/// <param name="FailureAction">
/// <c>Flag</c>, also when absent: a punch whose verification fails is recorded under review (D18). No action rejects it (RF-VER-011 CA4).
/// </param>
internal sealed record VerificationRuleDraft(string? Name, JsonElement? Expression, string? FailureAction = null);

/// <summary>A rule of verification of the tenant.</summary>
/// <param name="Id">Its id, the value of <c>Verification.rule_id</c> that assigns it.</param>
/// <param name="Name">Its name.</param>
/// <param name="Version">1 when created, one more with each change saved.</param>
/// <param name="Expression">The rule, written in a fixed order (the modes, then their channels, their default and their types of punch).</param>
/// <param name="FailureAction"><c>Flag</c>.</param>
/// <param name="Status"><c>Active</c>.</param>
/// <param name="Etag">Its version, for If-Match.</param>
/// <param name="Warnings">
/// Only in the answer of a <c>POST</c> or a <c>PUT</c>: the work sites where the rule, as saved, asks for the location in the zone without an active
/// geofence (RF-ADM-003 CA2). Empty when there are none; absent from the reads.
/// </param>
internal sealed record VerificationRuleView(
    Guid Id,
    string Name,
    int Version,
    JsonElement Expression,
    string FailureAction,
    string Status,
    string Etag,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<RuleWarningView>? Warnings = null);

/// <summary>
/// A warning of a rule of verification saved, or assigned to a level, that does not stop the save (RF-ADM-003 CA2, 09 UX-096): a work site it reaches
/// without an active geofence while it asks for the location in the zone.
/// </summary>
/// <param name="Code"><c>WorkSiteWithoutGeofence</c>.</param>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="WorkSiteName">Its name.</param>
/// <param name="Message">What happens to its punches, in Spanish.</param>
internal sealed record RuleWarningView(string Code, Guid WorkSiteId, string WorkSiteName, string Message);

/// <summary>A page of the rules of verification, by name (07 §1.5).</summary>
/// <param name="Items">The rules.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record VerificationRulePage(IReadOnlyList<VerificationRuleView> Items, string? NextCursor);
