namespace Jornada.Modules.FxR6CycleB.Contracts.Holds;

/// <summary>
/// An event of FxR6CycleB that a port names by its type, not by its namespace (as the retention part of Compliance names <c>LegalHoldPlacedV1</c>).
/// </summary>
/// <param name="HoldId">Identifier of the hold.</param>
/// <param name="ScopeType">The kind of its scope.</param>
public sealed record FxR6HoldPlacedV1(Guid HoldId, FxR6HoldScopeCode ScopeType);

/// <summary>The kind of scope of the event, which a port must name too for a consumer to read it (as <c>LegalHoldScopeCode</c>).</summary>
public enum FxR6HoldScopeCode
{
    /// <summary>One person.</summary>
    Employee = 0,

    /// <summary>The whole tenant.</summary>
    Tenant = 1,
}
