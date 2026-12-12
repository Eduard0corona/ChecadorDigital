namespace Jornada.Modules.Integrity.Contracts.Ledger;

/// <summary>
/// The head of a chain is behind its entries: the next <c>seq</c> it gives is already taken (<c>PK_LedgerEntry</c>). The application never moves a head
/// back, so this is a sign that someone restored, moved or rewrote the chain outside of it (SEC-006, BLK-F1-003 note §2): an integrity incident, never a
/// duplicate fact, and the chain of that worker accepts no fact until it is investigated. The message carries no personal data and no identifier.
/// </summary>
public sealed class ChainHeadMismatchException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ChainHeadMismatchException()
        : base("The head of a chain is behind its entries: the next seq is already taken. The chain was moved or rewritten outside the application (SEC-006).")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public ChainHeadMismatchException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    public ChainHeadMismatchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
