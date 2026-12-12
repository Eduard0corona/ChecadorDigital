using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxR3Generic;

/// <summary>
/// Violates rule 3 through a generic definition: the entity is a type argument, so the table in the schema of another module ("org") exists only in the closed
/// forms of this context, which are not types of the assembly.
/// </summary>
internal sealed class GenericCtx<T>(DbContextOptions<GenericCtx<T>> options) : DbContext(options)
    where T : class
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<T>().ToTable("generic_rows", "org");
    }
}

/// <summary>An abstract generic base: it cannot be instantiated either, and a module has no need of one (a generic base belongs in a building block).</summary>
internal abstract class AbstractGenericCtx<T>(DbContextOptions options) : DbContext(options)
    where T : class
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<T>().ToTable("closed_rows", "org");
    }
}

/// <summary>A closed subclass of the abstract generic base: a type of the module that the rule can build, and whose table is in another schema.</summary>
internal sealed class ClosedCtx(DbContextOptions<ClosedCtx> options) : AbstractGenericCtx<ClosedRow>(options);

internal sealed class GenericRow
{
    public int Id { get; set; }
}

internal sealed class ClosedRow
{
    public int Id { get; set; }
}

/// <summary>How a module registers a closed form of a generic context: the closed type is only ever named like this.</summary>
internal static class GenericContextUse
{
    public static Type Closed => typeof(GenericCtx<GenericRow>);
}
