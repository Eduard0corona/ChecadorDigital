using System.Text.Json.Nodes;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Shouldly;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The rows of the audit log of a tenant as the database keeps them (<c>compl.AuditEntry</c> and <c>integ.AuditChainHead</c>), read with plain SQL through
/// row-level security, and the canonical bytes of <c>jornada-audit/v1</c> rebuilt from each one (BLK-F1-003 parts 3c-2b and 3c-3).
/// </summary>
internal static class AuditLogRows
{
    /// <summary>The entry as Compliance keeps it, rebuilt from its columns with the library (jornada-audit/v1).</summary>
    public static StoredLedgerEntry Rebuild(AuditRow row)
    {
        var bytes = AuditEntryV1.Canonicalize(
            row.TenantId,
            row.Seq,
            new DateTimeOffset(row.OccurredAtUtc, TimeSpan.Zero),
            new AuditActorV1(row.ActorKind, row.ActorUserId, row.ActorRole, row.SupportGrantId),
            row.Action,
            row.EntityType,
            row.EntityId,
            row.ScopeJson is null ? null : JsonNode.Parse(row.ScopeJson)!.AsObject(),
            row.ChangesJson is null ? null : JsonNode.Parse(row.ChangesJson)!.AsArray(),
            row.Reason,
            row.IpCommitment);
        return new StoredLedgerEntry(row.Seq, bytes, row.PrevHash, row.EntryHash);
    }

    public static async Task<List<AuditRow>> ReadEntriesAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, TenantId, Seq, OccurredAtUtc, ActorUserId, ActorKind, ActorRole, SupportGrantId, Action, EntityType, EntityId, ScopeJson, ChangesJson,
                Reason, IpCommitment, PrevHash, EntryHash
            FROM compl.AuditEntry ORDER BY Seq;
            """;
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var rows = new List<AuditRow>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add(new AuditRow(
                reader.GetInt64(0),
                reader.GetGuid(1),
                reader.GetInt64(2),
                DateTime.SpecifyKind(reader.GetDateTime(3), DateTimeKind.Utc),
                reader.IsDBNull(4) ? null : reader.GetGuid(4),
                reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetGuid(7),
                reader.GetString(8),
                reader.GetString(9),
                reader.GetString(10),
                reader.IsDBNull(11) ? null : reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.IsDBNull(13) ? null : reader.GetString(13),
                reader.IsDBNull(14) ? null : (byte[])reader[14],
                (byte[])reader[15],
                (byte[])reader[16]));
        }

        return rows;
    }

    /// <summary>The head of the audit log of a tenant as the database keeps it, read with plain SQL through row-level security.</summary>
    public static async Task<ChainHeadDeclaration> ReadHeadAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT LastSeq, LastEntryHash FROM integ.AuditChainHead;";
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        (await reader.ReadAsync(TestContext.Current.CancellationToken)).ShouldBeTrue("the head of the audit log exists");
        return new ChainHeadDeclaration(reader.GetInt64(0), (byte[])reader[1]);
    }

    public sealed record AuditRow(
        long Id,
        Guid TenantId,
        long Seq,
        DateTime OccurredAtUtc,
        Guid? ActorUserId,
        string ActorKind,
        string? ActorRole,
        Guid? SupportGrantId,
        string Action,
        string EntityType,
        string EntityId,
        string? ScopeJson,
        string? ChangesJson,
        string? Reason,
        byte[]? IpCommitment,
        byte[] PrevHash,
        byte[] EntryHash);
}
