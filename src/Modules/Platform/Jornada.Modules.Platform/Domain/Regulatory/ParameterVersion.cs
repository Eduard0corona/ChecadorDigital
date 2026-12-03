using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using NodaTime;

namespace Jornada.Modules.Platform.Domain.Regulatory;

/// <summary>A row of a published set of the catalogue (06 ENT-RegulatoryParameter), with the instant its set was published.</summary>
/// <param name="Id">The id of the row.</param>
/// <param name="Key">The key.</param>
/// <param name="Value">The value as JSON.</param>
/// <param name="ValidFrom">The first day of the version.</param>
/// <param name="ValidTo">The first day after it (RN-222: <c>[ValidFrom, ValidTo)</c>); null while open.</param>
/// <param name="Level">Its level.</param>
/// <param name="Direction">Which values favor the worker.</param>
/// <param name="LegalBasis">Its basis.</param>
/// <param name="SetCode">The code of its set.</param>
/// <param name="PublishedAt">When its set was published: of two versions for the same day, the one of the later set wins.</param>
internal sealed record ParameterVersion(
    Guid Id,
    string Key,
    JsonElement Value,
    LocalDate ValidFrom,
    LocalDate? ValidTo,
    LegalLevel Level,
    ImprovementDirection Direction,
    string LegalBasis,
    string SetCode,
    Instant PublishedAt)
{
    /// <summary>Whether the version is in force on <paramref name="date"/>.</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } end || date < end);

    /// <summary>The version as the contract shows it.</summary>
    public LegalParameterValue ToValue() => new(Id, Key, Value, ValidFrom, ValidTo, Level, Direction, LegalBasis, SetCode);
}
