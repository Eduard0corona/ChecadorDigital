using System.Security.Cryptography;
using Jornada.Application;
using Jornada.DbMigrator;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.Modules.Platform.Persistence;
using Jornada.Modules.Platform.PublicVerification;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The public registry of verification (06 ENT-PublicVerificationRecord, <c>plat.PublicVerificationRecord</c>; BLK-F1-031 part 31d) against SQL Server in
/// a container: the command <see cref="RegisterPublicVerificationV1"/> delivered through the outbox as the worker delivers it registers one record per code
/// however many times it arrives, in the tenant of its envelope; a code with other data, or a manifest or a folio with another code, keeps the record already
/// there and is dropped with a <c>Critical</c> log that names nothing; the reads of <see cref="IPublicVerificationRecords"/> find a record by its code, its
/// folio and the SHA-256 of its manifest with the login of the Api and without a tenant; the table is exempt from row-level security and only its
/// permissions limit it (the Api reads, the worker reads and adds, nobody changes or deletes a record). <c>EvidencePackageTests.Job.cs</c> registers the
/// record of a package the real job generates, and <c>ExportGenerationTests</c> that the completion writes the command in its own transaction.
/// </summary>
public sealed class PublicVerificationRecordTests(SqlServerFixture sql)
{
    private const string LegalName = "Comercial del Norte, S.A. de C.V.";

    private static readonly Guid Folio = Guid.Parse("0199e000-0000-7000-8000-0000000000f1");

    private static readonly byte[] Manifest = SHA256.HashData("manifest.json"u8);

    /// <summary>The <c>generatedAt</c> of the manifest, with ticks below the millisecond that the row does not keep.</summary>
    private static readonly Instant GeneratedAt = Instant.FromUtc(2027, 3, 9, 18, 0, 6) + Duration.FromTicks(1_234_567);

    private static readonly DateTime GeneratedInRow = new(2027, 3, 9, 18, 0, 6, 123, DateTimeKind.Utc);

    private static readonly RegisterPublicVerificationV1 Command =
        new("V7Q2-K9M4-XP3D", Folio, PublicVerificationKind.AuthorityExport, Manifest, LegalName, 9, GeneratedAt);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_same_command_twice_through_the_outbox_registers_one_record_with_its_data_in_the_tenant_of_its_envelope()
    {
        var logs = new AnchorWorld.CapturedLogs();
        await using var database = await WorkerDatabaseAsync(logs);

        // Reporting writes it once per completion; the outbox delivers at least once, so here twice, as two messages.
        await SendAsync(database, TestDatabase.TenantA, Command);
        await SendAsync(database, TestDatabase.TenantA, Command);
        await DispatchAsync(database);

        var record = (await RecordsAsync(database)).ShouldHaveSingleItem();
        (record.Code, record.TenantId, record.ExportJobId, record.Kind, record.EmployerLegalName, record.RecordCount, record.GeneratedAtUtc)
            .ShouldBe((Command.Code, TestDatabase.TenantA.Value, Folio, "AuthorityExport", LegalName, 9, GeneratedInRow));
        Convert.ToHexString(record.ManifestSha256).ShouldBe(Convert.ToHexString(Manifest));
        (record.ExpiresAtUtc, record.RevokedAtUtc).ShouldBe((null, null), "it lasts as long as its export, and nothing revokes it (SUPUESTO 68 and 69)");

        // A delivery repeated outside the inbox (the same message again) finds the same record and adds nothing.
        var message = (await PunchPipelineTests.EventsAsync(database)).First(static message => message.Type == nameof(RegisterPublicVerificationV1));
        await DeliverAsync(database.Services, message);
        (await RecordsAsync(database)).Count.ShouldBe(1);
        Registry(logs).ShouldBeEmpty("an identical command is the record already there");
    }

