using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace Jornada.Modules.FxR3Objects;

/// <summary>
/// Violates rule 3 without a single table in another schema: its only entity is in the schema of the module, and the foreign schema ("org", owned by another module)
/// is reached through sequences and database functions that the model declares (also through built-in functions whose name carries the schema).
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

        // "Built-in" only tells EF not to add a schema: it writes the name as given, so a built-in function whose NAME carries a schema calls a function of that schema
        // (the query renders org.fn_people(...)). Three spellings: with a dot, with brackets and a dot, and with brackets only.
        modelBuilder.HasDbFunction(typeof(FxFunctions).GetMethod(nameof(FxFunctions.QualifiedBuiltInFunction))!).HasName("org.fn_people").IsBuiltIn();
        modelBuilder.HasDbFunction(typeof(FxFunctions).GetMethod(nameof(FxFunctions.BracketedQualifiedBuiltInFunction))!).HasName("[org].[fn_other]").IsBuiltIn();
        modelBuilder.HasDbFunction(typeof(FxFunctions).GetMethod(nameof(FxFunctions.BracketedBuiltInFunction))!).HasName("[fn_bracketed]").IsBuiltIn();

        // HasTranslation: the schema of the function is the one of the module, but EF never uses it: it writes the expression the translation returns, here a call
        // to org.fn_translated. The schema cannot be compared with the SQL behind it, so the rule asks for a review.
        modelBuilder.HasDbFunction(typeof(FxFunctions).GetMethod(nameof(FxFunctions.TranslatedFunction), [typeof(int)])!)
            .HasSchema(FxR3ObjectsModule.Schema)
            .HasTranslation(arguments => new SqlFunctionExpression(
                "org", "fn_translated", arguments, nullable: true, argumentsPropagateNullability: arguments.Select(_ => true), typeof(int), typeMapping: null));

        // An overload of the same method: the same store name and schema, its own translation (org.fn_people). A review of the first one must not excuse it.
        modelBuilder.HasDbFunction(typeof(FxFunctions).GetMethod(nameof(FxFunctions.TranslatedFunction), [typeof(string)])!)
            .HasSchema(FxR3ObjectsModule.Schema)
            .HasTranslation(arguments => new SqlFunctionExpression(
                "org", "fn_people", arguments, nullable: true, argumentsPropagateNullability: arguments.Select(_ => true), typeof(int), typeMapping: null));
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

    public static int QualifiedBuiltInFunction(int value) => throw new NotSupportedException("Only mapped, never called.");

    public static int BracketedQualifiedBuiltInFunction(int value) => throw new NotSupportedException("Only mapped, never called.");

    public static int BracketedBuiltInFunction(int value) => throw new NotSupportedException("Only mapped, never called.");

    public static int TranslatedFunction(int value) => throw new NotSupportedException("Only mapped, never called.");

    public static int TranslatedFunction(string value) => throw new NotSupportedException("Only mapped, never called.");
}
