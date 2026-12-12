namespace Jornada.ArchitectureTests.Rules;

/// <summary>
/// An entity that a <c>DbContext</c> maps with <c>ToSqlQuery</c>, <c>ToFunction</c> or a stored procedure, accepted after review.
/// </summary>
/// <param name="Context">Full name of the <c>DbContext</c> class.</param>
/// <param name="Entity">Display name of the entity type (its class name), or, for <see cref="ReviewedQueryMappings.Translation"/>, the model name of the database function
/// (<c>IDbFunction.ModelName</c>, unique in the model: for a CLR method it carries the type, the method and its parameters, so one overload never excuses another; the
/// message of rule 3 prints it).</param>
/// <param name="Kind">One of <see cref="ReviewedQueryMappings.ToSqlQuery"/>, <see cref="ReviewedQueryMappings.ToFunction"/>, <see cref="ReviewedQueryMappings.InsertStoredProcedure"/>,
/// <see cref="ReviewedQueryMappings.UpdateStoredProcedure"/> or <see cref="ReviewedQueryMappings.DeleteStoredProcedure"/>.</param>
/// <param name="Reason">Why it is safe: the SQL behind it reads only the schema of the module (and who reviewed it).</param>
internal sealed record ReviewedQueryMapping(string Context, string Entity, string Kind, string Reason);

/// <summary>
/// The reviewed list for rule 3 (05 §3.4): the only entities that may be mapped with <c>ToSqlQuery</c>, <c>ToFunction</c> or a stored procedure.
/// Rule 3 reads the schema of every mapped table and view, but the SQL behind a raw query, a database function or a stored procedure cannot be
/// compared with the schema of the module, so each one is reviewed by a person and listed here, with the reason, in the PR that adds it.
/// It is empty today: no module has a <c>DbContext</c> yet (each block adds its own on <c>TenantDbContext</c>, BLK-F0-004). Keep it minimal: an entry that no longer matches a mapping is
/// harmless, but remove it.
/// </summary>
internal static class ReviewedQueryMappings
{
    /// <summary>Kind of a mapping made with <c>ToSqlQuery</c>.</summary>
    public const string ToSqlQuery = "ToSqlQuery";

    /// <summary>Kind of a mapping made with <c>ToFunction</c>.</summary>
    public const string ToFunction = "ToFunction";

    /// <summary>Kind of a mapping with an insert stored procedure.</summary>
    public const string InsertStoredProcedure = "InsertStoredProcedure";

    /// <summary>Kind of a mapping with an update stored procedure.</summary>
    public const string UpdateStoredProcedure = "UpdateStoredProcedure";

    /// <summary>Kind of a mapping with a delete stored procedure.</summary>
    public const string DeleteStoredProcedure = "DeleteStoredProcedure";

    /// <summary>Kind of a database function declared with <c>HasTranslation</c> (the entry names the function by its model name, not an entity).</summary>
    public const string Translation = "Translation";

    /// <summary>The entities reviewed and accepted in the real solution (none yet).</summary>
    public static IReadOnlyList<ReviewedQueryMapping> Official { get; } = [];
}
