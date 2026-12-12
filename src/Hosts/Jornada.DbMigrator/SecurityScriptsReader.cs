using System.Reflection;
using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// Runs the idempotent scripts of <c>db/security</c> (05 §4.2, 06 §4.1), embedded in this assembly, in the order of their names and in ONE transaction: either
/// the whole security of the database is regenerated, or nothing changes. Each script is one batch (no <c>GO</c>): a script that needs several statements
/// that must be alone in a batch uses <c>EXEC</c> for them, as <c>010_rls.sql</c> does.
/// </summary>
/// <remarks>
/// Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes. It reads the scripts from the assembly
/// and runs their text as it is; the scripts themselves are the reviewed SQL.
/// </remarks>
internal static class SecurityScriptsReader
{
    private const string Prefix = "db/security/";

    /// <summary>The names of the embedded scripts, in the order they run.</summary>
    public static IReadOnlyList<string> ScriptNames { get; } =
    [
        .. typeof(SecurityScriptsReader).Assembly.GetManifestResourceNames()
            .Where(static name => name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>The text of an embedded script.</summary>
    public static string Read(string name)
    {
        using var stream = typeof(SecurityScriptsReader).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The script {name} is not embedded in {Assembly.GetExecutingAssembly().GetName().Name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Runs every script, then the generated permissions and triggers, in one transaction on an open connection.</summary>
    /// <param name="connection">An open connection of the migrator.</param>
    /// <param name="generated">The script of <see cref="PermissionScriptBuilder"/> (empty when no classified table exists).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The number of embedded scripts that ran.</returns>
    public static async Task<int> ApplyAsync(SqlConnection connection, string generated, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (ScriptNames.Count == 0)
        {
            throw new InvalidOperationException("No db/security script is embedded: the migrator would deploy a database without row-level security.");
        }

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var name in ScriptNames)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = 300;
            command.CommandText = Read(name);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(generated))
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = 300;
            command.CommandText = generated;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return ScriptNames.Count;
    }
}
