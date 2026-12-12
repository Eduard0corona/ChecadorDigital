using Microsoft.Extensions.Configuration;

namespace Jornada.Infrastructure.Persistence;

/// <summary>The connection string of the application database (<c>ConnectionStrings:Sql</c>), read on first use: a host that never touches the database starts without one.</summary>
public sealed class SqlConnectionStringSource(Func<string> read)
{
    /// <summary>The configuration key of the connection string of the application database.</summary>
    public const string ConnectionStringName = "Sql";

    private readonly Func<string> _read = read ?? throw new ArgumentNullException(nameof(read));

    /// <summary>The connection string; throws when none is configured.</summary>
    public string Get() => _read();

    /// <summary>The connection string <c>ConnectionStrings:Sql</c> of <paramref name="configuration"/>, read on first use.</summary>
    /// <param name="configuration">The configuration of the host.</param>
    public static SqlConnectionStringSource FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new SqlConnectionStringSource(() =>
            configuration.GetConnectionString(ConnectionStringName) is { Length: > 0 } connectionString
                ? connectionString
                : throw new InvalidOperationException($"The connection string 'ConnectionStrings:{ConnectionStringName}' is not configured."));
    }
}
