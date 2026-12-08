using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Exports;

namespace Jornada.Modules.Platform.Domain.Exports;

/// <summary>
/// Reads the <c>DefinitionJson</c> of an authority export template (<see cref="ExportTemplateDefinition.Schema"/>) and checks it against
/// <see cref="ExportVocabulary"/>, so a template that names a field the generator does not fill, or a format its kind does not admit, is rejected
/// when it is saved and never reaches a tenant (RN-242, RF-AUT-006). It is strict: an unknown or repeated property is a problem, not something to skip,
/// because a typo in a template the platform publishes for the STPS would silently drop a column.
/// </summary>
/// <remarks>
/// The problems are in Spanish, for the superadministrator who edits the template (UX-121), with the path of the value (<c>files[0].columns[2]</c>).
/// </remarks>
internal static class ExportTemplateParser
{
    /// <summary>The longest definition, in characters.</summary>
    public const int MaxJsonLength = 64 * 1024;

    /// <summary>The most files of a template.</summary>
    public const int MaxFiles = 10;

    /// <summary>The most columns of a file.</summary>
    public const int MaxColumns = 60;

    /// <summary>The longest name of a file: the limit of the name of a sheet of a spreadsheet.</summary>
    public const int MaxNameLength = 31;

    /// <summary>The longest header of a column.</summary>
    public const int MaxHeaderLength = 80;

    /// <summary>The longest title of a PDF.</summary>
    public const int MaxTitleLength = 120;

    /// <summary>The most problems reported for one definition; the rest are left for the next attempt.</summary>
    public const int MaxProblems = 20;

    private static readonly JsonDocumentOptions Options = new()
    {
        MaxDepth = 8,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    private static readonly string[] RootProperties = ["schema", "files"];

    private static readonly string[] FileProperties = ["name", "dataset", "format", "separator", "title", "columns"];

    private static readonly string[] ColumnProperties = ["field", "header", "format"];

    private static readonly Dictionary<string, ExportFileFormat> FileFormats = new(StringComparer.Ordinal)
    {
        ["csv"] = ExportFileFormat.Csv,
        ["xlsx"] = ExportFileFormat.Xlsx,
        ["pdf"] = ExportFileFormat.Pdf,
    };

    private static readonly Dictionary<string, char> Separators = new(StringComparer.Ordinal)
    {
        [","] = ',',
        [";"] = ';',
        ["\t"] = '\t',
        ["|"] = '|',
    };

    /// <summary>The tokens of the formats of a column, with the kind of field each one is for (<see cref="ExportVocabulary.Admits"/>).</summary>
    private static readonly Dictionary<string, (ExportColumnFormat Format, ExportFieldType Type)> ColumnFormats = new(StringComparer.Ordinal)
    {
        ["minutes"] = (ExportColumnFormat.Default, ExportFieldType.Minutes),
        ["hh:mm"] = (ExportColumnFormat.HoursAndMinutes, ExportFieldType.Minutes),
        ["yyyy-MM-dd"] = (ExportColumnFormat.Default, ExportFieldType.Date),
        ["dd/MM/yyyy"] = (ExportColumnFormat.DayMonthYear, ExportFieldType.Date),
        ["true-false"] = (ExportColumnFormat.Default, ExportFieldType.Boolean),
        ["si-no"] = (ExportColumnFormat.YesNo, ExportFieldType.Boolean),
    };

    /// <summary>The definition in <paramref name="json"/>; null, with why in <paramref name="problems"/>, when it does not fit.</summary>
    /// <param name="json">The <c>DefinitionJson</c> of a template.</param>
    /// <param name="problems">Why it does not fit, in Spanish; empty when it fits.</param>
    public static ExportTemplateDefinition? Parse(string json, out IReadOnlyList<string> problems)
    {
        ArgumentNullException.ThrowIfNull(json);
        var found = new Problems();
        problems = found.List;
        if (json.Length > MaxJsonLength)
        {
            found.Add("La definición", $"mide más de {MaxJsonLength / 1024} KiB.");
            return null;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, Options);
        }
        catch (JsonException)
        {
            found.Add("La definición", "no es un JSON válido.");
            return null;
        }

        using (document)
        {
            if (!Readable(document.RootElement))
            {
                found.Add("La definición", "no es un JSON válido.");
                return null;
            }

            var definition = ParseRoot(document.RootElement, found);
            return found.List.Count == 0 ? definition : null;
        }
    }

