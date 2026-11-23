using System.Data;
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

    // One member per method, so that each report (and each entry of the list of members of the rule) is pinned by the name of the method that makes the call.

    /// <summary>The synchronous scalar and the asynchronous reader and non-query forms.</summary>
    public static object? Scalar(DbCommand command) => command.ExecuteScalar();

    public static Task<DbDataReader> ReadAsync(DbCommand command, CancellationToken cancellationToken) => command.ExecuteReaderAsync(cancellationToken);

    public static Task<int> RunAsync(DbCommand command, CancellationToken cancellationToken) => command.ExecuteNonQueryAsync(cancellationToken);

    /// <summary>The batch API: the batch of a connection and the command of a batch.</summary>
    public static DbBatch NewBatch(DbConnection connection) => connection.CreateBatch();

    public static DbBatchCommand NewBatchCommand(DbBatch batch) => batch.CreateBatchCommand();

    /// <summary>A data adapter runs the commands it holds: <c>Fill</c> its select command, <c>FillSchema</c> the same for the schema, <c>Update</c> its insert, update and delete commands.</summary>
    public static int FillAll(DbDataAdapter adapter, DataSet set) => adapter.Fill(set);

    public static DataTable[] FillShape(DbDataAdapter adapter, DataSet set) => adapter.FillSchema(set, SchemaType.Source);

    public static int Save(DbDataAdapter adapter, DataSet set) => adapter.Update(set);
}

/// <summary>
/// The reviewed place (05 §3.4 rule 5): the same hand-written ADO.NET as <see cref="AdoRawCaller.CountAsync"/>, inside a class whose name ends in exactly "Reader", in the
/// same assembly as the violators. The rule must not report any of its calls.
/// </summary>
internal static class AdoReader
{
    public static async Task<object?> CountAsync(DbConnection connection, string name, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "select count(*) from org.people where name = '" + name + "'";
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}

/// <summary>
/// Not a reviewed place: the name only CONTAINS "Reader" (the exemption is for a class whose name ENDS in it, case sensitive), so the call made here is reported.
/// </summary>
internal static class ThreadReaderHelper
{
    public static int Run(DbCommand command) => command.ExecuteNonQuery();
}

/// <summary>Not a reviewed place either: the name ends in "reader" in lower case, which is not the suffix of the exemption.</summary>
internal static class Datareader
{
    public static int Run(DbCommand command) => command.ExecuteNonQuery();
}

/// <summary>Types that merely have names of the ADO.NET kind: methods called Fill and Update that are not the ones of a data adapter, in the namespaces of ADO.NET and out of them.</summary>
internal static class AdoLookalikes
{
    /// <summary><c>Fill</c> and <c>Update</c> of a type of our own in an ordinary namespace: not reported.</summary>
    public static int Touch(Table table) => table.Fill(1) + table.Update(2);

    /// <summary>
    /// <c>Fill</c>, <c>FillSchema</c> and <c>Update</c> of a type that is in a namespace of ADO.NET (<c>System.Data.*</c>) but is not a data adapter (its name does not end in <c>DataAdapter</c>):
    /// the members are common names, so the namespace alone does not make them hand-written SQL.
    /// </summary>
    public static int TouchInAdoNamespace(System.Data.FxLookalikes.Grid grid) => grid.Fill(1) + grid.FillSchema(2) + grid.Update(3);

    /// <summary>A <c>DataTable</c> and a <c>DataSet</c> have no members named like the ones of an adapter that run SQL: using them is not hand-written SQL.</summary>
    public static int Count(DataSet set) => set.Tables.Count;

    /// <summary>
    /// Types of an ADO.NET namespace whose names only look like a command or an adapter (they contain the word, or end in it in another case) and whose constructors take a string:
    /// the suffix is compared exactly, so none of these builds "a command with its SQL text".
    /// </summary>
    public static int Build(string text) =>
        new System.Data.FxLookalikes.CommandLog(text).Text.Length
        + new System.Data.FxLookalikes.Textcommand(text).Text.Length
        + new System.Data.FxLookalikes.DataAdapterInfo(text).Text.Length
        + new System.Data.FxLookalikes.Textdataadapter(text).Text.Length;
}

/// <summary>A type of our own with members named like the ones of an adapter.</summary>
internal sealed class Table
{
    private int total;

    public int Fill(int rows) => total += rows;

    public int Update(int rows) => total -= rows;
}
