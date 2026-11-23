using System.Data.Common;

namespace Jornada.Modules.FxClean.Infrastructure;

/// <summary>
/// A *Reader class that writes ADO.NET SQL by hand, the reviewed place for it (rule 5): a command created from a connection, its text set and executed (also from an
/// async method, which the compiler moves to a state machine). The rule must not report any of it.
/// </summary>
internal static class FxCleanAdoReader
{
    public static async Task<object?> CountAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}
