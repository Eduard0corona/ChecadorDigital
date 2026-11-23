namespace Jornada.Modules.FxR7Violator.Contracts.Bases;

/// <summary>A base record that lives outside the IntegrationEvents namespace: a rule that reads only the declared members of the event never sees it.</summary>
/// <param name="FullName">The name of the person.</param>
/// <param name="Phone">A phone number.</param>
public abstract record FxPersonBase(string FullName, string Phone);
