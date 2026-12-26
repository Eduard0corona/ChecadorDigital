namespace Jornada.DbMigrator;

/// <summary>
/// The verification of the signatures of <c>retention</c> found a difference with the inventory of ADR-IMP-015 (06 §9.1, TST-119 (g)): the deployment must
/// fail, like the gate of RLS. The findings name schemas, procedures, certificates, principals and permissions, never data.
/// </summary>
public sealed class RetentionSignatureException : Exception
{
    /// <summary>Creates the exception.</summary>
    public RetentionSignatureException()
        : this([])
    {
    }

    /// <summary>Creates the exception.</summary>
    public RetentionSignatureException(string message)
        : base(message)
    {
        Findings = [];
    }

    /// <summary>Creates the exception.</summary>
    public RetentionSignatureException(string message, Exception innerException)
        : base(message, innerException)
    {
        Findings = [];
    }

    /// <summary>Creates the exception with the findings.</summary>
    /// <param name="findings">What does not match.</param>
    public RetentionSignatureException(IReadOnlyList<string> findings)
        : base("The verification of the signatures of retention failed (06 §9.1, ADR-IMP-015): " + string.Join(" ", findings ?? []))
    {
        Findings = findings ?? [];
    }

    /// <summary>What does not match.</summary>
    public IReadOnlyList<string> Findings { get; }
}
