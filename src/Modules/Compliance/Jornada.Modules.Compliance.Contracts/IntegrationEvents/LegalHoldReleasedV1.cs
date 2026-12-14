namespace Jornada.Modules.Compliance.Contracts.IntegrationEvents;

/// <summary>
/// A legal hold was released (07 §5.2 <c>LegalHoldReleasedV1</c>; 06 ENT-LegalHold, D28): it no longer freezes its scope, though another hold may still
/// cover the same data. Whoever consumes it asks <see cref="Retention.ILegalHoldQueries.IsHeldAsync"/> again before suppressing anything: the release of one
/// hold never means "free". Only ids and an enumeration (05 §3.5, PRV-002).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33c-2b): the same fields as <see cref="LegalHoldPlacedV1"/>, those of 07 §5.2, so that a consumer can match the release with the
/// placement without asking. Nothing publishes it yet: the release of 33d does.
/// </remarks>
/// <param name="LegalHoldId">The hold (06 ENT-LegalHold <c>Id</c>).</param>
/// <param name="ScopeType">What it froze.</param>
/// <param name="ScopeId">The subject of the scope, by <paramref name="ScopeType"/>.</param>
public sealed record LegalHoldReleasedV1(Guid LegalHoldId, LegalHoldScopeCode ScopeType, Guid ScopeId);
