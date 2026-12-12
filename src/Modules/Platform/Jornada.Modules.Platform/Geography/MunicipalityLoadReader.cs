using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace Jornada.Modules.Platform.Geography;

/// <summary>
/// The reviewed SQL of the load of <c>plat.Municipality</c> (05 §3.4 rule 5; BLK-F1-010 part 10c-3): the municipalities of the file go first to a
/// temporary table of the connection, as they are read, and once the whole file is read they replace every row of the table in one transaction, so the
/// locator reads the old base or the new one, never half of it. SQL Server checks each boundary before the commit: one that is not a valid
/// <c>geography</c>, or whose envelope spans a hemisphere (a ring in the wrong direction, the complement of the municipality), rolls the whole load back.
/// Every value goes in a typed parameter or through the bulk copy; no text of the file reaches the SQL.
/// </summary>
internal sealed partial class MunicipalityLoadReader : IAsyncDisposable
{
    private const string Staging = "#MunicipalityLoad";

    // The spatial types of SQL Server run in its CLR: what they refuse is the error of a user-defined routine, with the number of the spatial library
    // (24000 to 24999) at the start of the message of its .NET exception.
    private const int ClrRoutineError = 6522;

    private const string CreateStaging = """
        CREATE TABLE #MunicipalityLoad (
            Code char(5) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
            StateCode char(2) COLLATE Latin1_General_100_BIN2 NOT NULL,
            Name nvarchar(150) NOT NULL,
            StateAbbrev varchar(8) NOT NULL,
            TimeZone varchar(64) NOT NULL,
            Boundary varbinary(max) NOT NULL);
        """;

    // MakeValid: what is valid on the plane (GeometryFixer) may not be on the ellipsoid of geography, where the edges are arcs.
    private const string Replace = """
        DELETE FROM plat.Municipality;
        INSERT INTO plat.Municipality (Code, StateCode, Name, StateAbbrev, TimeZone, Boundary)
        SELECT Code, StateCode, Name, StateAbbrev, TimeZone, geography::STGeomFromWKB(Boundary, 4326).MakeValid()
        FROM #MunicipalityLoad;
        """;

    private const string FirstWrongBoundary = """
        SELECT TOP (1) Code FROM plat.Municipality
        WHERE Boundary.STIsValid() = 0 OR Boundary.STIsEmpty() = 1 OR Boundary.EnvelopeAngle() >= 90
        ORDER BY Code;
        """;

    private readonly SqlConnection connection;

    private MunicipalityLoadReader(SqlConnection connection) => this.connection = connection;

    /// <summary>Whether <c>plat.Municipality</c> has no row (the first deployment).</summary>
    /// <param name="connectionString">The connection of the worker.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static async Task<bool> IsEmptyAsync(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(connectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var command = new SqlCommand("SELECT CASE WHEN EXISTS (SELECT 1 FROM plat.Municipality) THEN 0 ELSE 1 END;", connection);
            await using (command.ConfigureAwait(false))
            {
                return (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))! == 1;
            }
        }
    }

    /// <summary>Opens the connection of the load and its temporary table, which lives as long as the connection.</summary>
    /// <param name="connectionString">The connection of the worker (<c>jornada_worker_role</c>: DELETE and INSERT on the table, 060_platform.sql).</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    public static async Task<MunicipalityLoadReader> BeginAsync(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var command = new SqlCommand(CreateStaging, connection);
            await using (command.ConfigureAwait(false))
            {
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            return new MunicipalityLoadReader(connection);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Adds municipalities of the file to the temporary table. A code already there is a <see cref="SqlException"/> of its key.</summary>
    /// <param name="rows">The municipalities read since the last call.</param>
    /// <param name="cancellationToken">Cancels the copy.</param>
    public async Task AddAsync(IReadOnlyCollection<MunicipalityRow> rows, CancellationToken cancellationToken)
    {
        using var table = new DataTable { Locale = CultureInfo.InvariantCulture };
        table.Columns.Add("Code", typeof(string));
        table.Columns.Add("StateCode", typeof(string));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("StateAbbrev", typeof(string));
        table.Columns.Add("TimeZone", typeof(string));
        table.Columns.Add("Boundary", typeof(byte[]));
        foreach (var row in rows)
        {
            table.Rows.Add(row.Code, row.StateCode, row.Name, row.StateAbbrev, row.TimeZone, row.Boundary);
        }

        using var bulk = new SqlBulkCopy(connection) { DestinationTableName = Staging, BulkCopyTimeout = 300 };
        foreach (DataColumn column in table.Columns)
        {
            bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        }

        await bulk.WriteToServerAsync(table, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Every row of <c>plat.Municipality</c> out and the ones of the temporary table in, in one transaction, and the check of each boundary before the
    /// commit. A boundary that SQL Server refuses (an error of its spatial library) or that fails the check rolls everything back.
    /// </summary>
    /// <param name="cancellationToken">Cancels the replacement; nothing is committed.</param>
    /// <returns>Null once committed; otherwise why the load was rolled back, with the code of the municipality when there is one.</returns>
    public async Task<string?> ReplaceAsync(CancellationToken cancellationToken)
    {
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            try
            {
                var replace = new SqlCommand(Replace, connection, transaction) { CommandTimeout = 600 };
                await using (replace.ConfigureAwait(false))
                {
                    await replace.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch (SqlException exception) when (exception.Number is ClrRoutineError or (>= 24000 and <= 24999))
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);

                // Only the numbers: the rest of the message of the spatial library may quote the input.
                var spatial = SpatialError().Match(exception.Message) is { Success: true } match ? $", {match.Groups[1].Value}" : string.Empty;
                return string.Create(CultureInfo.InvariantCulture, $"SQL Server refused a boundary as a geography (error {exception.Number}{spatial}).");
            }

            var check = new SqlCommand(FirstWrongBoundary, connection, transaction) { CommandTimeout = 600 };
            await using (check.ConfigureAwait(false))
            {
                if (await check.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string code)
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return $"the boundary of the municipality {code} is not a valid geography of less than a hemisphere.";
                }
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => connection.DisposeAsync();

    [GeneratedRegex(@"\b(24[0-9]{3}):", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SpatialError();
}
