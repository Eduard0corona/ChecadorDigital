using System.Data;
using System.Data.Common;
using Jornada.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Jornada.Identity.Security;

/// <summary>Whether an account must sign in with a second factor (SEC-024, 05 §8.3).</summary>
internal interface IMfaPolicy
{
    Task<bool> IsRequiredAsync(JornadaUser user, CancellationToken cancellationToken);
}

/// <summary>
/// SEC-024 by role (BLK-F1-009 part 9d-2): the second factor is mandatory for an account with a role over data of others (the roles of <c>plat.Role</c> with
/// <c>RequiresMfa</c>, and the direct manager), and for any account that is not only a worker in each of its active memberships (staff, platform, or not
/// activated yet). A worker without such a role signs in with their password or with a code (05 §8.4 step 3, UX-130). The API still counts a role of staff
/// only with <c>mfa</c> in <c>amr</c> (BLK-F0-007): a role granted after the sign-in waits for a sign-in with the factor.
/// </summary>
internal sealed class RoleBasedMfaPolicy(AccountMfaReader reader, TimeProvider timeProvider) : IMfaPolicy
{
    public Task<bool> IsRequiredAsync(JornadaUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        return reader.RequiresMfaAsync(user.Id, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
    }
}

/// <summary>
/// Asks <c>[identity].AccountRequiresMfa</c> (db/security/056_identity_mfa.sql) whether an account must sign in with a second factor: the only way the
/// identity host learns about the roles in <c>org</c> (05 §4.4), and it answers a single bit, never which roles or where.
/// </summary>
/// <remarks>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes.</remarks>
internal sealed class AccountMfaReader(JornadaIdentityDbContext db)
{
    /// <summary>Whether the account needs a second factor at the given instant; any answer other than a clear "no" counts as "yes".</summary>
    public async Task<bool> RequiresMfaAsync(Guid userId, DateTime atUtc, CancellationToken cancellationToken)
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
            command.CommandText = "[identity].AccountRequiresMfa";
            command.CommandType = CommandType.StoredProcedure;
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            Add(command, "@UserId", DbType.Guid, userId);
            Add(command, "@AtUtc", DbType.DateTime2, atUtc);
            var answer = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return answer is not false;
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
