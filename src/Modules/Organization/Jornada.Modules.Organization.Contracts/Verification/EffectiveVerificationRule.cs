using Jornada.Modules.Organization.Contracts.IntegrationEvents;

namespace Jornada.Modules.Organization.Contracts.Verification;

/// <summary>
/// The rule of verification of a worker on a day and where it comes from (RF-VER-010, RN-220): the value of <c>Verification.rule_id</c> of the most
/// specific level that sets it, or the rule by default of the platform (02 §4.1) when none does. It holds every mode: the mode of the day is of Scheduling
/// (RN-140), so whoever reads it picks the one of the day (<see cref="VerificationRuleDefinition.For(RuleWorkMode)"/>).
/// </summary>
/// <param name="RuleId">The rule of the tenant (06 ENT-VerificationRule); null for the rule by default of the platform, when no level names a rule.</param>
/// <param name="Version">The version of that rule when it was read (a rule is one row whose version goes up with each change); null for the default.</param>
/// <param name="Level">The level whose value of <c>Verification.rule_id</c> applies; null for the default of the platform.</param>
/// <param name="ScopeId">The employer, work site, team, group or worker of that level; null for the whole organization and for the default.</param>
/// <param name="Ambiguous">
/// Whether the value won among several teams, or several groups of the same priority, by the tie-break: the "alerta de configuración ambigua" of RN-220.
/// </param>
/// <param name="Definition">What the rule asks in each mode: the channels and the methods (RN-141).</param>
public sealed record EffectiveVerificationRule(
    Guid? RuleId, int? Version, PolicyValueScope? Level, Guid? ScopeId, bool Ambiguous, VerificationRuleDefinition Definition);
