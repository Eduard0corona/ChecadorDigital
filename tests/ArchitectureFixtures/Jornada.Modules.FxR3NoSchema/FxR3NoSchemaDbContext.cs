using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxR3NoSchema;

/// <summary>A DbContext whose module declares no schema: the rule has nothing to compare it with.</summary>
internal sealed class FxR3NoSchemaDbContext(DbContextOptions<FxR3NoSchemaDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Row>().ToTable("rows", "fxr3n");
    }
}

internal sealed class Row
{
    public int Id { get; set; }
}
