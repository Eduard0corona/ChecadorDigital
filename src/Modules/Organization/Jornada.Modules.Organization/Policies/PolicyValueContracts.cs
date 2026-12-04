using System.Text.Json;

namespace Jornada.Modules.Organization.Policies;

/// <summary>A new value of a key of a policy at one level, from a day (07 <c>PUT /policies/{policy}/{key}</c>, RN-220 to RN-222).</summary>
/// <param name="ScopeType"><c>Tenant</c>, <c>Employer</c>, <c>WorkSite</c>, <c>Team</c>, <c>PolicyGroup</c> or <c>Employee</c>.</param>
/// <param name="ScopeId">The employer, work site, team, group or worker; absent for <c>Tenant</c>.</param>
/// <param name="ValidFrom">The first day it applies, ISO (<c>yyyy-MM-dd</c>): after the first day of the value in force of the same level.</param>
/// <param name="Value">The value, of the kind of the key (a number, true or false, one of its values…); <c>null</c> where the key takes it.</param>
/// <param name="ChangeReason">Why it changes, 1 to 400 characters: it stays in the history of the key.</param>
/// <param name="AcceptLegalWarning">
/// True to save a value that needs the legal warning accepted (<c>Attendance.early_arrival_counts = false</c>, RN-071; RN-148); ignored for the others.
/// </param>
internal sealed record PolicyValueDraft(
    string? ScopeType, Guid? ScopeId, string? ValidFrom, JsonElement Value, string? ChangeReason, bool AcceptLegalWarning = false);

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
    string Etag);

/// <summary>A page of the values of the policies, by policy and key (07 §1.5).</summary>
/// <param name="Items">The values.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record PolicyValuePage(IReadOnlyList<PolicyValueView> Items, string? NextCursor);
