using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Integrity.Contracts.Evidence;

/// <summary>
/// The evidence of a package does not hold (05 §5.7, SEC-006, SEC-007): an entry up to the cut is missing, a chain does not link, the ledger no longer gives
/// an anchored root, the index of the anchors skips a day, or a blob of the WORM account is not the one its row indexes. An integrity incident that
/// <c>VerifyIntegrityJob</c> reports too (alert P1, RNF-026), never a reason to give bytes that would not verify. The message names at most a UTC day and a
/// <c>seq</c>; the worker, when there is one, is only in <see cref="Employee"/>.
/// </summary>
public sealed class EvidenceIntegrityException : Exception
{
    /// <summary>Creates the exception.</summary>
    public EvidenceIntegrityException()
        : base("The evidence of the package does not hold: an integrity incident (SEC-006).")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">The message, in English, without personal data.</param>
    public EvidenceIntegrityException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    /// <param name="message">The message, in English, without personal data.</param>
    /// <param name="innerException">The cause.</param>
    public EvidenceIntegrityException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception with where it was found.</summary>
    /// <param name="message">The message, in English, naming at most the day and the seq.</param>
    /// <param name="day">The UTC day, when the finding is of one.</param>
    /// <param name="employee">The worker, when the finding is of a chain.</param>
    /// <param name="seq">The <c>seq</c> of the entry, when the finding is of one.</param>
    public EvidenceIntegrityException(string message, LocalDate? day, EmployeeId? employee = null, long? seq = null)
        : base(message)
    {
        Day = day;
        Employee = employee;
        Seq = seq;
    }

    /// <summary>The UTC day of the finding, when it is of one.</summary>
    public LocalDate? Day { get; }

    /// <summary>The worker of the finding, when it is of a chain.</summary>
    public EmployeeId? Employee { get; }

    /// <summary>The <c>seq</c> of the finding, when it is of an entry.</summary>
    public long? Seq { get; }
}
