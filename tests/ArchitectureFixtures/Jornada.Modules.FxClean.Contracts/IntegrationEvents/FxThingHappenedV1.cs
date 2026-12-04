using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.FxClean.Contracts.IntegrationEvents;

/// <summary>What happened to a thing.</summary>
public enum FxThingKind
{
    /// <summary>The thing was created.</summary>
    Created,

    /// <summary>The thing was removed.</summary>
    Removed,
}

/// <summary>A clean integration event: only ids, enumerations, booleans, numbers, instants, days and collections of those.</summary>
/// <param name="Employee">Strongly typed id.</param>
/// <param name="Reference">Plain id.</param>
/// <param name="Kind">Enumeration.</param>
/// <param name="OccurredAt">Instant.</param>
/// <param name="Flag">Boolean.</param>
/// <param name="Count">Number.</param>
/// <param name="Related">Collection of ids.</param>
/// <param name="Previous">Optional strongly typed id.</param>
/// <param name="EffectiveFrom">Day without a zone.</param>
/// <param name="EffectiveTo">Optional day without a zone.</param>
public sealed record FxThingHappenedV1(
    EmployeeId Employee,
    Guid Reference,
    FxThingKind Kind,
    Instant OccurredAt,
    bool Flag,
    int Count,
    IReadOnlyList<Guid> Related,
    EmployeeId? Previous,
    LocalDate EffectiveFrom,
    LocalDate? EffectiveTo);
