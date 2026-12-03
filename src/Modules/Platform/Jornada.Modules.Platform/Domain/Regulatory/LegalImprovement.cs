using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;

namespace Jornada.Modules.Platform.Domain.Regulatory;

/// <summary>
/// RN-221 over one legal version: a level <c>M</c> value of a tenant equals or improves it for the worker; any other level is not the tenant's.
/// </summary>
/// <remarks>
/// <para>A number improves in the direction of its key (a shorter week, a higher premium); a JSON <c>null</c> is a value without a cap, the highest one,
/// so it never improves a maximum, and a legal <c>null</c> sets no bound. An object or an array compares each number inside it in the same direction,
/// with the same shape; any other value inside must be equal.</para>
/// <para>The vacation table compares the days of every year of seniority (art. 76), since its parts improve in different directions (more days, but
/// sooner).</para>
/// <para>SUPUESTO: a key without direction (<c>week_start_day</c>, <c>week_crossing_rule</c>, <c>lactation_mode</c>…) has no order to improve; only the
/// kind of value is checked here, and the block that uses the key validates its values. A level <c>I</c> key does not change any calculation, so a tenant
/// value for it means nothing: locked like <c>F</c> and <c>S</c>.</para>
/// </remarks>
internal static class LegalImprovement
{
    public static LegalImprovementCheck Check(LegalParameterValue legal, JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(legal);
        if (legal.Level != LegalLevel.Minimum)
        {
            return new(LegalImprovementOutcome.Locked, legal, legal.Level switch
            {
                LegalLevel.Fixed => $"Lo fija la ley ({legal.LegalBasis}): la empresa no puede cambiarlo (RN-221).",
                LegalLevel.Stps => $"Lo fijan las disposiciones de la STPS ({legal.LegalBasis}): solo la plataforma lo publica (RN-221).",
                _ => $"Es informativo ({legal.LegalBasis}): no cambia ningún cálculo, así que la empresa no lo configura (RN-221).",
            });
        }

        if (legal.Key == LegalParameterKeys.VacationDaysBySeniority)
        {
            return Vacation(legal, value);
        }

        if (Improves(legal.Value, value, legal.Direction))
        {
            return new(LegalImprovementOutcome.Accepted, legal, null);
        }

        return new(LegalImprovementOutcome.BelowLegalMinimum, legal, legal.Direction switch
        {
            ImprovementDirection.Lower => $"Supera el máximo legal ({Display(legal.Value)}, {legal.LegalBasis}): la empresa solo puede mejorarlo para el trabajador (RN-221).",
            ImprovementDirection.Higher => $"Es inferior al mínimo legal ({Display(legal.Value)}, {legal.LegalBasis}): la empresa solo puede mejorarlo para el trabajador (RN-221).",
            _ => $"No tiene la forma del valor legal ({Display(legal.Value)}, {legal.LegalBasis}).",
        });
    }

    /// <summary>Whether <paramref name="value"/> equals or improves <paramref name="legal"/> in <paramref name="direction"/>.</summary>
    public static bool Improves(JsonElement legal, JsonElement value, ImprovementDirection direction)
    {
        if (direction == ImprovementDirection.None)
        {
            return legal.ValueKind == JsonValueKind.Null || legal.ValueKind == value.ValueKind
                || (legal.ValueKind is JsonValueKind.True or JsonValueKind.False && value.ValueKind is JsonValueKind.True or JsonValueKind.False);
        }

        switch (legal.ValueKind)
        {
            case JsonValueKind.Null:
                return true;
            case JsonValueKind.Number:
                // A tenant without a cap (null) is the highest value: never better than a legal maximum, never a legal minimum either. A number outside
                // decimal (1e400) is not comparable and is refused: GetDecimal would throw.
                return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var tenant) && legal.TryGetDecimal(out var minimum)
                    && (direction == ImprovementDirection.Lower ? tenant <= minimum : tenant >= minimum);
            case JsonValueKind.Object:
                if (value.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                // The same names, each once: a repeated one ({"a":1,"a":3}, which JsonDocument keeps) is ambiguous and refused, never a
                // KeyNotFoundException (MINOR of #100).
                var names = legal.EnumerateObject().Select(static property => property.Name).ToHashSet(StringComparer.Ordinal);
                var tenantNames = value.EnumerateObject().Select(static property => property.Name).ToList();
                return tenantNames.Count == names.Count
                    && tenantNames.Distinct(StringComparer.Ordinal).Count() == tenantNames.Count
                    && tenantNames.All(names.Contains)
                    && legal.EnumerateObject().All(property => value.TryGetProperty(property.Name, out var tenantValue) && Improves(property.Value, tenantValue, direction));
            case JsonValueKind.Array:
                return value.ValueKind == JsonValueKind.Array
                    && value.GetArrayLength() == legal.GetArrayLength()
                    && legal.EnumerateArray().Zip(value.EnumerateArray()).All(pair => Improves(pair.First, pair.Second, direction));
            default:
                return JsonElement.DeepEquals(legal, value);
        }
    }

    private static LegalImprovementCheck Vacation(LegalParameterValue legal, JsonElement value)
    {
        var minimum = VacationTable.TryParse(legal.Value, out var legalProblem)
            ?? throw new InvalidOperationException($"The legal {legal.Key} of {legal.ParameterSetCode} is not a table: {legalProblem}");
        if (VacationTable.TryParse(value, out var problem) is not { } table)
        {
            return new(LegalImprovementOutcome.BelowLegalMinimum, legal, $"{problem} Sin una tabla completa no se puede comprobar el mínimo legal ({legal.LegalBasis}).");
        }

        for (var year = 1; year <= VacationTable.ComparedYears; year++)
        {
            if (table.DaysFor(year) < minimum.DaysFor(year))
            {
                return new(
                    LegalImprovementOutcome.BelowLegalMinimum,
                    legal,
                    $"Inferior al mínimo legal en el año {year} de antigüedad ({minimum.DaysFor(year)} días, {legal.LegalBasis}): la empresa solo puede mejorarlo (RN-221).");
            }
        }

        return new(LegalImprovementOutcome.Accepted, legal, null);
    }

    private static string Display(JsonElement value) => value.ValueKind == JsonValueKind.Null ? "sin tope" : value.GetRawText();
}
