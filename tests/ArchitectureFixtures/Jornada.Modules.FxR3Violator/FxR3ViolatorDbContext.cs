using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxR3Violator;

/// <summary>
/// Violates rule 3: maps a table of the "org" schema (owned by another module), a table with no schema, a table of the same schema written in capitals ("ORG": schema names
/// are not case sensitive in the default collation of SQL Server, so it is the schema of the other module) and a keyless entity mapped to a view of "org" (a primary view, not
/// a fragment of a split entity).
/// </summary>
internal sealed class FxR3ViolatorDbContext(DbContextOptions<FxR3ViolatorDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<OwnRow>().ToTable("own_rows", FxR3ViolatorModule.Schema);
        modelBuilder.Entity<ForeignSchemaRow>().ToTable("people", "org");
        modelBuilder.Entity<UnscopedRow>().ToTable("unscoped_rows");
        modelBuilder.Entity<UpperSchemaRow>().ToTable("people_upper", "ORG");
        modelBuilder.Entity<ForeignViewRow>().HasNoKey().ToView("people_view", "org");
    }
}

internal sealed class OwnRow
{
    public int Id { get; set; }
}

internal sealed class ForeignSchemaRow
{
    public int Id { get; set; }
}

internal sealed class UnscopedRow
{
    public int Id { get; set; }
}

internal sealed class UpperSchemaRow
{
    public int Id { get; set; }
}

internal sealed class ForeignViewRow
{
    public int Id { get; set; }
}
