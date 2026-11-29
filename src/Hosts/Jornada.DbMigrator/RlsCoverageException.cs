namespace Jornada.DbMigrator;

/// <summary>The database left the migrator with a hole in row-level security (SEC-002): the deployment must fail.</summary>
public sealed class RlsCoverageException : Exception
{
    /// <summary>Creates the exception.</summary>
    public RlsCoverageException()
        : this([], [])
    {
    }

    /// <summary>Creates the exception.</summary>
    public RlsCoverageException(string message)
        : base(message)
    {
        Uncovered = [];
        UnlistedExempt = [];
    }

    /// <summary>Creates the exception.</summary>
    public RlsCoverageException(string message, Exception innerException)
        : base(message, innerException)
    {
        Uncovered = [];
        UnlistedExempt = [];
    }

    /// <summary>Creates the exception with the tables the gate found.</summary>
    /// <param name="uncovered">Tables with <c>TenantId</c> outside the exempt schemas without the filter and the three block predicates.</param>
    /// <param name="unlistedExempt">Tables with <c>TenantId</c> in the exempt schemas that 06 §4.2 does not list.</param>
    public RlsCoverageException(IReadOnlyList<string> uncovered, IReadOnlyList<string> unlistedExempt)
        : base(Describe(uncovered, unlistedExempt))
    {
        Uncovered = uncovered;
        UnlistedExempt = unlistedExempt;
    }

    /// <summary>Tables with <c>TenantId</c> outside the exempt schemas without the filter and the three block predicates.</summary>
    public IReadOnlyList<string> Uncovered { get; }

    /// <summary>Tables with <c>TenantId</c> in the exempt schemas that 06 §4.2 does not list.</summary>
    public IReadOnlyList<string> UnlistedExempt { get; }

    private static string Describe(IReadOnlyList<string> uncovered, IReadOnlyList<string> unlistedExempt) =>
        "The row-level security gate failed (SEC-002, 06 §4.3). "
        + (uncovered.Count > 0 ? $"Without the filter and the three block predicates: {string.Join(", ", uncovered)}. " : string.Empty)
        + (unlistedExempt.Count > 0
            ? $"With TenantId in an exempt schema but not listed in 06 §4.2 (justify it there or move it out): {string.Join(", ", unlistedExempt)}."
            : string.Empty);
}
