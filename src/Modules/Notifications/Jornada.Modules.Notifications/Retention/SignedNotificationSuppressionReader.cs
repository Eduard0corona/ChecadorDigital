using System.Data;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;

namespace Jornada.Modules.Notifications.Retention;

/// <summary>
/// The call of the signed boundary of the suppression of the notifications and their deliveries, <c>retention.usp_SuppressNotifications</c> (06 §8;
/// ADR-IMP-015; BLK-F1-033 part 33g-1f-2b; delegated resolution of the owner of 25-dic-2026 on #527, open question 120), on the connection and in the
/// transaction of the command in progress, the one that holds the lock of the legal holds of the tenant (<see cref="RetentionProcedureReader"/>).
/// </summary>
/// <remarks>
/// <para>
/// Today the boundary refuses every call with 52002, after checking the tenant (52000), its parameters (52001), the lock and the transaction, and the
/// authorization of the operation: an ARCO request until the recipient of a notification has a verifiable historical attribution (open question 116;
/// identity and 33h/TST-098), a run until the database has the retention policy in force (BLK-F2-001). Its certificate holds no <c>DELETE</c>,
/// <c>UPDATE</c> or read of <c>notif</c>. Only the role of retention executes it: any other identity gets error 229. Outside a command the call fails before
/// it is made. In every case the exception reaches the pipeline, which rolls the operation back: nothing is erased or credited.
/// </para>
/// <para>
/// So these methods never return: if the procedure ever answered without an error, they throw anyway, instead of letting a handler report
/// <see cref="PersonalDataAction.Deleted"/>, a count or an empty result that would look like a done operation. Its name ends in <c>Reader</c> because ADO.NET
/// is allowed only there (rule 5 of 05 §3.4).
/// </para>
/// </remarks>
internal sealed class SignedNotificationSuppressionReader(UnitOfWorkConnection unitOfWork)
{
    /// <summary>The boundary.</summary>
    internal const string Procedure = "retention.usp_SuppressNotifications";

    /// <summary>Asks the boundary for the suppression that the authorized resolution of <paramref name="arcoRequestId"/> orders. It never returns.</summary>
    /// <exception cref="SqlException">The boundary refused it (52000, 52001, 52002) or the identity cannot run it (229).</exception>
    /// <exception cref="InvalidOperationException">No command is in progress, or the boundary answered without refusing.</exception>
    public async Task<PersonalDataResult> RefuseRequestAsync(TenantId tenant, Guid arcoRequestId, CancellationToken cancellationToken)
    {
        await using var command = RetentionProcedureReader.Command(unitOfWork, Procedure, tenant);
        command.Parameters.Add("@ArcoRequestId", SqlDbType.UniqueIdentifier).Value = arcoRequestId;
        return await RefusedAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Asks the boundary for the retention by term of the run <paramref name="retentionRunId"/>: by the age of the data, before
    /// <paramref name="recordedBeforeUtc"/>, or by people when it is null. It never returns.
    /// </summary>
    /// <exception cref="SqlException">The boundary refused it (52000, 52001, 52002) or the identity cannot run it (229).</exception>
    /// <exception cref="InvalidOperationException">No command is in progress, or the boundary answered without refusing.</exception>
    public async Task<PersonalDataResult> RefuseRunAsync(TenantId tenant, Guid retentionRunId, DateTime? recordedBeforeUtc, CancellationToken cancellationToken)
    {
        await using var command = RetentionProcedureReader.Command(unitOfWork, Procedure, tenant);
        command.Parameters.Add("@RetentionRunId", SqlDbType.UniqueIdentifier).Value = retentionRunId;
        command.Parameters.Add("@RecordedBefore", SqlDbType.DateTime2).Value = recordedBeforeUtc is { } cutoff ? cutoff : DBNull.Value;
        return await RefusedAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<PersonalDataResult> RefusedAsync(SqlCommand command, CancellationToken cancellationToken)
    {
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        throw new InvalidOperationException(
            $"{Procedure} answered without refusing the operation; the suppression of the notifications is not enabled, so nothing is erased or credited.");
    }
}
