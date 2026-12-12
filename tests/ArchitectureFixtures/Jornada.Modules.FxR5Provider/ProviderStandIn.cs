using System.Data;
using System.Data.Common;
using System.Xml;

// The namespace is the one of the real provider on purpose: rule 5 recognises ADO.NET by the namespace (System.Data*, Microsoft.Data*) of the type that declares the member,
// and the real package cannot be referenced by a fixture (see the project file).
namespace Microsoft.Data.SqlClient;

/// <summary>A local stand-in for <c>SqlConnection</c>. Never executed.</summary>
internal sealed class SqlConnection(string connectionString)
{
    public string ConnectionString { get; } = connectionString;
}

/// <summary>A local stand-in for <c>SqlCommand</c>, with the shape that matters to the rule: constructors that take the text, <c>CommandText</c>, the begin/end forms and <c>ExecuteXmlReader</c>. Never executed.</summary>
internal sealed class SqlCommand
{
    // The constructors write the field, not the property: a call to set_CommandText made by the stand-in itself would be reported as a use of ADO.NET.
    private string commandText = string.Empty;

    public SqlCommand()
    {
    }

    public SqlCommand(string cmdText) => commandText = cmdText;

    public SqlCommand(string cmdText, SqlConnection connection)
    {
        commandText = cmdText;
        Connection = connection;
    }

    public SqlCommand(SqlConnection connection) => Connection = connection;

    public string CommandText
    {
        get => commandText;
        set => commandText = value;
    }

    public SqlConnection? Connection { get; set; }

    public IAsyncResult BeginExecuteReader() => throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");

    public IAsyncResult BeginExecuteNonQuery() => throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");

    public IAsyncResult BeginExecuteXmlReader() => throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");

    public DbDataReader EndExecuteReader(IAsyncResult result) => throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");

    public int EndExecuteNonQuery(IAsyncResult result) => throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");

    public XmlReader EndExecuteXmlReader(IAsyncResult result) => throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");

    public XmlReader ExecuteXmlReader() => throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");

    public Task<XmlReader> ExecuteXmlReaderAsync(CancellationToken cancellationToken) => throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");
}

/// <summary>A local stand-in for <c>SqlDataAdapter</c>: a <c>DbDataAdapter</c> (it inherits <c>Fill</c> and <c>Update</c> from it, like the real one) built with the text of its select command. Never executed.</summary>
internal sealed class SqlDataAdapter : DbDataAdapter
{
    public SqlDataAdapter(string selectCommandText, SqlConnection selectConnection)
    {
        SelectText = selectCommandText;
        Connection = selectConnection;
    }

    public SqlDataAdapter(string selectCommandText, string selectConnectionString)
    {
        SelectText = selectCommandText;
        ConnectionText = selectConnectionString;
    }

    public SqlDataAdapter(SqlCommand selectCommand) => Command = selectCommand;

    public string? SelectText { get; }

    public SqlConnection? Connection { get; }

    public string? ConnectionText { get; }

    public SqlCommand? Command { get; }
}
