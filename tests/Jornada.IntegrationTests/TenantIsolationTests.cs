using Jornada.Infrastructure.Idempotency;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// TST-049 (SEC-002, 06 §4.3 points 2 and 3): plain SQL on a connection, without EF Core and as the administrator of the database (row-level security has no
/// exception for any principal), sees only the tenant of its session and cannot write rows of another one; without a tenant it sees nothing.
/// </summary>
public sealed class TenantIsolationTests(SqlServerFixture sql)
{
    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_a_select_without_where_on_every_tenant_table_returns_only_the_rows_of_the_tenant_of_the_session()
    {
        await using var database = await SeededAsync();
        await using var connectionA = await database.OpenAsync(TestDatabase.TenantA);
        await using var connectionB = await database.OpenAsync(TestDatabase.TenantB);

        // Every tenant table holds rows of both tenants (SeededAsync), so an exact match proves the filter: an empty table would pass a subset check
        // without checking anything. The tables come from their TenantId column, not from the policy: a table that lost its filter is still checked.
        // A tenant table that the seeding misses fails here, which makes the block that adds it seed it.
        var tables = await TenantTablesAsync(connectionA);
        tables.ShouldBe(
            [
                "[api].[IdempotencyRecord]", "[compl].[AuditEntry]", "[compl].[AuditEntryNetwork]", "[compl].[TenantDataKey]", "[integ].[AuditChainHead]",
                "[integ].[ChainHead]", "[integ].[LedgerEntry]", "[integ].[DailyAnchor]", "[integ].[DailyMerkleRoot]", "[sample].[SampleCorrection]",
                "[sample].[SampleEvent]", "[sample].[SampleRecord]",
                "[time].[Punch]", "[time].[PunchAttempt]", "[time].[PunchView]", "[time].[EmployeePunchState]", "[time].[RejectedSubmission]",
                "[time].[PunchNote]", "[time].[PunchAnnotation]", "[time].[PunchStatusChange]", "[time].[PunchNetwork]",
                "[time].[PunchLocation]", "[time].[RiskSignal]", "[time].[PunchCorrection]", "[time].[PunchCorrectionEvent]",
                "[time].[PunchCorrectionOperationOutcome]",
                "[compl].[TimeRecordingAgreement]", "[compl].[TimeRecordingAgreementVersion]", "[compl].[AgreementAcceptance]",
                "[compl].[EmployeeAgreementStatus]", "[compl].[PrivacyNotice]", "[compl].[PrivacyNoticeVersion]", "[compl].[ConsentEvent]",
                "[compl].[DpaAcceptance]", "[compl].[LegalHold]", "[compl].[LegalHoldCategory]", "[compl].[RetentionRun]", "[compl].[PurgeLogEntry]",
                "[compl].[ArcoRequest]", "[compl].[ArcoRequestEvent]", "[compl].[ArcoResolution]", "[compl].[ArcoCommandRun]",
            ],
            ignoreOrder: true,
            "control: the tables of the sample module, of the api schema, the data keys (BLK-F1-002), the punches (BLK-F0-012), the chains and the audit log (BLK-F1-003), and the attempts, the projections of the punch, the rejected submissions, the notes of the worker and the changes of status (BLK-F1-006), the network of a web punch (BLK-F1-007), its location (BLK-F1-010), its signals (BLK-F1-018), its corrections (BLK-F1-019) with the outcome of each operation of the port of the objection (BLK-F1-028), the agreement, the privacy notice, the consents and the data processing agreement (BLK-F1-020), the legal holds with their categories, the retention runs and the purge log, and the ARCO requests with their events, resolutions and runs of the tool (BLK-F1-033), and the daily anchors with their roots (BLK-F1-015)");
        foreach (var table in tables)
        {
            (await TenantsInAsync(connectionA, table)).ShouldBe([TestDatabase.TenantA.Value], $"{table} with the session of A shows its rows and none of another tenant");
            (await TenantsInAsync(connectionB, table)).ShouldBe([TestDatabase.TenantB.Value], $"{table} with the session of B shows its rows and none of another tenant");
        }
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_without_a_tenant_in_the_session_every_tenant_table_returns_no_row()
    {
        await using var database = await SeededAsync();
        await using var connection = await database.OpenAsync();
        await using var connectionA = await database.OpenAsync(TestDatabase.TenantA);

        var tables = await TenantTablesAsync(connection);
        tables.ShouldNotBeEmpty("control: the database has the tables of the sample module");
        foreach (var table in tables)
        {
            (await CountAsync(connectionA, table)).ShouldBeGreaterThan(0, $"control: {table} has rows, so zero without a tenant means the filter, not an empty table");
            (await CountAsync(connection, table)).ShouldBe(0, $"{table} fails closed without SESSION_CONTEXT");
        }
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_inserting_or_moving_a_row_into_another_tenant_fails_with_error_33504()
    {
        await using var database = await SeededAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        var insert = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(
            connection, "INSERT INTO sample.SampleRecord (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'foreign');", TestDatabase.TenantB.Value));
        insert.Number.ShouldBe(33504, "AFTER INSERT block predicate");

        var move = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleRecord SET TenantId = @tenant;", TestDatabase.TenantB.Value));
        move.Number.ShouldBe(33504, "AFTER UPDATE block predicate");

        // The same for the table of the API host (BLK-F0-005), which the migrator covers by introspection like any module.
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO api.IdempotencyRecord (TenantId, IdempotencyKey, RequestHash, Status, CreatedAtUtc, ExpiresAtUtc)
            VALUES (@tenant, NEWID(), 0x00, 0, SYSUTCDATETIME(), SYSUTCDATETIME());
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504);
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE api.IdempotencyRecord SET TenantId = @tenant;", TestDatabase.TenantB.Value)))
            .Number.ShouldBe(33504);

        // And for the punches (BLK-F0-012): a punch of another tenant cannot be written, whoever writes it. Moving one is not tried here: the table is
        // append-only, so its trigger refuses any UPDATE before the block predicate (AppendOnlyTests).
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO [time].Punch (Id, TenantId, EmployeeId, ClientPunchId, PunchType, Channel, CapturedOffline, TrustedOccurredAtUtc, TrustedTimeSource,
                ReceivedAtUtc, TimeEvidenceStatus, CaptureTimeZone, RecordedAtUtc)
            VALUES (NEWID(), @tenant, NEWID(), NEWID(), 'ClockIn', 'Web', 0, '2027-01-15T15:02:11.482', 'ServerReceipt', '2027-01-15T15:02:11.482',
                'ServerObserved', 'America/Mexico_City', '2027-01-15T15:02:11.482');
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504);

