using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>Rows and files of an export for the tests.</summary>
internal static class ExportRows
{
    public static readonly DateTimeZone MexicoCity = JornadaTzdb.Provider["America/Mexico_City"];

    public static readonly DateTimeZone Tijuana = JornadaTzdb.Provider["America/Tijuana"];

    public static ExportFileDefinition File(string dataset, params ExportColumnDefinition[] columns) =>
        new("archivo", dataset, ExportFileFormat.Csv, ',', null, columns);

    public static IAsyncEnumerable<IExportRow> Async(params IExportRow[] rows) => rows.ToAsyncEnumerable();
}

/// <summary>A row with the values of a dictionary; reading a key it lacks fails, so a test sees every value the layout reads.</summary>
internal sealed class DictionaryRow(Dictionary<string, object?> values) : IExportRow
{
    public List<string> Read { get; } = [];

    public object? Value(string key)
    {
        Read.Add(key);
        return values.TryGetValue(key, out var value) ? value : throw new KeyNotFoundException($"The test row has no value for {key}.");
    }
}
