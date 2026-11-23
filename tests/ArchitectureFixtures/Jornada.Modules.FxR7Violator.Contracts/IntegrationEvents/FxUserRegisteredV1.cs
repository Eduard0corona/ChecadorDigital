namespace Jornada.Modules.FxR7Violator.Contracts.IntegrationEvents;

/// <summary>Violates rule 7: an integration event that carries personal data.</summary>
/// <param name="UserId">An identifier: allowed.</param>
/// <param name="Email">A string: personal data, not allowed.</param>
/// <param name="Address">An object: not allowed.</param>
/// <param name="Aliases">A collection of strings: not allowed.</param>
public sealed record FxUserRegisteredV1(Guid UserId, string Email, FxAddress Address, IReadOnlyList<string> Aliases);

/// <summary>A value object that is not an id or an enumeration.</summary>
/// <param name="Street">A street.</param>
public sealed record FxAddress(string Street);
