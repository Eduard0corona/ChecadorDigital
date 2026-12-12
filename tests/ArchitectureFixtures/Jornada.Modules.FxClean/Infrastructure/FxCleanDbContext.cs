using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxClean.Infrastructure;

/// <summary>
/// Maps only the schema of its module (clean for rule 3). It lives in Infrastructure/, so EF Core is allowed here (rule 2 looks at Domain/). Besides the
/// plain tables it uses every form that puts a second store object on an entity, all INSIDE the schema of the module: a split entity, a split view and
/// temporal tables (with the history table in the schema of the module, explicit and by default). Rule 3 reads all of them and must not report any.
/// </summary>
internal sealed class FxCleanDbContext(DbContextOptions<FxCleanDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(FxCleanModule.Schema);
        modelBuilder.Entity<WidgetRow>().ToTable("widgets");
        modelBuilder.Entity<GadgetRow>().ToTable("gadgets", FxCleanModule.Schema);

        // The schema of the module written in capitals and in mixed case: the same schema (names are not case sensitive in the default collation of SQL Server).
        modelBuilder.Entity<UpperRow>().ToTable("upper_rows", "FXCLEAN");
        modelBuilder.Entity<MixedViewRow>().HasNoKey().ToView("mixed_view", "FxClean");

        // The annotations that IsTemporal of the SQL Server provider writes, by name (the fixture does not reference the provider; see the project file).
        modelBuilder.Entity<TemporalRow>()
            .ToTable("temporal_rows", FxCleanModule.Schema)
            .HasAnnotation("SqlServer:IsTemporal", true)
            .HasAnnotation("SqlServer:TemporalHistoryTableName", "temporal_rows_history")
            .HasAnnotation("SqlServer:TemporalHistoryTableSchema", FxCleanModule.Schema);
        modelBuilder.Entity<DefaultHistoryRow>()
            .ToTable("default_history_rows")
            .HasAnnotation("SqlServer:IsTemporal", true);
        modelBuilder.Entity<SplitRow>()
            .ToTable("split_rows", FxCleanModule.Schema)
            .SplitToTable("split_rows_extra", FxCleanModule.Schema, table => table.Property(row => row.Extra));
        modelBuilder.Entity<ViewSplitRow>()
            .ToView("view_rows", FxCleanModule.Schema)
            .SplitToView("view_rows_extra", table => table.Property(row => row.Extra));

        // The objects that no entity maps, inside the schema of the module: sequences (with the schema, and with none, which takes the default schema of the model) and
        // database functions (own schema, default schema, and a built-in function of the server, which names no schema).
        modelBuilder.HasSequence<int>("widget_numbers", FxCleanModule.Schema);
        modelBuilder.HasSequence<int>("gadget_numbers");
        modelBuilder.HasSequence<int>("upper_numbers", "FXCLEAN");
        modelBuilder.HasDbFunction(typeof(FxCleanFunctions).GetMethod(nameof(FxCleanFunctions.Score))!).HasSchema(FxCleanModule.Schema);
        modelBuilder.HasDbFunction(typeof(FxCleanFunctions).GetMethod(nameof(FxCleanFunctions.Rank))!);
        modelBuilder.HasDbFunction(typeof(FxCleanFunctions).GetMethod(nameof(FxCleanFunctions.Upper))!).HasSchema("FXCLEAN");
        modelBuilder.HasDbFunction(typeof(FxCleanFunctions).GetMethod(nameof(FxCleanFunctions.Length))!).HasName("LEN").IsBuiltIn();
        modelBuilder.HasDbFunction(typeof(FxCleanFunctions).GetMethod(nameof(FxCleanFunctions.JsonValue))!).HasName("JSON_VALUE").IsBuiltIn();
    }
}

/// <summary>
/// An abstract, non-generic context (a base for the real one): it cannot be instantiated, so the rule must not try to build it (the concrete subclass is the one that is built
/// and checked). A module may declare one; only a generic definition is reported.
/// </summary>
internal abstract class FxCleanBaseDbContext(DbContextOptions options) : DbContext(options);

/// <summary>CLR methods that the model maps to database functions (they are never called).</summary>
internal static class FxCleanFunctions
{
    public static int Score(int value) => throw new NotSupportedException("Only mapped, never called.");

    public static int Rank(int value) => throw new NotSupportedException("Only mapped, never called.");

    public static int Upper(int value) => throw new NotSupportedException("Only mapped, never called.");

    public static int Length(string value) => throw new NotSupportedException("Only mapped, never called.");

    public static string JsonValue(string json, string path) => throw new NotSupportedException("Only mapped, never called.");
}

internal sealed class WidgetRow
{
    public int Id { get; set; }
}

internal sealed class GadgetRow
{
    public int Id { get; set; }
}

internal sealed class UpperRow
{
    public int Id { get; set; }
}

internal sealed class MixedViewRow
{
    public int Id { get; set; }
}

internal sealed class TemporalRow
{
    public int Id { get; set; }
}

internal sealed class DefaultHistoryRow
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
