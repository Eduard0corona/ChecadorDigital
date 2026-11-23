using System.Data;
using Microsoft.Data.SqlClient;

namespace Jornada.Modules.FxR5Provider;

/// <summary>Violates rule 5 with a provider of ADO.NET (the namespace Microsoft.Data.SqlClient): each way of putting SQL text in, or of running it, in a method of its own. Not a *Reader class.</summary>
internal static class ProviderCaller
{
    /// <summary>The text goes in through the constructor: no <c>CommandText</c> is ever set and no <c>Execute*</c> is called here.</summary>
    public static SqlCommand CommandFromText(string userText, SqlConnection connection) =>
        new("select * from org.people where name = '" + userText + "'", connection);

    public static SqlCommand CommandFromTextOnly(string userText) => new("select * from org.people where name = '" + userText + "'");

    public static SqlDataAdapter AdapterFromText(string userText, SqlConnection connection) =>
        new("select * from org.people where name = '" + userText + "'", connection);

    public static SqlDataAdapter AdapterFromTextAndConnectionString(string userText, string connectionString) =>
        new("select * from org.people where name = '" + userText + "'", connectionString);

    /// <summary>The setter of <c>CommandText</c> of the provider command.</summary>
    public static void SetText(SqlCommand command, string sql) => command.CommandText = sql;

    /// <summary>The asynchronous programming model: running a command without any of the other members of the list.</summary>
    public static IAsyncResult BeginReader(SqlCommand command) => command.BeginExecuteReader();

    public static IAsyncResult BeginNonQuery(SqlCommand command) => command.BeginExecuteNonQuery();

    public static IAsyncResult BeginXmlReader(SqlCommand command) => command.BeginExecuteXmlReader();

    public static void EndAll(SqlCommand command, IAsyncResult result)
    {
        using var reader = command.EndExecuteReader(result);
        command.EndExecuteNonQuery(result);
        command.EndExecuteXmlReader(result).Dispose();
    }

    /// <summary>The XML reader, which only the provider command has, in its synchronous and asynchronous forms.</summary>
    public static System.Xml.XmlReader Xml(SqlCommand command) => command.ExecuteXmlReader();

    public static Task<System.Xml.XmlReader> XmlAsync(SqlCommand command, CancellationToken cancellationToken) => command.ExecuteXmlReaderAsync(cancellationToken);

    /// <summary>A data adapter built elsewhere, run here: <c>Fill</c> is declared in <c>DbDataAdapter</c>, the base class of the provider adapter.</summary>
    public static int Fill(SqlDataAdapter adapter, DataSet set) => adapter.Fill(set);

    public static int Save(SqlDataAdapter adapter, DataSet set) => adapter.Update(set);
}

/// <summary>The reviewed place for hand-written SQL (a *Reader class): the same calls are allowed here.</summary>
internal static class ProviderReader
{
    public static SqlCommand CommandFromText(string sql, SqlConnection connection) => new(sql, connection);

    public static SqlDataAdapter AdapterFromText(string sql, SqlConnection connection) => new(sql, connection);

    public static IAsyncResult BeginReader(SqlCommand command) => command.BeginExecuteReader();

    public static System.Xml.XmlReader Xml(SqlCommand command) => command.ExecuteXmlReader();

    public static int Fill(SqlDataAdapter adapter, DataSet set) => adapter.Fill(set);
}

/// <summary>Uses the same provider types without writing SQL: nothing here is hand-written SQL and the rule must not report any of it.</summary>
internal static class ProviderQuiet
{
    /// <summary>A constructor with a connection string is not SQL text (the type is a connection, not a command or an adapter).</summary>
    public static SqlConnection Connect(string connectionString) => new(connectionString);

    /// <summary>A command with no text (the text, if any, is set elsewhere and reported there) and one built from a connection only.</summary>
    public static SqlCommand Empty() => new();

    public static SqlCommand OnConnection(SqlConnection connection) => new(connection);

    /// <summary>An adapter that wraps a command made elsewhere: it takes no SQL text.</summary>
    public static SqlDataAdapter Wrap(SqlCommand command) => new(command);
}
