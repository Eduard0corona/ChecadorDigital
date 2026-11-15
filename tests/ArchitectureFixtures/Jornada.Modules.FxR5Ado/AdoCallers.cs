using System.Data.Common;

namespace Jornada.Modules.FxR5Ado;

/// <summary>Violates rule 5 with hand-written ADO.NET: a command created from a connection, its text concatenated, executed. Not a *Reader class.</summary>
internal static class AdoRawCaller
{
    /// <summary>The whole path in an async method (the compiler moves it to a state machine, and the rule must still see it).</summary>
    public static async Task<object?> CountAsync(DbConnection connection, string userText, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "select count(*) from org.people where name = '" + userText + "'";
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    /// <summary>A command made somewhere else: the text is set here and the statement is executed here.</summary>
    public static int Run(DbCommand command, string sql)
    {
        command.CommandText = sql;
        return command.ExecuteNonQuery();
    }

    /// <summary>Reads rows through a command that came from somewhere else.</summary>
    public static DbDataReader Read(DbCommand command) => command.ExecuteReader();
}

/// <summary>The reviewed place for hand-written SQL (a *Reader class): the same calls are allowed here.</summary>
internal static class AdoReader
{
    public static async Task<object?> CountAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}
