namespace Jornada.Application;

/// <summary>What the audit decorator tells <see cref="IAuditSink"/>: the command type and the outcome. Nothing else, by design.</summary>
/// <param name="CommandType">Full name of the command type (never an instance, never its properties).</param>
/// <param name="Succeeded"><c>true</c> when the command returned a successful result.</param>
/// <param name="ErrorCode">The stable error code when it failed (never the message); <c>null</c> on success.</param>
public sealed record AuditEntry(string CommandType, bool Succeeded, string? ErrorCode);
