using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The allowlist projection of the diagnosis of SQL Server (SEC-006 and TST-066, #606): only numbers, times and identifiers leave the process. The raw
/// events, XML, plans, texts of batches and messages of errors can carry the batch that signs the procedures of retention with its random password
/// (RetentionProceduresReader.CreateAndSign), so they are read in memory, projected to named fields, and every cell that is not a number, a time, a
/// hexadecimal code or an identifier is replaced by <see cref="Omitted"/> (the evidence is left out, never the raw text written).
/// </summary>
public static partial class SqlDiagnostics
{
    /// <summary>What a cell that the allowlist refuses becomes.</summary>
    public const string Omitted = "[omitted]";

    /// <summary>A number (or a version), a hexadecimal code of up to 16 digits, a UTC time or an identifier of up to 128 characters: nothing else.</summary>
    [GeneratedRegex(@"^(-?\d+(\.\d+)*|0x[0-9A-Fa-f]{1,16}|\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?Z|[A-Za-z_][A-Za-z0-9_]{0,127})$")]
    private static partial Regex Allowed();

    /// <summary>The method of a frame of an async state machine (<c>&lt;RunAsync&gt;d__5</c>).</summary>
    [GeneratedRegex(@"<(\w+)>")]
    private static partial Regex StateMachineMethod();

    /// <summary>A cell of the projection: the value if the allowlist takes it, empty if null, <see cref="Omitted"/> otherwise.</summary>
    public static string Cell(object? value)
    {
        var text = value switch
        {
            null or DBNull => string.Empty,
            DateTime time => time.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            DateTimeOffset time => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };
        return text.Length == 0 || Allowed().IsMatch(text) ? text : Omitted;
    }

    /// <summary>
    /// A table of tab-separated cells, each one through <see cref="Cell"/>, with the count of the omitted ones and, if the read stopped at a limit, a
    /// line that says the table is partial and which limit stopped it (rows, bytes or time).
    /// </summary>
    public static string Table(IReadOnlyList<string> columns, IEnumerable<object?[]> rows, string? truncated = null)
    {
        var text = new StringBuilder().AppendJoin('\t', columns.Select(Cell)).AppendLine();
        var omitted = 0;
        foreach (var row in rows)
        {
            var cells = row.Select(Cell).ToList();
            omitted += cells.Count(static cell => cell == Omitted);
            text.AppendJoin('\t', cells).AppendLine();
        }

        if (omitted > 0)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"cells omitted by the allowlist: {omitted}");
        }

        return truncated is null ? text.ToString() : text.AppendLine(CultureInfo.InvariantCulture, $"partial: truncated by {Cell(truncated)}").ToString();
    }

    /// <summary>
    /// A point where a test of the diagnosis makes it fail on purpose (only in the flow of that test: an <see cref="AsyncLocal{T}"/>), to prove that a
    /// diagnosis that fails keeps the result of the test and the teardown. Null outside those tests.
    /// </summary>
    public static readonly AsyncLocal<Func<string, Exception?>?> Fault = new();

    /// <summary>Throws the exception that <see cref="Fault"/> gives for <paramref name="point"/>, if any.</summary>
    public static void Inject(string point)
    {
        if (Fault.Value?.Invoke(point) is { } exception)
        {
            throw exception;
        }
    }

    /// <summary>Every error of a <see cref="SqlException"/> (number, state, class and line in its batch), never its message.</summary>
    public static string Describe(SqlException exception) =>
        string.Join("; ", exception.Errors.Cast<SqlError>().Select(static error =>
            $"Number={Cell(error.Number)} State={Cell(error.State)} Class={Cell(error.Class)} Line={Cell(error.LineNumber)}"));

    /// <summary>What a failed diagnostic query leaves: the type and, for SQL Server, the numbers of its errors, never its message.</summary>
    public static string Failure(Exception exception) =>
        $"diagnostic query failed: {Cell(exception.GetType().Name)} {(exception is SqlException sql ? Describe(sql) : string.Empty)}";

    /// <summary><c>Type.Method</c> of a frame of our code, without the names that the compiler gives to async methods.</summary>
    public static string Frame(System.Reflection.MethodBase? method)
    {
        var type = method?.DeclaringType;
        if (type is null)
        {
            return string.Empty;
        }

        var outer = type.DeclaringType is { } declaring && type.Name.StartsWith('<') ? declaring : type;
        var name = StateMachineMethod().Match(type.Name) is { Success: true } match ? match.Groups[1].Value : method!.Name;
        return Cell($"{outer.Name}_{name}");
    }

    /// <summary>Runs a query that selects only numbers and identifiers and returns its rows through the allowlist; never throws.</summary>
    public static async Task<string> QueryAsync(
        string connectionString, string sql, CancellationToken cancellationToken, Func<object?[], object?[]>? project = null, IReadOnlyList<string>? columns = null)
    {
        try
        {
            var (read, rows, truncated) = await ReadAsync(connectionString, sql, cancellationToken, project);
            return Table(columns ?? read, rows, truncated);
        }
#pragma warning disable CA1031 // A diagnosis that fails must not fail the suite or a test.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return Failure(exception) + Environment.NewLine;
        }
    }

    /// <summary>
    /// Reads at most <paramref name="maxRows"/> rows, <paramref name="maxBytes"/> of raw text and 20 s, and projects each row as it comes (<paramref
    /// name="project"/>): a raw row (its XML) lives only while it is projected. Returns which limit stopped the read, if one did: a partial read is said,
    /// never taken for the whole.
    /// </summary>
    public static async Task<(IReadOnlyList<string> Columns, List<object?[]> Rows, string? Truncated)> ReadAsync(
        string connectionString, string sql, CancellationToken cancellationToken, Func<object?[], object?[]>? project = null, int maxRows = 5_000, long maxBytes = 8_000_000)
    {
        Inject("query");
        using var time = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        time.CancelAfter(TimeSpan.FromSeconds(20));
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(time.Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 30;
        var rows = new List<object?[]>();
        var columns = new List<string>();
        var bytes = 0L;
        try
        {
            await using var reader = await command.ExecuteReaderAsync(time.Token);
            columns.AddRange(Enumerable.Range(0, reader.FieldCount).Select(reader.GetName));
            while (await reader.ReadAsync(time.Token))
            {
                if (rows.Count >= maxRows)
                {
                    return (columns, rows, "rows");
                }

                var row = new object?[reader.FieldCount];
                reader.GetValues(row!);
                bytes += row.Sum(static value => value is string text ? text.Length * 2L : 8L);
                if (bytes > maxBytes)
                {
                    return (columns, rows, "bytes");
                }

                rows.Add(project is null ? row : project(row));
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or SqlException && time.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return (columns, rows, "time");
        }

        return (columns, rows, null);
    }

    /// <summary>The columns of <see cref="Event"/>.</summary>
    public static readonly string[] EventColumns =
    [
        "timestamp_utc", "event", "error_number", "severity", "state", "duration", "lock_mode", "database_id", "object_id", "index_id", "blocked_spid",
        "blocked_wait_ms", "blocked_lock_mode", "blocking_spid", "session_id", "tsql_frames", "deadlock_processes",
    ];

    /// <summary>The allowlist fields of one event of Extended Events. The XML (with its input buffers and messages) stays in memory.</summary>
    public static object?[] Event(DateTime timestamp, string name, string xml)
    {
        XElement root;
        try
        {
            root = XElement.Parse(xml);
        }
        catch (System.Xml.XmlException)
        {
            return [timestamp, name, Omitted];
        }

        string? Data(string field, string part = "value") =>
            root.Elements("data").FirstOrDefault(data => (string?)data.Attribute("name") == field)?.Element(part)?.Value;
        XElement? Action(string action) => root.Elements("action").FirstOrDefault(element => (string?)element.Attribute("name") == action)?.Element("value");
        XElement? Process(string role) => Data("blocked_process") is null
            ? null
            : root.Descendants(role).FirstOrDefault()?.Element("process");

        var stack = Action("tsql_stack");
        var frames = stack?.Descendants("frame").ToList() is { Count: > 0 } found
            ? found
            : stack is null || stack.Value.Length == 0 ? [] : TryFragment(stack.Value);
        return
        [
            timestamp, name, Data("error_number"), Data("severity"), Data("state"), Data("duration"), Data("lock_mode", "text"), Data("database_id") ?? Action("database_id")?.Value,
            Data("object_id"), Data("index_id"), (string?)Process("blocked-process")?.Attribute("spid"), (string?)Process("blocked-process")?.Attribute("waittime"),
            ((string?)Process("blocked-process")?.Attribute("lockMode"))?.Replace('-', '_'), (string?)Process("blocking-process")?.Attribute("spid"),
            Action("session_id")?.Value,
            string.Join('_', frames.Select(static frame => $"lvl{(string?)frame.Attribute("level")}line{(string?)frame.Attribute("line")}")),
            name == "xml_deadlock_report" ? root.Descendants("process").Count() : null,
        ];
    }

    private static List<XElement> TryFragment(string text)
    {
        try
        {
            return [.. XElement.Parse($"<frames>{text}</frames>").Descendants("frame")];
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }
    }

    /// <summary>The columns of <see cref="RingBuffer"/>.</summary>
    public static readonly string[] RingBufferColumns = ["ring_buffer_type", "timestamp", "spid", "error", "severity", "state", "error_code", "api_name", "calling_api_name"];

    /// <summary>The allowlist fields of a record of <c>RING_BUFFER_SECURITY_ERROR</c> or <c>RING_BUFFER_EXCEPTION</c>: numbers and API names.</summary>
    public static object?[] RingBuffer(string type, long timestamp, string record)
    {
        try
        {
            var root = XElement.Parse(record);
            var error = root.Element("Error");
            var exception = root.Element("Exception");
            return
            [
                type, timestamp, error?.Element("SPID")?.Value, exception?.Element("Error")?.Value, exception?.Element("Severity")?.Value,
                exception?.Element("State")?.Value, error?.Element("ErrorCode")?.Value, error?.Element("APIName")?.Value, error?.Element("CallingAPIName")?.Value,
            ];
        }
        catch (System.Xml.XmlException)
        {
            return [type, timestamp, Omitted];
        }
    }

    /// <summary>The operators of a plan with the table and index each one reads: no text of the query nor values of its parameters.</summary>
    public static IEnumerable<object?[]> PlanOperators(object? sessionId, string xml)
    {
        XElement root;
        try
        {
            root = XElement.Parse(xml);
        }
        catch (System.Xml.XmlException)
        {
            yield break;
        }

        foreach (var op in root.Descendants().Where(static element => element.Name.LocalName == "RelOp"))
        {
            var target = op.Elements().SelectMany(static child => child.Elements()).FirstOrDefault(static element => element.Name.LocalName == "Object");
            yield return
            [
                sessionId, ((string?)op.Attribute("PhysicalOp"))?.Replace(' ', '_'), ((string?)op.Attribute("LogicalOp"))?.Replace(' ', '_'), ((string?)target?.Attribute("Table"))?.Trim('[', ']'),
                ((string?)target?.Attribute("Index"))?.Trim('[', ']'),
            ];
        }
    }
}