    [Fact]
    public async Task A_code_with_other_data_or_a_manifest_or_a_folio_with_another_code_keeps_the_record_there_and_is_dropped_with_a_critical_log()
    {
        var logs = new AnchorWorld.CapturedLogs();
        await using var database = await WorkerDatabaseAsync(logs);
        await DeliverAsync(database.Services, TestDatabase.TenantA, Command);
        var first = (await RecordsAsync(database)).ShouldHaveSingleItem();

        (RegisterPublicVerificationV1 Command, TenantId Tenant, string Reason)[] conflicts =
        [
            (Command with { RecordCount = 10 }, TestDatabase.TenantA, "CodeTaken"),
            (Command with { EmployerLegalName = null }, TestDatabase.TenantA, "CodeTaken"),
            (Command with { GeneratedAt = GeneratedAt + Duration.FromMilliseconds(1) }, TestDatabase.TenantA, "CodeTaken"),
            (Command with { ManifestSha256 = SHA256.HashData("another manifest"u8) }, TestDatabase.TenantA, "CodeTaken"),
            (Command, TestDatabase.TenantB, "CodeTaken"),
            (Command with { Code = "0000-0000-0001", ExportJobId = Guid.CreateVersion7() }, TestDatabase.TenantA, "ManifestTaken"),
            (Command with { Code = "0000-0000-0002", ManifestSha256 = SHA256.HashData("another manifest"u8) }, TestDatabase.TenantA, "FolioTaken"),
        ];
        foreach (var (command, tenant, reason) in conflicts)
        {
            // The delivery itself succeeds: a conflict never heals, so it is not retried.
            await DeliverAsync(database.Services, tenant, command);

            var records = await RecordsAsync(database);
            var kept = records.ShouldHaveSingleItem(reason);
            (kept.Code, kept.TenantId, kept.ExportJobId, kept.Kind, kept.EmployerLegalName, kept.RecordCount, kept.GeneratedAtUtc)
                .ShouldBe((first.Code, first.TenantId, first.ExportJobId, first.Kind, first.EmployerLegalName, first.RecordCount, first.GeneratedAtUtc));
            Convert.ToHexString(kept.ManifestSha256).ShouldBe(Convert.ToHexString(first.ManifestSha256));
            var log = Registry(logs)[^1];
            log.Level.ShouldBe(LogLevel.Critical);
            log.Message.ShouldContain($"({reason})", Case.Sensitive);
        }

        Registry(logs).Count.ShouldBe(conflicts.Length);
        NamesNothing(logs);
    }

    [Fact]
    public async Task A_command_the_registry_cannot_keep_is_dropped_with_a_warning_and_adds_nothing()
    {
        var logs = new AnchorWorld.CapturedLogs();
        await using var database = await WorkerDatabaseAsync(logs);

        await DeliverAsync(database.Services, TestDatabase.TenantA, Command with { Code = "v7q2-k9m4-xp3d" });
        await DeliverAsync(database.Services, TestDatabase.TenantA, Command with { ManifestSha256 = new byte[31] });
        await DeliverAsync(database.Services, TestDatabase.TenantA, Command with { EmployerLegalName = new string('A', 255) });

        (await RecordsAsync(database)).ShouldBeEmpty();
        Registry(logs).ShouldBe(Enumerable.Repeat((LogLevel.Warning, "A RegisterPublicVerificationV1 was dropped: OutOfForm."), 3));
        NamesNothing(logs);
    }

    [Fact]
    public async Task The_reads_find_a_record_by_its_code_its_folio_and_the_SHA_256_of_its_manifest_without_a_tenant_and_nothing_else()
    {
        await using var database = await WorkerDatabaseAsync(new AnchorWorld.CapturedLogs(), withRoles: true);
        var other = Command with { Code = "0000-ZZZZ-9ABH", ExportJobId = Guid.CreateVersion7(), ManifestSha256 = SHA256.HashData("of B"u8), EmployerLegalName = null };
        await DeliverAsync(database.Services, TestDatabase.TenantA, Command);
        await DeliverAsync(database.Services, TestDatabase.TenantB, other);

        // With the login of the Api, as /verify reads it (part 31e), and no tenant in scope: the registry answers across tenants.
        await using var context = new PlatformDbContext(PlatformDatabase.Options(await LoginAsync(database, "jornada_app_role")));
        var records = new PublicVerificationRecords(context);
        var expected = new PublicVerificationEntry(Command.Code, Folio, PublicVerificationKind.AuthorityExport, Manifest, LegalName, 9, Instant.FromDateTimeUtc(GeneratedInRow), null, null);

        Same(await records.FindByCodeAsync(Command.Code, Token), expected);
        Same(await records.FindByFolioAsync(Folio, Token), expected);
        Same(await records.FindByManifestAsync(Manifest, Token), expected);
        (await records.FindByCodeAsync(other.Code, Token)).ShouldNotBeNull().EmployerLegalName.ShouldBeNull("a persona física: \"Patrón registrado\"");
        (await records.FindByFolioAsync(other.ExportJobId, Token)).ShouldNotBeNull().Code.ShouldBe(other.Code);

        // What the registry does not have, or what is not a code or a SHA-256: null.
        (await records.FindByCodeAsync("0000-0000-0000", Token)).ShouldBeNull();
        (await records.FindByCodeAsync("v7q2-k9m4-xp3d", Token)).ShouldBeNull("the registry keeps codes as documents print them");
        (await records.FindByCodeAsync("V7Q2-K9M4-XP3D' OR 1=1 --", Token)).ShouldBeNull();
        (await records.FindByFolioAsync(Guid.CreateVersion7(), Token)).ShouldBeNull();
        (await records.FindByManifestAsync(SHA256.HashData("nothing"u8), Token)).ShouldBeNull();
        (await records.FindByManifestAsync(Manifest.AsMemory(0, 31), Token)).ShouldBeNull();
        (await records.FindByManifestAsync(ReadOnlyMemory<byte>.Empty, Token)).ShouldBeNull();
    }

