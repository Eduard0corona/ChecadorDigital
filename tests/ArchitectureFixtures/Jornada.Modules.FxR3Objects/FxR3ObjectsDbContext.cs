using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxR3Objects;

/// <summary>
/// Violates rule 3 without a single table in another schema: its only entity is in the schema of the module, and the foreign schema ("org", owned by another module)
/// is reached through sequences and database functions that the model declares.
/// </summary>
internal sealed class FxR3ObjectsDbContext(DbContextOptions<FxR3ObjectsDbContext> options) : DbContext(options)
{
    /// <summary>A function registered by attribute: EF discovers the methods of the context class that carry <c>[DbFunction]</c>.</summary>
    [DbFunction("fn_attribute", "org")]
    public static int AttributeFunction(int value) => throw new NotSupportedException("Only mapped, never called.");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<OwnRow>().ToTable("own_rows", FxR3ObjectsModule.Schema);

        // Sequences: HasSequence is the declaration that UseHiLo(name, schema) and UseSequence(name, schema) add to the model.
        modelBuilder.HasSequence<int>("seq_own", FxR3ObjectsModule.Schema);
        modelBuilder.HasSequence<int>("seq_other", "org");
        modelBuilder.HasSequence<int>("seq_unscoped");

        // Database functions: one in the schema of the module (fine), one in another module's schema, and a built-in function of the server (no schema).
        modelBuilder.HasDbFunction(typeof(FxFunctions).GetMethod(nameof(FxFunctions.OwnSchemaFunction))!).HasSchema(FxR3ObjectsModule.Schema);
        modelBuilder.HasDbFunction(typeof(FxFunctions).GetMethod(nameof(FxFunctions.OtherSchemaFunction))!).HasSchema("org");
        modelBuilder.HasDbFunction(typeof(FxFunctions).GetMethod(nameof(FxFunctions.BuiltInFunction))!).HasName("LEN").IsBuiltIn();
    }
}

internal sealed class OwnRow
{
    public int Id { get; set; }
}

/// <summary>CLR methods that the model maps to database functions (they are never called).</summary>
internal static class FxFunctions
{
    public static int OwnSchemaFunction(int value) => throw new NotSupportedException("Only mapped, never called.");

    public static int OtherSchemaFunction(int value) => throw new NotSupportedException("Only mapped, never called.");

    public static int BuiltInFunction(string value) => throw new NotSupportedException("Only mapped, never called.");
}
