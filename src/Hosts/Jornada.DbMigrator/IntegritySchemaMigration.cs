using Jornada.Modules.Integrity;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>integ</c> schema (06 §10.3: today the chain of each worker, <c>integ.ChainHead</c> and <c>integ.LedgerEntry</c>, and the head
/// of the audit log of each tenant, <c>integ.AuditChainHead</c>), with their history in <c>integ.__EFMigrationsHistory</c>. 06 §9.1: after <c>time</c>,
/// <c>att</c>, <c>req</c> and <c>notif</c>, before <c>rep</c>; <c>db/security</c> then covers its tables with row-level security and the permissions of
/// their class (<c>integ.LedgerEntry</c> is append-only, the heads content-immutable).
/// </summary>
internal sealed class IntegritySchemaMigration : ISchemaMigration
{
    /// <summary>Tenth in the order of 06 §9.1 (…, time 60, att, req, notif, integ, rep, …), with room for the schemas still to come.</summary>
    public int Order => 100;

    /// <inheritdoc />
    public Task ApplyAsync(string connectionString, CancellationToken cancellationToken) => IntegrityModule.MigrateAsync(connectionString, cancellationToken);
}