    [Fact]
    [Trait("SEC", "SEC-002")]
    public async Task The_table_is_exempt_from_row_level_security_as_06_lists_it_and_only_its_permissions_limit_it()
    {
        await using var database = await WorkerDatabaseAsync(new AnchorWorld.CapturedLogs(), withRoles: true);
        await using (var owner = await database.OpenAsync())
        {
            // A TenantId and no predicate of the policy: the gate of the coverage takes it because 06 §4.2 lists it.
            RlsCoverageReader.ExemptSchemas.ShouldContain("plat");
            RlsCoverageReader.ListedExemptTables.ShouldContain("plat.PublicVerificationRecord");
            (await ScalarAsync(owner, "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'plat.PublicVerificationRecord') AND name = N'TenantId';"))
                .ShouldBe(1);
            (await ScalarAsync(owner, "SELECT COUNT(*) FROM sys.security_predicates WHERE target_object_id = OBJECT_ID(N'plat.PublicVerificationRecord');"))
                .ShouldBe(0);
            (await RlsCoverageReader.FindUnlistedExemptAsync(owner, Token)).ShouldBeEmpty();
            (await RlsCoverageReader.FindUncoveredAsync(owner, Token)).ShouldBeEmpty();
        }

        await DeliverAsync(database.Services, TestDatabase.TenantA, Command);
        const string Insert = """
            INSERT INTO plat.PublicVerificationRecord (Code, TenantId, ExportJobId, Kind, ManifestSha256, EmployerLegalName, RecordCount, GeneratedAtUtc)
            VALUES ('0000-0000-0001', NEWID(), NEWID(), 'AuthorityExport', CRYPT_GEN_RANDOM(32), NULL, 0, SYSUTCDATETIME());
            """;
        const string Update = "UPDATE plat.PublicVerificationRecord SET RevokedAtUtc = SYSUTCDATETIME();";
        const string Delete = "DELETE FROM plat.PublicVerificationRecord;";
        const string Select = "SELECT COUNT(*) FROM plat.PublicVerificationRecord;";

        // The Api reads it (/verify, part 31e) and writes nothing.
        await using (var app = new SqlConnection(await LoginAsync(database, "jornada_app_role")))
        {
            await app.OpenAsync(Token);
            (await ScalarAsync(app, Select)).ShouldBe(1);
            foreach (var write in new[] { Insert, Update, Delete })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(app, write))).Number.ShouldBe(229, write);
            }
        }

        // The worker adds a record (its consumer) and never changes or deletes one.
        await using (var worker = new SqlConnection(await LoginAsync(database, "jornada_worker_role")))
        {
            await worker.OpenAsync(Token);
            (await AppendOnlyTests.ExecuteAsync(worker, Insert)).ShouldBe(1);
            (await ScalarAsync(worker, Select)).ShouldBe(2);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(worker, Update))).Number.ShouldBe(229, "nothing revokes a record yet");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(worker, Delete))).Number.ShouldBe(229);
        }

        // Identity, retention and the reader of reports have nothing on it.
        foreach (var role in new[] { "jornada_identity_role", "jornada_retention_role", "jornada_reader_role" })
        {
            await using var other = new SqlConnection(await LoginAsync(database, role));
            await other.OpenAsync(Token);
            (await Should.ThrowAsync<SqlException>(() => ScalarAsync(other, Select))).Number.ShouldBe(229, role);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, Insert))).Number.ShouldBe(229, role);
        }
    }

    [Fact]
    public async Task The_table_keeps_one_record_per_code_and_per_manifest_and_only_codes_kinds_and_counts_in_form()
    {
        await using var database = await WorkerDatabaseAsync(new AnchorWorld.CapturedLogs());
        await DeliverAsync(database.Services, TestDatabase.TenantA, Command);
        await using var owner = await database.OpenAsync();
        var manifest = "0x" + Convert.ToHexString(Manifest);
        const string Generated = "'2027-03-09T18:00:06.123'";
        string Insert(
            string code, string kind = "AuthorityExport", string sha256 = "CRYPT_GEN_RANDOM(32)", int count = 0, string name = "NULL", string expires = "NULL") => $"""
            INSERT INTO plat.PublicVerificationRecord (Code, TenantId, ExportJobId, Kind, ManifestSha256, EmployerLegalName, RecordCount, GeneratedAtUtc, ExpiresAtUtc)
            VALUES ('{code}', NEWID(), NEWID(), '{kind}', {sha256}, {name}, {count}, {Generated}, {expires});
            """;

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(owner, Insert(Command.Code)))).Number.ShouldBe(2627, "PK_PublicVerificationRecord");
        var twice = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(owner, Insert("0000-0000-0001", sha256: manifest)));
        (twice.Number, twice.Message.Contains("UQ_PublicVerificationRecord_ManifestSha256", StringComparison.Ordinal)).ShouldBe((2601, true));
        foreach (var (insert, constraint) in new[]
                 {
                     (Insert("v7q2-k9m4-xp3d"), "CK_PublicVerificationRecord_Code"),
                     (Insert("V7Q2-K9M4-XP3U"), "CK_PublicVerificationRecord_Code"),
                     (Insert("V7Q2K9M4XP3D"), "CK_PublicVerificationRecord_Code"),
                     (Insert("0000-0000-0006 "), "CK_PublicVerificationRecord_Code"),
                     (Insert("0000-0000-0003", kind: "Authority"), "CK_PublicVerificationRecord_Kind"),
                     (Insert("0000-0000-0004", count: -1), "CK_PublicVerificationRecord_RecordCount"),
                     (Insert("0000-0000-0005", name: "N''"), "CK_PublicVerificationRecord_EmployerLegalName"),

                     // A record vouches for its document until it expires, strictly after it was generated (review of #364).
                     (Insert("0000-0000-0007", expires: Generated), "CK_PublicVerificationRecord_Validity"),
                     (Insert("0000-0000-0008", expires: "'2027-03-09T18:00:06.122'"), "CK_PublicVerificationRecord_Validity"),
                 })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(owner, insert))).Message.ShouldContain(constraint, Case.Sensitive, insert);
        }

        (await AppendOnlyTests.ExecuteAsync(owner, Insert("ZZZZ-ZZZZ-ZZZZ", count: 0))).ShouldBe(1, "control: a record in form");
        (await AppendOnlyTests.ExecuteAsync(owner, Insert("ZZZZ-ZZZZ-ZZZY", expires: "'2027-03-09T18:00:06.124'"))).ShouldBe(1, "control: it expires after it was generated");
    }

    /// <summary>
    /// Delivers a <see cref="RegisterPublicVerificationV1"/> that the outbox holds to its consumer of Platform as the worker does: the body read back from
    /// its JSON, in the tenant of its envelope, in a scope of its own and inside the transaction of a delivery.
    /// </summary>
    internal static Task DeliverAsync(IServiceProvider services, OutboxMessageRow message)
    {
        ArgumentNullException.ThrowIfNull(message);
        message.Type.ShouldBe(nameof(RegisterPublicVerificationV1));
        return DeliverAsync(services, TenantId.From(message.TenantId), PunchPipelineTests.Read<RegisterPublicVerificationV1>(message));
    }

    /// <summary>The record of a code, as the table keeps it, read as the owner of the database.</summary>
    internal static async Task<PublicVerificationRow?> RecordAsync(TestDatabase database, string code) =>
        (await RecordsAsync(database)).SingleOrDefault(record => record.Code == code);

    private static async Task DeliverAsync(IServiceProvider services, TenantId tenant, RegisterPublicVerificationV1 command)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = services.CreateAsyncScope();
        var consumer = scope.ServiceProvider.GetRequiredService<RegisterPublicVerificationConsumer>();
        var result = await scope.ServiceProvider.GetRequiredService<SqlUnitOfWork>().ExecuteConsumerTransactionAsync<bool>(
            async token =>
            {
                await consumer.HandleAsync(command, new IntegrationEventContext(Guid.NewGuid(), tenant, GeneratedAt), token);
                return true;
            },
            Token);
        result.IsSuccess.ShouldBeTrue();
    }

    private static async Task<List<PublicVerificationRow>> RecordsAsync(TestDatabase database)
    {
        await using var context = new PlatformDbContext(PlatformDatabase.Options(database.ConnectionString));
        return await context.PublicVerificationRecords.AsNoTracking().OrderBy(static record => record.Code).ToListAsync(Token);
    }

    // A database with the schema plat and the outbox, and the services of a worker of Platform: its module, the dispatcher of the outbox and the consumer
    // of AddPlatformWorker, logging to the logs of the test.
    private async Task<TestDatabase> WorkerDatabaseAsync(AnchorWorld.CapturedLogs logs, bool withRoles = false) =>
        await TestDatabase.CreateAsync(sql, withOutbox: true, withPlatform: true, withRoles: withRoles, configure: services =>
        {
            services.AddLogging(builder => builder.AddProvider(logs));
            services.AddMetrics();
            services.AddPlatformModule();
            services.AddOutboxDispatcher();
            services.AddUnusedHangfire();
            services.AddPlatformWorker();
        });

    // Writes the command as Reporting does: in the outbox of a transaction of the tenant.
    private static async Task SendAsync(TestDatabase database, TenantId tenant, RegisterPublicVerificationV1 command)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            _ =>
            {
                outbox.Add(command);
                return Task.FromResult(Result.Success(0));
            },
            Token);
        result.IsSuccess.ShouldBeTrue();
    }

    // Delivers every message of the outbox as the worker does, and checks each was delivered without an error.
    private static async Task DispatchAsync(TestDatabase database)
    {
        var dispatcher = database.Services.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }

        (await PunchPipelineTests.EventsAsync(database)).ShouldAllBe(static message => message.ProcessedAtUtc != null && message.LastError == null);
    }

    private static void Same(PublicVerificationEntry? found, PublicVerificationEntry expected)
    {
        var entry = found.ShouldNotBeNull();
        (entry with { ManifestSha256 = default }).ShouldBe(expected with { ManifestSha256 = default });
        Convert.ToHexString(entry.ManifestSha256.Span).ShouldBe(Convert.ToHexString(expected.ManifestSha256.Span));
    }

    // The logs of the consumer of the registry, among those of EF Core and the outbox.
    private static List<(LogLevel Level, string Message)> Registry(AnchorWorld.CapturedLogs logs) =>
        [.. logs.Snapshot().Where(static log => log.Message.Contains(nameof(RegisterPublicVerificationV1), StringComparison.Ordinal))];

    // SEC-047: a log of the registry carries its reason, never the code, the folio, the SHA-256 or the name.
    private static void NamesNothing(AnchorWorld.CapturedLogs logs) =>
        Registry(logs).ShouldAllBe(static log =>
            !log.Message.Contains("V7Q2", StringComparison.Ordinal)
            && !log.Message.Contains("0000-0000", StringComparison.Ordinal)
            && !log.Message.Contains(Folio.ToString(), StringComparison.OrdinalIgnoreCase)
            && !log.Message.Contains(Convert.ToHexString(Manifest), StringComparison.OrdinalIgnoreCase)
            && !log.Message.Contains("Comercial", StringComparison.Ordinal));

    private static async Task<int> ScalarAsync(SqlConnection connection, string sqlText)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        return Convert.ToInt32(await command.ExecuteScalarAsync(Token), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<string> LoginAsync(TestDatabase database, string role)
    {
        var login = "pvr_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE {role} ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }
}
