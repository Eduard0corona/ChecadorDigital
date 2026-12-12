using NodaTime;

namespace Jornada.Modules.Platform.Contracts.Regulatory;

/// <summary>A day of mandatory rest of art. 74 LFT (06 ENT-StatutoryHoliday, RN-048), national or of the local elections of one state.</summary>
/// <param name="Date">The date.</param>
/// <param name="Key">The key of the holiday (<c>holiday.new_year</c>…).</param>
/// <param name="StateCode">The INEGI code of the state for a local election; null when it is national.</param>
/// <param name="IsElection">Whether it is an election day (activable by state, 01 §5.4).</param>
/// <param name="LegalBasis">Its basis (<c>LFT 74 fr. I</c>).</param>
public sealed record StatutoryHoliday(LocalDate Date, string Key, string? StateCode, bool IsElection, string LegalBasis);
