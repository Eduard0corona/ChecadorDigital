using Jornada.Modules.FxR7Violator.Contracts.Ids;

namespace Jornada.Modules.FxR7Violator.Contracts.IntegrationEvents;

/// <summary>Violates rule 7: its only member is an "id" that carries a CURP besides its Guid.</summary>
/// <param name="Worker">A strongly typed id in name only.</param>
public sealed record FxWorkerHiredV1(FxWorkerRef Worker);
