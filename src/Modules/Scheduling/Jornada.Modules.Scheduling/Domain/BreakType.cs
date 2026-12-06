using Jornada.Modules.Scheduling.Contracts.Workdays;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>The kinds of break (RN-026; the same values as <c>BreakType</c> of a punch, 06 ENT-Punch).</summary>
internal enum BreakType
{
    /// <summary>A meal.</summary>
    Meal,

    /// <summary>A rest.</summary>
    Rest,

    /// <summary>A personal break.</summary>
    Personal,

    /// <summary>A break to nurse (art. 170 fr. IV): it always counts as time worked.</summary>
    Lactation,

    /// <summary>A trip that does not count.</summary>
    UncountedTravel,
}

/// <summary>The type of a break as the contract publishes it (<see cref="BreakTypeCode"/>).</summary>
internal static class BreakTypes
{
    /// <summary>The code of <paramref name="type"/> in Scheduling.Contracts.</summary>
    public static BreakTypeCode ToCode(this BreakType type) => type switch
    {
        BreakType.Meal => BreakTypeCode.Meal,
        BreakType.Rest => BreakTypeCode.Rest,
        BreakType.Personal => BreakTypeCode.Personal,
        BreakType.Lactation => BreakTypeCode.Lactation,
        BreakType.UncountedTravel => BreakTypeCode.UncountedTravel,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "A break type without a code in the contract."),
    };
}
