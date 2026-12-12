using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxR3Split;

/// <summary>
/// Violates rule 3 without a primary table in another schema: every primary table is in the schema of the module, and the foreign schema ("org",
/// owned by another module) is reached through the second fragment of a split entity, the second fragment of a split view and the history table of a
/// temporal table.
/// </summary>
internal sealed class FxR3SplitDbContext(DbContextOptions<FxR3SplitDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<OwnRow>().ToTable("own_rows", FxR3SplitModule.Schema);

        // Temporal table in the schema of the module, history table in the schema of another module. These are the annotations that
        // IsTemporal(history => history.UseHistoryTable(name, schema)) of the SQL Server provider writes (the provider's convention adds the period
        // columns); they are written by name so that the fixture does not reference the provider (see the project file).
        modelBuilder.Entity<TemporalRow>()
            .ToTable("temporal_rows", FxR3SplitModule.Schema)
            .HasAnnotation("SqlServer:IsTemporal", true)
            .HasAnnotation("SqlServer:TemporalHistoryTableName", "temporal_rows_history")
            .HasAnnotation("SqlServer:TemporalHistoryTableSchema", "org");

        // One entity on two tables: the second one is in another schema.
        modelBuilder.Entity<SplitRow>()
            .ToTable("split_rows", FxR3SplitModule.Schema)
            .SplitToTable("split_rows_extra", "org", table => table.Property(row => row.Extra));

        // One entity on two views: the second one is in another schema.
        modelBuilder.Entity<ViewSplitRow>()
            .ToView("view_rows", FxR3SplitModule.Schema)
            .SplitToView("view_rows_extra", "org", view => view.Property(row => row.Extra));
    }
}

internal sealed class OwnRow
{
    public int Id { get; set; }
}

internal sealed class TemporalRow
{
    public int Id { get; set; }
}

internal sealed class SplitRow
{
    public int Id { get; set; }

    public string? Name { get; set; }

    public string? Extra { get; set; }
}

internal sealed class ViewSplitRow
{
    public int Id { get; set; }

    public string? Name { get; set; }

    public string? Extra { get; set; }
}
