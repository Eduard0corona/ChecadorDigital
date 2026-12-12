using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Exports;
using static Jornada.Modules.Platform.Contracts.Regulatory.LegalParameterKeys;

namespace Jornada.Modules.Platform.Domain.Regulatory;

/// <summary>
/// The shape of the values the code reads as more than a number: a new version of the catalogue with one that does not fit is rejected when it is
/// created, before its approvals (RN-241: an exemption without a legal basis never reaches a publication). Any other key keeps any JSON value.
/// </summary>
internal static class RegulatoryShapes
{
    /// <summary>The longest reference of the instrument (<c>stps_rules_version</c>).</summary>
    public const int MaxStpsRulesVersionLength = 200;

    /// <summary>The longest grace (RN-243), ten years.</summary>
    public const int MaxGraceDays = 3650;

    /// <summary>Why <paramref name="value"/> is not a value of <paramref name="key"/>; null when it is.</summary>
    public static string? Problem(string key, JsonElement value)
    {
        string? problem = null;
        switch (key)
        {
            case StpsRulesVersion:
                return value.ValueKind == JsonValueKind.Null
                    || (value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= MaxStpsRulesVersionLength } text && text.Trim() == text)
                    ? null
                    : $"La referencia del instrumento es null o un texto de 1 a {MaxStpsRulesVersionLength} caracteres (DOF y fecha).";
            case RegistrationMandatoryFrom:
                return RegistrationInstrument.Date(value) is null ? "La fecha de exigibilidad por defecto es una fecha ISO (\"2027-01-01\")." : null;
            case RegistrationSizeBandSchedule:
                _ = RegistrationInstrument.ParseSchedule(value, out problem);
                return problem;
            case RegistrationExemptions:
                _ = RegistrationInstrument.ParseExemptions(value, out problem);
                return problem;
            case RegistrationMinFields:
                _ = RegistrationInstrument.ParseMinFields(value, out problem);
                return problem;
            case RegistrationGracePeriodDays:
                return value.ValueKind == JsonValueKind.Null || (TryInt(value, out var days) && days is >= 0 and <= MaxGraceDays)
                    ? null
                    : $"El periodo de gracia es null o un número entero de días de 0 a {MaxGraceDays}.";
            case AuthorityExportFormat:
                return AuthorityExportTemplateCatalog.FormatProblem(value);
            case VacationDaysBySeniority:
                _ = VacationTable.TryParse(value, out problem);
                return problem;
            default:
                return null;
        }
    }

    /// <summary>
    /// The 32-bit integer of a JSON number. <see cref="JsonElement.TryGetInt32"/> throws on any other kind (a string <c>"60"</c>) instead of returning
    /// false, so the kind is checked first.
    /// </summary>
    public static bool TryInt(JsonElement json, out int value)
    {
        value = 0;
        return json.ValueKind == JsonValueKind.Number && json.TryGetInt32(out value);
    }

    /// <summary>The integer of <paramref name="value"/>, or null for JSON <c>null</c> (a value already checked by <see cref="Problem"/>).</summary>
    public static int? Int(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetInt32();

    /// <summary>The text of <paramref name="value"/>, or null for JSON <c>null</c>.</summary>
    public static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetString();

    /// <summary>The value of a published version that must fit its shape: a catalogue edited by hand fails loudly instead of being read wrong.</summary>
    public static void Require(LegalParameterValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (Problem(value.Key, value.Value) is { } problem)
        {
            throw new InvalidOperationException($"The legal parameter {value.Key} of {value.ParameterSetCode} does not fit its shape: {problem}");
        }
    }
}
