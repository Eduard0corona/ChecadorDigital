namespace Jornada.Modules.Platform.Persistence;

/// <summary>A day of mandatory rest of art. 74 by date (06 ENT-StatutoryHoliday, RN-048, 01 §5.4).</summary>
internal sealed class StatutoryHolidayRecord
{
    /// <summary>The id.</summary>
    public Guid Id { get; set; }

    /// <summary>The date.</summary>
    public DateOnly HolidayDate { get; set; }

    /// <summary>The key of its rule (<c>holiday.new_year</c>…).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary><c>National</c> or <c>State</c>.</summary>
    public string Scope { get; set; } = string.Empty;

    /// <summary>The INEGI code of the state, for a local election.</summary>
    public string? StateCode { get; set; }

    /// <summary>Whether it is an election day.</summary>
    public bool IsElection { get; set; }

    /// <summary>Its basis (<c>LFT 74 fr. I</c>).</summary>
    public string LegalBasis { get; set; } = string.Empty;

    /// <summary>The set that published it; it counts only while that set is <c>Published</c>.</summary>
    public Guid ParameterSetId { get; set; }
}
