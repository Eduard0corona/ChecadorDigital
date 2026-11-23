using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxR5Violator;

/// <summary>Violates rule 5: raw SQL outside a *Reader class.</summary>
internal static class RawSqlCaller
{
#pragma warning disable RS0030 // Fixture de la regla 5: debe llamar FromSqlRaw (prohibido) para que la prueba de arquitectura lo vea.
    public static IQueryable<AuditRow> FromRaw(DbContext context, string sql) => context.Set<AuditRow>().FromSqlRaw(sql);
#pragma warning restore RS0030

    public static int ExecuteRaw(DbContext context, string sql) => context.Database.ExecuteSqlRaw(sql);

    public static List<int> QueryRaw(DbContext context, string sql) => context.Database.SqlQueryRaw<int>(sql).ToList();

    /// <summary>The raw call sits in a lambda: the compiler moves it to a closure class, and the rule must still see it.</summary>
    public static Func<int> Deferred(DbContext context, string sql) => () => context.Database.ExecuteSqlRaw(sql);

    /// <summary>The raw call sits in an async method: the compiler moves it to a state machine, and the rule must still see it.</summary>
    public static async Task<int> ExecuteAsync(DbContext context, string sql, CancellationToken cancellationToken)
    {
        await Task.Yield();
        return await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
    }
}

internal sealed class AuditRow
{
    public int Id { get; set; }
}
