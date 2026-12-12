namespace Jornada.Modules.Platform.Contracts.Regulatory;

/// <summary>
/// Which values of a parameter favor the worker (06 ENT-RegulatoryParameter, RN-221): it validates the improvements of a tenant to a level <c>M</c>
/// value and chooses the most favorable value of a week that crosses a change of version (RN-006, <c>most_favorable</c>).
/// </summary>
public enum ImprovementDirection
{
    /// <summary>The parameter has no direction (not a number, or not comparable).</summary>
    None,

    /// <summary>A lower value favors the worker (a shorter week, a lower cap of double overtime).</summary>
    Lower,

    /// <summary>A higher value favors the worker (more days of vacation, a higher premium).</summary>
    Higher,
}
