namespace Jornada.Modules.FxR7Violator.Contracts.IntegrationEvents;

/// <summary>Violates rule 7: the coordinates of a punch, as a double and a decimal, and an accuracy as a float (a measurement, personal data).</summary>
/// <param name="PunchId">An identifier: allowed.</param>
/// <param name="Latitude">A coordinate (double): not allowed.</param>
/// <param name="Longitude">A coordinate (decimal): not allowed.</param>
/// <param name="Accuracy">A measurement (float): not allowed.</param>
/// <param name="Revision">An integer counter: allowed.</param>
public sealed record FxPunchLocatedV1(Guid PunchId, double Latitude, decimal Longitude, float Accuracy, int Revision);
