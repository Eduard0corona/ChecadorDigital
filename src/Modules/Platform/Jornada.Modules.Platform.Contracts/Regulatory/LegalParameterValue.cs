using System.Text.Json;
using NodaTime;

namespace Jornada.Modules.Platform.Contracts.Regulatory;

/// <summary>
/// One version of a legal parameter in force on a date (06 ENT-RegulatoryParameter, RN-222): its value as JSON, the half-open validity
/// <c>[ValidFrom, ValidTo)</c>, its level and direction, its legal basis and the published set it belongs to. A result computed with it keeps
/// <see cref="ParameterId"/> (reproducibility, RN-222).
/// </summary>
/// <param name="ParameterId">The id of the row in <c>plat.RegulatoryParameter</c>.</param>
/// <param name="Key">The key (<c>weekly_max_ordinary_hours</c>…).</param>
/// <param name="Value">The value as JSON (<c>48</c>, <c>null</c>, an object…).</param>
/// <param name="ValidFrom">The first day of the version.</param>
/// <param name="ValidTo">The first day after the version; null while it is open.</param>
/// <param name="Level">Its level (F, M, S, I).</param>
/// <param name="Direction">Which values favor the worker.</param>
/// <param name="LegalBasis">The article or instrument it comes from (<c>LFT 59; T2</c>).</param>
/// <param name="ParameterSetCode">The code of its published set (<c>LFT-2026-05</c>).</param>
public sealed record LegalParameterValue(
    Guid ParameterId,
    string Key,
    JsonElement Value,
    LocalDate ValidFrom,
    LocalDate? ValidTo,
    LegalLevel Level,
    ImprovementDirection Direction,
    string LegalBasis,
    string ParameterSetCode)
{
    /// <summary>The value as a number, or null when it is JSON <c>null</c> (a parameter without a value yet, or without a cap).</summary>
    /// <exception cref="InvalidOperationException">The value is neither a number nor <c>null</c>.</exception>
    public decimal? AsDecimal() => Value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.Number => Value.GetDecimal(),
        _ => throw new InvalidOperationException($"The legal parameter {Key} is {Value.ValueKind}, not a number."),
    };
}
