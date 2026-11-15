using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxClean.Infrastructure;

/// <summary>
/// A *Reader class: the one place where raw SQL is allowed (rule 5). The raw calls take the shapes that move code out of the method:
/// an async method (the compiler makes a state machine), a lambda (a closure class) and a nested type written by hand
/// (<c>FxCleanReader+Batch</c>). The rule must treat all of them as made by the Reader.
/// </summary>
internal sealed class FxCleanReader
{
    public static async Task<int> TouchAsync(DbContext context, CancellationToken cancellationToken)
    {
        await Task.Yield();
        return await context.Database.ExecuteSqlRawAsync("SELECT 1", cancellationToken);
    }

    public static Func<int> Deferred(DbContext context) => () => context.Database.ExecuteSqlRaw("SELECT 2");

    internal static class Batch
    {
        public static int Run(DbContext context) => context.Database.ExecuteSqlRaw("SELECT 3");
    }
}
