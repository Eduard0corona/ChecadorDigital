using System.Data;
using System.Data.Common;
using Jornada.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Jornada.Identity.Activation;

/// <summary>
/// The worker of an open activation code as the identity host may see them (ADR-IMP-005): their name and their e-mail and mobile, which the account needs,
/// and whether they still work for the tenant. Personal data: it goes to the account and to the person who brought the code, never to a log.
/// </summary>
/// <param name="DisplayName">The name shown.</param>
/// <param name="Email">Their e-mail, if human resources has one.</param>
/// <param name="Phone">Their mobile in E.164, if human resources has one.</param>
/// <param name="IsEmployed">Whether they have a labour relation without termination.</param>
internal sealed record ActivationContact(string DisplayName, string? Email, string? Phone, bool IsEmployed)
{
    /// <summary>Leaves the e-mail and the mobile out of any trace of the record.</summary>
    public override string ToString() => $"{nameof(ActivationContact)} {{ {nameof(IsEmployed)} = {IsEmployed} }}";
}

/// <summary>
/// Reads the worker of an open activation code through <c>[identity].ActivationContact</c> (db/security/055_identity_activation.sql), the only way the
/// identity host reads <c>org</c> (05 §4.4). The procedure answers only for a code that is neither redeemed, revoked nor expired at the given instant.
/// </summary>
/// <remarks>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes.</remarks>
internal sealed class ActivationContactReader(JornadaIdentityDbContext db)
{
    /// <summary>The worker of the code, or null when the code is not open or its worker has no account to activate (kiosk only, dissociated).</summary>
    public async Task<ActivationContact?> ReadAsync(Guid activationCodeId, DateTime atUtc, CancellationToken cancellationToken)
    {
        if (atUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The instant must be UTC.", nameof(atUtc));
        }

        var connection = db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "[identity].ActivationContact";
            command.CommandType = CommandType.StoredProcedure;
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            Add(command, "@ActivationCodeId", DbType.Guid, activationCodeId);
            Add(command, "@AtUtc", DbType.DateTime2, atUtc);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return new ActivationContact(
                reader.GetString(0),
                await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(1),
                await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(2),
                reader.GetBoolean(3));
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    private static void Add(DbCommand command, string name, DbType type, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