        // And for the tables beside the punch (BLK-F1-006): an attempt, a rejected submission, a view or a state of another tenant cannot be written, and the
        // two projections, which the owner may update, cannot be moved to another tenant. Moving an attempt meets its append-only trigger first.
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO [time].PunchAttempt (Id, TenantId, EmployeeId, ClientPunchId, PunchType, Channel, TrustedOccurredAtUtc, Reason, EnvelopeSha256, LedgerSeq,
                RecordedAtUtc, ActorKind)
            VALUES (NEWID(), @tenant, NEWID(), NEWID(), 'ClockIn', 'Web', SYSUTCDATETIME(), 'InactiveEmployment', HASHBYTES('SHA2_256', 'envelope'), 1,
                SYSUTCDATETIME(), 'System');
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504, "an attempt of another tenant");
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO [time].RejectedSubmission (Id, TenantId, ReceivedAtUtc, Reason, ClaimedEmployeeId, ClientPunchId, EnvelopeSha256)
            VALUES (NEWID(), @tenant, SYSUTCDATETIME(), 'ClientPunchIdConflict', NEWID(), NEWID(), HASHBYTES('SHA2_256', 'envelope'));
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504, "a rejected submission of another tenant");
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO [time].PunchView (PunchId, TenantId, EmployeeId, OriginalOccurredAtUtc, EffectiveOccurredAtUtc, EffectivePunchType, CurrentStatus,
                RiskScore, IsCorrected, IsDisputed, HasEvidence, UpdatedAtUtc)
            VALUES (NEWID(), @tenant, NEWID(), SYSUTCDATETIME(), SYSUTCDATETIME(), 'ClockIn', 'Valid', 0, 0, 0, 0, SYSUTCDATETIME());
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504, "a view of another tenant");
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO [time].EmployeePunchState (TenantId, EmployeeId, LastPunchId, LastPunchType, LastTrustedOccurredAtUtc, WorkState,
                OpenWorkdayExpiresAtUtc, UpdatedAtUtc)
            VALUES (@tenant, NEWID(), NEWID(), 'ClockIn', SYSUTCDATETIME(), 'Working', DATEADD(HOUR, 16, SYSUTCDATETIME()), SYSUTCDATETIME());
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504, "a state of another tenant");
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
            VALUES (NEWID(), @tenant, NEWID(), 'PunchAnnotation', NEWID(), N'foreign', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), NEWID(), SYSUTCDATETIME());
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504, "a note of another tenant");
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE [time].PunchView SET TenantId = @tenant;", TestDatabase.TenantB.Value)))
            .Number.ShouldBe(33504, "a view moved to another tenant");
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE [time].EmployeePunchState SET TenantId = @tenant;", TestDatabase.TenantB.Value)))
            .Number.ShouldBe(33504, "a state moved to another tenant");

        // And for the chains (BLK-F1-003): neither a head nor an entry of another tenant can be written, not even by the owner. Moving an entry is refused by its
        // trigger first (append-only), and the tenant of a head never changes (its trigger, LedgerTests), so only the insert reaches the block predicate.
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO integ.ChainHead (TenantId, EmployeeId, LastSeq, LastEntryHash, GenesisHash, UpdatedAtUtc)
            VALUES (@tenant, NEWID(), 0, CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), SYSUTCDATETIME());
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504, "a head of another tenant");
        // The head of the audit log of a tenant that has none yet (the key of a head is its tenant, and B already has one), so only the block predicate
        // can refuse it.
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO integ.AuditChainHead (TenantId, LastSeq, LastEntryHash, UpdatedAtUtc) VALUES (@tenant, 0, CRYPT_GEN_RANDOM(32), SYSUTCDATETIME());
            """, Guid.CreateVersion7()))).Number.ShouldBe(33504, "the head of the audit log of another tenant");
        // The entry names a real head of B, so its foreign key holds and only the block predicate can refuse it.
        Guid headOfB;
        await using (var connectionB = await database.OpenAsync(TestDatabase.TenantB))
        await using (var read = connectionB.CreateCommand())
        {
            read.CommandText = "SELECT TOP (1) EmployeeId FROM integ.ChainHead;";
            headOfB = (Guid)(await read.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        }

        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO integ.LedgerEntry (TenantId, EmployeeId, Seq, EntryType, SourceId, EmployerId, RecordedAtUtc, CanonicalBytes, PrevHash, EntryHash)
            VALUES (@tenant, @employee, 99, 'PunchRecorded', NEWID(), NEWID(), SYSUTCDATETIME(), 0x7B7D, CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32));
            """, TestDatabase.TenantB.Value, headOfB))).Number.ShouldBe(33504, "an entry of another tenant");

        // And for the daily anchors (BLK-F1-015): neither an anchor nor a root of another tenant can be written, with the paths of that tenant so that only
        // the block predicate can refuse them. The root hangs from the anchor B has (SeededAsync), so its foreign key, checked without row-level security,
        // holds. Moving either is refused first: the tenant of an anchor is content (its trigger) and a root is append-only (AnchorSchemaTests).
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO integ.DailyAnchor (TenantId, AnchorDate, AnchorSha256, PrevAnchorSha256, TenantRoot, AuditSeq, AuditEntryHash, LeafTotal, BlobPath,
                BlobETag, GeneratedAtUtc, Generator)
            VALUES (@tenant, '2027-01-16', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), 0, CRYPT_GEN_RANDOM(32), 0,
                'anchors/v1/' + LOWER(CONVERT(char(36), @tenant)) + '/2027/01/16/anchor.json', 'etag', SYSUTCDATETIME(), 'Jornada.Worker/1.0.0');
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504, "an anchor of another tenant");
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            DECLARE @employer uniqueidentifier = NEWID();
            INSERT INTO integ.DailyMerkleRoot (TenantId, AnchorDate, EmployerId, LeafCount, MerkleRoot, LeavesBlobPath, LeavesSha256, CreatedAtUtc)
            VALUES (@tenant, '2027-01-15', @employer, 1, CRYPT_GEN_RANDOM(32),
                'anchors/v1/' + LOWER(CONVERT(char(36), @tenant)) + '/2027/01/15/leaves/' + LOWER(CONVERT(char(36), @employer)) + '.jsonl.gz',
                CRYPT_GEN_RANDOM(32), SYSUTCDATETIME());
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504, "a root of another tenant");

        // And for the audit log (BLK-F1-003 part 3c-2b): an entry of another tenant, and the network of an entry of another tenant that has none yet, with
        // the tenant of that entry (its key and its foreign key hold, so only the block predicate can refuse it) and with the tenant of the session (the
        // block predicate admits it; the foreign key, checked without row-level security, refuses it because it carries the tenant: MINOR of #120).
        // Moving an entry meets its append-only trigger first.
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO compl.AuditEntry (TenantId, Seq, OccurredAtUtc, ActorKind, Action, EntityType, EntityId, PrevHash, EntryHash)
            VALUES (@tenant, 99, SYSUTCDATETIME(), 'System', 'PolicyChanged', 'Policy', 'x', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32));
            """, TestDatabase.TenantB.Value))).Number.ShouldBe(33504, "an audit entry of another tenant");
        long entryOfB;
        await using (var connectionB = await database.OpenAsync(TestDatabase.TenantB))
        await using (var read = connectionB.CreateCommand())
        {
            read.CommandText = "SELECT TOP (1) Id FROM compl.AuditEntry AS e WHERE NOT EXISTS (SELECT 1 FROM compl.AuditEntryNetwork AS n WHERE n.AuditEntryId = e.Id);";
            entryOfB = (long)(await read.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        }

        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, RetainUntilUtc)
            VALUES (@tenant, @entry, 0xCB007107, CRYPT_GEN_RANDOM(32), SYSUTCDATETIME());
            """, TestDatabase.TenantB.Value, entry: entryOfB))).Number.ShouldBe(33504, "the network of an audit entry of another tenant");
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, """
            INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, RetainUntilUtc)
            VALUES (@tenant, @entry, 0xCB007107, CRYPT_GEN_RANDOM(32), SYSUTCDATETIME());
            """, TestDatabase.TenantA.Value, entry: entryOfB))).Number.ShouldBe(547, "a network of this tenant never hangs from an entry of another one");

        (await ExecuteAsync(connection, "INSERT INTO sample.SampleRecord (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'own');", TestDatabase.TenantA.Value))
            .ShouldBe(1, "control: a row of the tenant of the session is inserted");
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_the_tenant_of_a_session_is_read_only_a_second_set_fails()
    {
        await using var database = await SeededAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        var failure = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(
            connection, "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant;", TestDatabase.TenantB.Value));

        failure.Number.ShouldBe(15664, "the key was set with @read_only = 1");
        (await TenantsInAsync(connection, "sample.SampleRecord")).ShouldBe([TestDatabase.TenantA.Value], "the session still belongs to A");
    }

    // Rows of both tenants in every tenant table: the sample module through EF Core (the stamping interceptor sets the tenant of each row),
    // api.IdempotencyRecord through its store, and the tables of time, the chains of integ, the heads of the audit logs, the daily anchors, the audit log of
    // compl, its data keys, its agreements, notices and consents, its legal holds, retention runs and purge log, and its ARCO requests with their events,
    // resolutions and runs of the tool with plain SQL (their contexts are internal to their modules).
    private async Task<TestDatabase> SeededAsync()
    {
        var database = await TestDatabase.CreateAsync(
            sql, withApi: true, withPunches: true, withLedger: true, withDataKeys: true, configure: services => services.AddJornadaIdempotencyStore());
        await TestDatabase.AddChainAsync(database.ConnectionString, TestDatabase.TenantA, Guid.CreateVersion7(), Guid.CreateVersion7());
        await TestDatabase.AddChainAsync(database.ConnectionString, TestDatabase.TenantA, Guid.CreateVersion7(), Guid.CreateVersion7());
        await TestDatabase.AddChainAsync(database.ConnectionString, TestDatabase.TenantB, Guid.CreateVersion7(), Guid.CreateVersion7());
        await TestDatabase.AddAuditChainHeadAsync(database.ConnectionString, TestDatabase.TenantA);
        await TestDatabase.AddAuditChainHeadAsync(database.ConnectionString, TestDatabase.TenantB);
        await TestDatabase.AddAuditEntryAsync(database.ConnectionString, TestDatabase.TenantA, seq: 1);
        await TestDatabase.AddAuditEntryAsync(database.ConnectionString, TestDatabase.TenantA, seq: 2);
        await TestDatabase.AddAuditEntryAsync(database.ConnectionString, TestDatabase.TenantB, seq: 1);
        await TestDatabase.AddAuditEntryAsync(database.ConnectionString, TestDatabase.TenantB, seq: 2, withNetwork: false);
        await TestDatabase.AddDataKeyRowAsync(database.ConnectionString, TestDatabase.TenantA, keyYear: 2027);
        await TestDatabase.AddDataKeyRowAsync(database.ConnectionString, TestDatabase.TenantB, keyYear: 2027);
        await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantB);
        await TestDatabase.AddRetentionRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        await TestDatabase.AddRetentionRowsAsync(database.ConnectionString, TestDatabase.TenantB);
        await TestDatabase.AddArcoRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        await TestDatabase.AddArcoRowsAsync(database.ConnectionString, TestDatabase.TenantB);
        await TestDatabase.AddDailyAnchorAsync(database.ConnectionString, TestDatabase.TenantA, new DateOnly(2027, 1, 15), Guid.CreateVersion7(), Guid.CreateVersion7());
        await TestDatabase.AddDailyAnchorAsync(database.ConnectionString, TestDatabase.TenantB, new DateOnly(2027, 1, 15), Guid.CreateVersion7());
        await database.AddRowsInEveryTableAsync(TestDatabase.TenantA, "a1", "a2");
        await database.AddRowsInEveryTableAsync(TestDatabase.TenantB, "b1");
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantA, TestDatabase.TenantB })
        {
            var employee = Guid.CreateVersion7();
            var punch = await TestDatabase.AddPunchAsync(database.ConnectionString, tenant, employee, Guid.CreateVersion7());
            await TestDatabase.AddPunchCompanionsAsync(database.ConnectionString, tenant, employee, punch);
        }

        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            using var tenantScope = TenantScope.Begin(tenant);
            await using var scope = database.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IIdempotencyStore>().BeginAsync(Guid.CreateVersion7(), new byte[32], subject: null, TestContext.Current.CancellationToken);
        }

        return database;
    }

    // The business tables with a TenantId column, read from the catalog the way the gate reads them (06 §4.2): the test checks every table that must be
    // isolated, not a list written here, and not only the tables the policy happens to cover.
    internal static async Task<List<string>> TenantTablesAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT QUOTENAME(s.name) + N'.' + QUOTENAME(t.name)
            FROM sys.tables AS t
            JOIN sys.schemas AS s ON s.schema_id = t.schema_id
            JOIN sys.columns AS c ON c.object_id = t.object_id AND c.name = N'TenantId'
            WHERE s.name NOT IN (N'plat', N'identity', N'outbox', N'hangfire', N'Security', N'retention') AND t.is_ms_shipped = 0;
            """;
        var tables = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }

    internal static async Task<List<Guid>> TenantsInAsync(SqlConnection connection, string table)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT DISTINCT TenantId FROM {table};";
        var tenants = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            tenants.Add(reader.GetGuid(0));
        }

        return tenants;
    }

    private static async Task<int> CountAsync(SqlConnection connection, string table)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table};";
        return (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private static async Task<int> ExecuteAsync(SqlConnection connection, string sql, Guid tenant, Guid? employee = null, long? entry = null)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@tenant", tenant);
        if (employee is { } value)
        {
            command.Parameters.AddWithValue("@employee", value);
        }

        if (entry is { } id)
        {
            command.Parameters.AddWithValue("@entry", id);
        }

        return await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}
