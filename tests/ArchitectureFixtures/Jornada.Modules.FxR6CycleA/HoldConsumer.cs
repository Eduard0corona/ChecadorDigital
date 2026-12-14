using Jornada.Modules.FxR6CycleB.Contracts.Holds;

namespace Jornada.Modules.FxR6CycleA;

/// <summary>
/// Reads the events of the holds of B: the one a port can name by its type, with the enumeration of its scope as a parameter and as a local; a sibling
/// in the same namespace; and a type whose name only starts as the one of the port.
/// </summary>
internal static class HoldConsumer
{
    public static Guid Placed(FxR6HoldPlacedV1 placed)
    {
        ArgumentNullException.ThrowIfNull(placed);
        var scope = Widen(placed.ScopeType);
        return IsTenant(scope) ? Guid.Empty : placed.HoldId;
    }

    public static Guid Moved(FxR6HoldMovedV1 moved) => moved?.HoldId ?? Guid.Empty;

    public static Guid PlacedTen(FxR6HoldPlacedV10 placed) => placed?.HoldId ?? Guid.Empty;

    private static FxR6HoldScopeCode Widen(FxR6HoldScopeCode scope)
    {
        FxR6HoldScopeCode[] known = [FxR6HoldScopeCode.Employee, FxR6HoldScopeCode.Tenant];
        return known.Contains(scope) ? scope : FxR6HoldScopeCode.Tenant;
    }

    private static bool IsTenant(FxR6HoldScopeCode scope) => scope == FxR6HoldScopeCode.Tenant;
}
