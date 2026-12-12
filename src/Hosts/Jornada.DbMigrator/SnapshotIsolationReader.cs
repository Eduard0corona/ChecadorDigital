using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// Allows transactions under <c>SNAPSHOT</c> isolation in the database (05 §11.4: the authority export reads all its facts at one point in time, BLK-F1-029
/// part 29g-2). Azure SQL Database has it on by default, and there this step finds it on and changes nothing; a SQL Server has it off by default (the
/// containers of development and of the tests), and without it every snapshot read fails (error 3952).
/// </summary>
/// <remarks>
/// <para>Outside any transaction: SQL Server refuses <c>ALTER DATABASE</c> inside a user transaction (error 226). Turning it on waits for the transactions
/// open in the database to end, which in a run of the migrator are none of the application's.</para>
/// <para>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes.</para>
/// </remarks>
internal static class SnapshotIsolationReader
{
    // sys.databases.snapshot_isolation_state: 0 off, 1 on, 2 turning off, 3 turning on. Only a database that has it off is changed.
    private const string Sql = """
        IF (SELECT snapshot_isolation_state FROM sys.databases WHERE database_id = DB_ID()) = 0
            ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;
        SELECT snapshot_isolation_state FROM sys.databases WHERE database_id = DB_ID();
        """;

    /// <summary>Turns <c>ALLOW_SNAPSHOT_ISOLATION</c> on when it is off.</summary>
    /// <exception cref="InvalidOperationException">The database is turning it off, so it cannot be on.</exception>
    public static async Task AllowAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = connection.CreateCommand();
        command.CommandText = Sql;
        var state = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        if (state is not (1 or 3))
        {
            throw new InvalidOperationException($"The database does not allow snapshot isolation (snapshot_isolation_state {state}).");
        }
    }
}
