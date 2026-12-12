using System.Reflection;
using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// Runs the idempotent seeds of <c>db/seed</c> (06 §9.1, §9.2: the global catalogues, merged by their code, never with <c>HasData</c>), embedded in this
/// assembly, in the order of their paths and in ONE transaction, last in the run: after the security and the gates, so a database that does not pass them
/// is never seeded. Each script is one batch (no <c>GO</c>).
/// </summary>
/// <remarks>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes.</remarks>
internal static class SeedScriptsReader
{
    private const string Prefix = "db/seed/";

    /// <summary>The names of the embedded seeds (<c>db/seed/plat/010_….sql</c>), in the order they run.</summary>
    public static IReadOnlyList<string> ScriptNames { get; } =
    [
        .. typeof(SeedScriptsReader).Assembly.GetManifestResourceNames()
            .Where(static name => name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>The text of an embedded seed.</summary>
    public static string Read(string name)
    {
        using var stream = typeof(SeedScriptsReader).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The seed {name} is not embedded in {Assembly.GetExecutingAssembly().GetName().Name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Runs every seed in one transaction on an open connection.</summary>
    /// <param name="connection">An open connection of the migrator.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The number of seeds that ran.</returns>
    public static async Task<int> ApplyAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var name in ScriptNames)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = 300;
            command.CommandText = Read(name);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return ScriptNames.Count;
    }
}
