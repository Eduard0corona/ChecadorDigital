namespace Jornada.Application;

/// <summary>
/// Port that receives one entry per command that ran to completion (05 §3.5). By design an entry describes WHAT ran and how it
/// ended, never the content of the command: commands carry personal data and secrets, and audit entries, logs and telemetry
/// must not (SEC-047, PRV-002). The business audit trail (what changed) is written by the persistence layer, not here.
/// </summary>
public interface IAuditSink
{
    /// <summary>
    /// Records the entry. SUPUESTO: an exception thrown by the sink propagates to the caller (it is not swallowed), because a
    /// lost audit entry must be visible; the command's own transaction has already ended at that point, except for a nested
    /// command (sent from inside a handler): its entry arrives while the outer transaction is still open, may describe work that
    /// is then rolled back, and an exception here rolls the outer command back (see the remarks of AuditBehavior).
    /// The dispatcher always passes <see cref="CancellationToken.None"/>: the entry is written after the command committed, and a
    /// request cancelled at that instant must not lose it. An implementation must therefore bound its own work (timeout) instead
    /// of relying on the token.
    /// </summary>
    ValueTask RecordAsync(AuditEntry entry, CancellationToken cancellationToken);
}
