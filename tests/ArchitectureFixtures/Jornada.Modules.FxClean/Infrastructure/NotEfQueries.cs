namespace Jornada.Modules.FxClean.Infrastructure;

/// <summary>
/// A type of our own whose methods are named like the raw SQL methods of EF Core (<c>FromSqlRaw</c>, <c>ExecuteSqlRaw</c>): rule 5 recognises those by the namespace of the
/// type that declares them (<c>Microsoft.EntityFrameworkCore</c>), not by the name of the method, so calling these is not raw SQL and must not be reported.
/// </summary>
internal static class NotEfQueries
{
    public static string FromSqlRaw(string text) => text;

    public static int ExecuteSqlRaw(string text) => text.Length;
}

/// <summary>Calls the look-alikes from a class that is not a *Reader.</summary>
internal static class NotEfCaller
{
    public static int Run() => NotEfQueries.ExecuteSqlRaw(NotEfQueries.FromSqlRaw("not sql"));
}
