using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jornada.Modules.Organization.Policies;

/// <summary>A new value of a key of a policy at one level, from a day (07 <c>PUT /policies/{policy}/{key}</c>, RN-220 to RN-222).</summary>
/// <param name="ScopeType"><c>Tenant</c>, <c>Employer</c>, <c>WorkSite</c>, <c>Team</c>, <c>PolicyGroup</c> or <c>Employee</c>.</param>
/// <param name="ScopeId">The employer, work site, team, group or worker; absent for <c>Tenant</c>.</param>
/// <param name="ValidFrom">The first day it applies, ISO (<c>yyyy-MM-dd</c>): after the first day of the value in force of the same level.</param>
/// <param name="Value">The value, of the kind of the key (a number, true or false, one of its values…); <c>null</c> where the key takes it.</param>
/// <param name="ChangeReason">
/// Why it changes, 1 to 400 characters: it stays in the history of the key. Required without <paramref name="Purpose"/>; never with
/// <c>PhotoAlternative</c>, which is assigned without a reason (D27, BLK-F1-023 part 23f).
/// </param>
/// <param name="AcceptLegalWarning">
/// True to save a value that needs the legal warning accepted (<c>Attendance.early_arrival_counts = false</c>, RN-071; RN-148); ignored for the others.
/// </param>
/// <param name="Purpose">
/// Absent for a value of the configuration (<c>Policy.Configure</c>, with its reason). <c>PhotoAlternative</c> is the explicit operation of the method
/// alternative to the photo (D27, RF-VER-008 CA1): <c>Verification.rule_id</c> of one worker, by whoever holds <c>Policy.Manage</c> over them, without a
/// reason (<see cref="PhotoAlternativeAssignment"/>). The absence of the reason never stands for it.
/// </param>
internal sealed record PolicyValueDraft(
    string? ScopeType,
    Guid? ScopeId,
    string? ValidFrom,
    JsonElement Value,
    string? ChangeReason = null,
    bool AcceptLegalWarning = false,
    string? Purpose = null);

/// <summary>A value of a key of a policy at one level, with its period (06 ENT-PolicyValue).</summary>
/// <param name="Id">The value.</param>
/// <param name="Policy">The policy of its key (<c>Attendance</c>…).</param>
/// <param name="Key">The key inside its policy (<c>grace_in_minutes</c>).</param>
/// <param name="ScopeType">The level.</param>
/// <param name="ScopeId">The employer, work site, team, group or worker; null for <c>Tenant</c>.</param>
/// <param name="Value">The value.</param>
/// <param name="ValidFrom">The first day it applies.</param>
/// <param name="ValidTo">The first day it no longer applies (the first day of the next value of its level), or null while it is the last one.</param>
/// <param name="ChangeReason">Why it was set.</param>
/// <param name="LegalWarningAccepted">Whether whoever set it accepted the legal warning of the value.</param>
/// <param name="Etag">
/// Its version. The <c>If-Match</c> of the next <c>PUT</c> of the same key and level is the ETag of the last value of that level (the one with no
/// <paramref name="ValidTo"/>).
/// </param>
/// <param name="Warnings">
/// Only in the answer of a <c>PUT</c>: for <c>Verification.rule_id</c>, the work sites the value reaches where its rule asks for the location in the zone
/// without an active geofence (RF-ADM-003 CA2). Empty for the other keys and when there are none; absent from the reads.
/// </param>
internal sealed record PolicyValueView(
    Guid Id,
    string Policy,
    string Key,
    string ScopeType,
    Guid? ScopeId,
    JsonElement Value,
    string ValidFrom,
    string? ValidTo,
    string ChangeReason,
    bool LegalWarningAccepted,
    string Etag,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<RuleWarningView>? Warnings = null);

/// <summary>A page of the values of the policies, by policy and key (07 §1.5).</summary>
/// <param name="Items">The values.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record PolicyValuePage(IReadOnlyList<PolicyValueView> Items, string? NextCursor);

/// <summary>
/// A change of a value of a policy whose impact is asked before saving it (07 <c>POST /policies/impact</c>, RF-ADM-012 CA1): the key, the level and the
/// first day of the <c>PUT /policies/{policy}/{key}</c> that would save it. The value itself does not change whom it reaches.
/// </summary>
/// <param name="Policy">The policy (<c>Attendance</c>…).</param>
/// <param name="Key">The key inside its policy (<c>grace_in_minutes</c>).</param>
/// <param name="ScopeType"><c>Tenant</c>, <c>Employer</c>, <c>WorkSite</c>, <c>Team</c>, <c>PolicyGroup</c> or <c>Employee</c>.</param>
/// <param name="ScopeId">The employer, work site, team, group or worker; absent for <c>Tenant</c>.</param>
/// <param name="ValidFrom">The first day the value would apply, ISO (<c>yyyy-MM-dd</c>).</param>
internal sealed record PolicyImpactDraft(string? Policy, string? Key, string? ScopeType, Guid? ScopeId, string? ValidFrom);

/// <summary>Whom a new value of a key at a level would reach on its first day ("afecta a 1,240 trabajadores", RF-ADM-012 CA1).</summary>
/// <param name="Policy">The policy.</param>
/// <param name="Key">The key.</param>
/// <param name="ScopeType">The level.</param>
/// <param name="ScopeId">The employer, work site, team, group or worker; null for <c>Tenant</c>.</param>
/// <param name="Date">The first day of the change.</param>
/// <param name="Employees">
/// The workers it would apply to that day: its level and target name them, they have a relation and an adscription in force, and no more specific value
/// of theirs keeps the key (RN-220). A value it replaces at the same level and target does not keep it.
/// </param>
/// <param name="Overridden">
/// The workers it names whose key would keep another value: one of a more specific level (a team over a work site, a group over a team, the worker over
/// all), one of a group of a higher priority, or one of another team or group of the same priority that wins the tie-break.
/// </param>
/// <param name="Ambiguous">
/// Of <paramref name="Employees"/>, those it would reach only by the tie-break among their teams, or among their groups of the same priority: the "alerta de
/// configuración ambigua" of RN-220.
/// </param>
internal sealed record PolicyImpactView(string Policy, string Key, string ScopeType, Guid? ScopeId, string Date, int Employees, int Overridden, int Ambiguous);
