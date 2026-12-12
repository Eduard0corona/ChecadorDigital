using Jornada.Modules.FxR7Violator.Contracts.Bases;

namespace Jornada.Modules.FxR7Violator.Contracts.IntegrationEvents;

/// <summary>
/// Violates rule 7 through inheritance: the event declares only an id, and the personal data (a name and a phone) comes from its base
/// record, which lives outside the IntegrationEvents namespace.
/// </summary>
/// <param name="UserId">An identifier: allowed.</param>
public sealed record FxInheritedPersonalDataV1(Guid UserId) : FxPersonBase("fixture name", "fixture phone");