    // JsonDocument checks the form of a \u escape but not that the surrogates of UTF-16 come in pairs: a lone one (\ud800) throws when its text is read
    // (InvalidOperationException), so every text and name is read once here, and such a definition is a problem like any other JSON that does not parse.
    private static bool Readable(JsonElement element)
    {
        try
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    _ = element.GetString();
                    return true;
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        _ = property.Name;
                        if (!Readable(property.Value))
                        {
                            return false;
                        }
                    }

                    return true;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                    {
                        if (!Readable(item))
                        {
                            return false;
                        }
                    }

                    return true;
                default:
                    return true;
            }
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static ExportTemplateDefinition? ParseRoot(JsonElement root, Problems found)
    {
        if (!Properties(root, "La definición", RootProperties, found))
        {
            return null;
        }

        if (!root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.String || schema.GetString() != ExportTemplateDefinition.Schema)
        {
            found.Add("schema", $"debe ser \"{ExportTemplateDefinition.Schema}\".");
        }

        if (!root.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array || files.GetArrayLength() is 0 or > MaxFiles)
        {
            found.Add("files", $"debe ser una lista de 1 a {MaxFiles} archivos.");
            return null;
        }

        var parsed = new List<ExportFileDefinition>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var file in files.EnumerateArray())
        {
            var path = $"files[{index++}]";
            if (ParseFile(file, path, found) is { } definition)
            {
                if (!names.Add(definition.Name))
                {
                    found.Add(path, $"el nombre \"{definition.Name}\" ya lo usa otro archivo de la plantilla.");
                }

                parsed.Add(definition);
            }
        }

        return new ExportTemplateDefinition(parsed);
    }

    private static ExportFileDefinition? ParseFile(JsonElement file, string path, Problems found)
    {
        if (!Properties(file, path, FileProperties, found))
        {
            return null;
        }

        var name = Text(file, "name");
        if (!IsName(name))
        {
            found.Add($"{path}.name", $"debe tener de 1 a {MaxNameLength} letras minúsculas sin acento, dígitos o guiones, y empezar con letra o dígito.");
        }

        var dataset = Text(file, "dataset");
        var fields = dataset is null ? null : ExportVocabulary.FieldsOf(dataset);
        if (fields is null)
        {
            found.Add($"{path}.dataset", $"debe ser uno de: {string.Join(", ", ExportVocabulary.Datasets)}.");
        }

        var formatText = Text(file, "format");
        ExportFileFormat? format = formatText is not null && FileFormats.TryGetValue(formatText, out var known) ? known : null;
        if (format is null)
        {
            found.Add($"{path}.format", "debe ser csv, xlsx o pdf.");
        }

        var separator = ParseSeparator(file, path, format, found);
        var title = ParseTitle(file, path, format, found);
        var columns = ParseColumns(file, path, fields, found);
        return name is null || dataset is null || format is null || columns is null
            ? null
            : new ExportFileDefinition(name, dataset, format.Value, separator, title, columns);
    }

    private static char ParseSeparator(JsonElement file, string path, ExportFileFormat? format, Problems found)
    {
        if (!file.TryGetProperty("separator", out var value))
        {
            return ',';
        }

        if (format is not (null or ExportFileFormat.Csv))
        {
            found.Add($"{path}.separator", "solo aplica a un archivo csv.");
            return ',';
        }

        if (value.ValueKind == JsonValueKind.String && Separators.TryGetValue(value.GetString()!, out var separator))
        {
            return separator;
        }

        found.Add($"{path}.separator", "debe ser \",\", \";\", \"|\" o un tabulador.");
        return ',';
    }

    private static string? ParseTitle(JsonElement file, string path, ExportFileFormat? format, Problems found)
    {
        var present = file.TryGetProperty("title", out var value);
        if (format is ExportFileFormat.Csv or ExportFileFormat.Xlsx)
        {
            if (present)
            {
                found.Add($"{path}.title", "solo aplica a un archivo pdf.");
            }

            return null;
        }

        var title = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (format is ExportFileFormat.Pdf && LabelProblem(title, MaxTitleLength) is { } problem)
        {
            found.Add($"{path}.title", $"el título de un pdf {problem}");
        }

        return title;
    }

    private static List<ExportColumnDefinition>? ParseColumns(JsonElement file, string path, IReadOnlyDictionary<string, ExportField>? fields, Problems found)
    {
        if (!file.TryGetProperty("columns", out var columns) || columns.ValueKind != JsonValueKind.Array || columns.GetArrayLength() is 0 or > MaxColumns)
        {
            found.Add($"{path}.columns", $"debe ser una lista de 1 a {MaxColumns} columnas.");
            return null;
        }

        var parsed = new List<ExportColumnDefinition>();
        var headers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var column in columns.EnumerateArray())
        {
            var columnPath = $"{path}.columns[{index++}]";
            if (ParseColumn(column, columnPath, fields, found) is { } definition)
            {
                if (!headers.Add(definition.Header))
                {
                    found.Add($"{columnPath}.header", $"el encabezado \"{definition.Header}\" ya lo usa otra columna del archivo.");
                }

                parsed.Add(definition);
            }
        }

        return parsed;
    }

    private static ExportColumnDefinition? ParseColumn(JsonElement column, string path, IReadOnlyDictionary<string, ExportField>? fields, Problems found)
    {
        if (!Properties(column, path, ColumnProperties, found))
        {
            return null;
        }

        var key = Text(column, "field");
        ExportField? field = null;
        if (key is null)
        {
            found.Add($"{path}.field", "es obligatorio.");
        }
        else if (fields is not null && (field = fields.GetValueOrDefault(key)) is null)
        {
            found.Add($"{path}.field", $"el campo \"{key}\" no existe en este conjunto de datos.");
        }

        var header = Text(column, "header");
        if (LabelProblem(header, MaxHeaderLength) is { } problem)
        {
            found.Add($"{path}.header", $"el encabezado {problem}");
        }

        var format = ExportColumnFormat.Default;
        if (column.TryGetProperty("format", out var formatValue))
        {
            var token = formatValue.ValueKind == JsonValueKind.String ? formatValue.GetString()! : string.Empty;
            if (!ColumnFormats.TryGetValue(token, out var known))
            {
                found.Add($"{path}.format", "debe ser minutes, hh:mm, yyyy-MM-dd, dd/MM/yyyy, true-false o si-no.");
            }
            else if (field is not null && known.Type != field.Type)
            {
                found.Add($"{path}.format", $"\"{token}\" no aplica al campo \"{field.Key}\".");
            }
            else
            {
                format = known.Format;
            }
        }

        return key is null || header is null ? null : new ExportColumnDefinition(key, header, format);
    }

    /// <summary>Whether <paramref name="element"/> is an object with only <paramref name="allowed"/> properties, none of them repeated.</summary>
    private static bool Properties(JsonElement element, string path, string[] allowed, Problems found)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            found.Add(path, "debe ser un objeto.");
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var fits = true;
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
            {
                found.Add(path, $"la propiedad \"{property.Name}\" no existe; las válidas son: {string.Join(", ", allowed)}.");
                fits = false;
            }
            else if (!seen.Add(property.Name))
            {
                found.Add(path, $"la propiedad \"{property.Name}\" está repetida.");
                fits = false;
            }
        }

        return fits;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsName(string? name) =>
        name is { Length: > 0 and <= MaxNameLength }
        && IsLowerOrDigit(name[0])
        && name.All(static character => IsLowerOrDigit(character) || character == '-');

    private static bool IsLowerOrDigit(char character) => character is (>= 'a' and <= 'z') or (>= '0' and <= '9');

    /// <summary>
    /// Why <paramref name="label"/> is not a header or a title; null when it is. A label that starts like a formula (<c>=</c>, <c>+</c>, <c>-</c>,
    /// <c>@</c>) is rejected so a spreadsheet that opens the file never runs it (OWASP CSV injection).
    /// </summary>
    private static string? LabelProblem(string? label, int maxLength) =>
        label is null || label.Length is 0 || label.Length > maxLength || label.Trim() != label
            ? $"debe ser un texto de 1 a {maxLength} caracteres sin espacios al inicio ni al final."
            : label.Any(char.IsControl)
                ? "no puede tener saltos de línea, tabuladores ni otros caracteres de control."
                : label[0] is '=' or '+' or '-' or '@'
                    ? "no puede empezar con =, +, - ni @."
                    : null;

    private sealed class Problems
    {
        public List<string> List { get; } = [];

        public void Add(string path, string problem)
        {
            if (List.Count < MaxProblems)
            {
                List.Add($"{path}: {problem}");
            }
        }
    }
}
