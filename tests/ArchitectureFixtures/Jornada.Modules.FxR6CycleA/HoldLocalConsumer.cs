using Jornada.Modules.FxR6CycleB.Contracts.Holds;

namespace Jornada.Modules.FxR6CycleA;

/// <summary>
/// Reads the scope of <see cref="FxR6HoldPlacedV1"/> only into a local of a method body: no parameter, return type, field or property of this type names
/// the enumeration (review of #410, thread 4913041908; <see cref="HoldConsumer"/> also names it in signatures). The local is read twice in a loop, so
/// the Release compiler keeps it as a slot of the method, typed with the enumeration; the comparisons with the members of the enumeration are constants.
/// </summary>
internal static class HoldLocalConsumer
{
    public static int CountWide(IEnumerable<FxR6HoldPlacedV1> holds)
    {
        ArgumentNullException.ThrowIfNull(holds);
        var count = 0;
        foreach (var placed in holds)
        {
            var scope = placed.ScopeType;
            if (scope == FxR6HoldScopeCode.Tenant || (scope == FxR6HoldScopeCode.Employee && count > 0))
            {
                count++;
            }
        }

        return count;
    }
}
