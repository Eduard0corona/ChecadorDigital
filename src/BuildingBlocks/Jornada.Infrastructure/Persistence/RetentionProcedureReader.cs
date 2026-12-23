using System.Data;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;

namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// The call of a signed procedure of <c>retention</c> from the retention host (06 §8; ADR-IMP-015; BLK-F1-033 part 33g-1b): on the connection and in the
/// transaction of the command in progress, whose session already carries its tenant, with the tenant of the operation as <c>@TenantId</c>. The procedure
/// compares the two and fails without rows when they differ; this only builds the call and never writes SQL of its own.
/// </summary>
public static class RetentionProcedureReader
{
    private const string Prefix = "retention.usp_";

    /// <summary>A command that runs <paramref name="procedure"/> for <paramref name="tenant"/>, enlisted in the transaction of the unit of work.</summary>
    /// <param name="unitOfWork">The connection and the transaction of the scope.</param>
    /// <param name="procedure">The procedure, <c>retention.usp_&lt;name&gt;</c>.</param>
    /// <param name="tenant">The tenant of the operation.</param>
    /// <exception cref="ArgumentException">The procedure is not one of <c>retention</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// No command is in progress: outside its transaction the session has no tenant of its own, so the read fails closed instead of opening a connection.
    /// </exception>
    public static SqlCommand Command(UnitOfWorkConnection unitOfWork, string procedure, TenantId tenant)
    {
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentException.ThrowIfNullOrWhiteSpace(procedure);
        if (!procedure.StartsWith(Prefix, StringComparison.Ordinal) || !procedure[Prefix.Length..].All(static c => char.IsAsciiLetterOrDigit(c) || c == '_'))
        {
            throw new ArgumentException($"The procedure is one of retention ({Prefix}<name>).", nameof(procedure));
        }

        if (unitOfWork.CurrentTransaction is not SqlTransaction { Connection: { } connection } transaction)
        {
            throw new InvalidOperationException("A signed procedure of retention is called inside the transaction of a command (05 §4.3), and none is in progress.");
        }

        var command = new SqlCommand(procedure, connection, transaction) { CommandType = CommandType.StoredProcedure };
        command.Parameters.Add("@TenantId", SqlDbType.UniqueIdentifier).Value = tenant.Value;
        return command;
    }
}
