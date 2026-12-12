namespace Jornada.Modules.FxR7Lowercase.Contracts.integrationevents;

/// <summary>Violates rule 7 from a namespace written in lower case: an integration event that carries personal data.</summary>
/// <param name="UserId">An identifier: allowed.</param>
/// <param name="Curp">A string: personal data, not allowed.</param>
public sealed record FxLowercaseRegisteredV1(Guid UserId, string Curp);
