namespace Jornada.Infrastructure.Persistence;

/// <summary>The connection string of the application database (<c>ConnectionStrings:Sql</c>), read on first use: a host that never touches the database starts without one.</summary>
public sealed class SqlConnectionStringSource(Func<string> read)
{
    private readonly Func<string> _read = read ?? throw new ArgumentNullException(nameof(read));

    /// <summary>The connection string; throws when none is configured.</summary>
    public string Get() => _read();
}
