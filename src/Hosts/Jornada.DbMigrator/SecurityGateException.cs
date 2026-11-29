namespace Jornada.DbMigrator;

/// <summary>The database left the migrator with a hole in its security (SEC-002, 06 §4.3, §5.1): the deployment must fail.</summary>
public sealed class SecurityGateException : Exception
{
    /// <summary>Creates the exception.</summary>
    public SecurityGateException()
        : this([], [], [])
    {
    }

    /// <summary>Creates the exception.</summary>
    public SecurityGateException(string message)
        : base(message)
    {
        Uncovered = [];
        UnlistedExempt = [];
        Unclassified = [];
    }

    /// <summary>Creates the exception.</summary>
    public SecurityGateException(string message, Exception innerException)
        : base(message, innerException)
    {
        Uncovered = [];
        UnlistedExempt = [];
        Unclassified = [];
    }

    /// <summary>Creates the exception with the tables the gates found.</summary>
    /// <param name="uncovered">Tables with <c>TenantId</c> outside the exempt schemas without the filter and the three block predicates.</param>
    /// <param name="unlistedExempt">Tables with <c>TenantId</c> in the exempt schemas that 06 §4.2 does not list.</param>
    /// <param name="unclassified">Tables of the business schemas that <c>db/security/table-classes.json</c> does not classify (no permission was given to them).</param>
    public SecurityGateException(IReadOnlyList<string> uncovered, IReadOnlyList<string> unlistedExempt, IReadOnlyList<string> unclassified)
        : base(Describe(uncovered, unlistedExempt, unclassified))
    {
        Uncovered = uncovered;
        UnlistedExempt = unlistedExempt;
        Unclassified = unclassified;
    }

    /// <summary>Tables with <c>TenantId</c> outside the exempt schemas without the filter and the three block predicates.</summary>
    public IReadOnlyList<string> Uncovered { get; }

    /// <summary>Tables with <c>TenantId</c> in the exempt schemas that 06 §4.2 does not list.</summary>
    public IReadOnlyList<string> UnlistedExempt { get; }

    /// <summary>Tables of the business schemas that <c>table-classes.json</c> does not classify.</summary>
    public IReadOnlyList<string> Unclassified { get; }

    private static string Describe(IReadOnlyList<string> uncovered, IReadOnlyList<string> unlistedExempt, IReadOnlyList<string> unclassified) =>
        "The security gate of the migrator failed (SEC-002, 06 §4.3, §5.1). "
        + (uncovered.Count > 0 ? $"Without the filter and the three block predicates of row-level security: {string.Join(", ", uncovered)}. " : string.Empty)
        + (unlistedExempt.Count > 0
            ? $"With TenantId in an exempt schema but not listed in 06 §4.2 (justify it there or move it out): {string.Join(", ", unlistedExempt)}. "
            : string.Empty)
        + (unclassified.Count > 0
            ? $"Not classified in db/security/table-classes.json (06 §5.1; they got no permission): {string.Join(", ", unclassified)}."
            : string.Empty);
}
