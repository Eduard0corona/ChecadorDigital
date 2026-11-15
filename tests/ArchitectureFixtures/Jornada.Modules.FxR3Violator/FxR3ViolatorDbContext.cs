using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxR3Violator;

/// <summary>Violates rule 3: maps a table of the "org" schema (owned by another module) and a table with no schema.</summary>
internal sealed class FxR3ViolatorDbContext(DbContextOptions<FxR3ViolatorDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<OwnRow>().ToTable("own_rows", FxR3ViolatorModule.Schema);
        modelBuilder.Entity<ForeignSchemaRow>().ToTable("people", "org");
        modelBuilder.Entity<UnscopedRow>().ToTable("unscoped_rows");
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
