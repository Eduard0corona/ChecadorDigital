using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(Jornada.IntegrationTests.Support.SqlServerFixture))]

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// One SQL Server 2022 container for the whole assembly (Testcontainers), with a new empty database per test, so tests run in parallel without seeing each
/// other's rows. The cumulative update is pinned and is the one of compose.yaml (change both together).
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    /// <summary>The image: SQL Server 2022, the cumulative update of compose.yaml.</summary>
    public const string Image = "mcr.microsoft.com/mssql/server:2022-CU28-ubuntu-22.04";

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image).Build();

    /// <summary>Creates a new empty database and returns its connection string (as the administrator of the container: row-level security applies to it too).</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var name = "jornada_" + Guid.NewGuid().ToString("N");
        await using (var connection = new SqlConnection(_container.GetConnectionString()))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE [{name}];";
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        return new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = name }.ConnectionString;
    }

    /// <summary>Where the server audit writes (a folder of the container that SQL Server can write).</summary>
    public const string AuditPath = "/var/opt/mssql/data/";

    /// <summary>
    /// Starts the container and creates the server audit <c>JornadaAudit</c>, as the administrator of a SQL Server does: the migrator only adds to it the
    /// database audit specification of the append-only tables (Azure SQL Database configures its audit through the infrastructure as code).
    /// </summary>
    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var connection = new SqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE SERVER AUDIT JornadaAudit TO FILE (FILEPATH = '{AuditPath}'); ALTER SERVER AUDIT JornadaAudit WITH (STATE = ON);";
        await command.ExecuteNonQueryAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
