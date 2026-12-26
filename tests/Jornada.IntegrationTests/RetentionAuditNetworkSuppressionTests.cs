using System.Globalization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Auditing;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Scheduling;
using Jornada.Modules.TimeTracking;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The network of the audit log, <c>compl.AuditEntryNetwork</c>, under an ARCO cancellation (BLK-F1-033 part 33g-1f-1; ADR-IMP-015; 08 §4.10; resolution
/// of the owner of 2026-12-25 on #525, open questions 115 to 117): it is the network of the audit and security log, not the evidence of the verification
/// of a punch, so its early cancellation does not apply during its retention of security, whatever the resolution says. The signed boundary,
/// <c>retention.usp_SuppressAuditEntryNetworks</c>, called by a real login of <c>jornada_retention_role</c>, refuses every call (52002) after checking its
/// parameters, the context and the lock, even for an answered request whose authorized resolution orders <c>Network/Suppress</c>; its certificate holds no
/// <c>DELETE</c>, and a residual one would not help; since part 33g-1f-2b (open question 118) the role has no direct DML on the table either. Through the
/// pipeline, a generic <c>Network/Suppress</c> erases the free network of the punches and keeps every network of the audit log, with the evidence
/// separated by store and grounds without personal data; the entries and their chain never change.
/// </summary>
/// <remarks>
/// Not here, because they need what this part does not have (owner's tests (1), (2) and (4)): the verifiable historical attribution of the actor
/// (open question 116, identity and 33h/TST-098) and the run of R-IP from the rows of the network with a path for the actors without a worker (open question
/// 117, BLK-F2-001). A dispute of a punch keeps the network of that punch; it never reaches the network of the log, which nothing erases today.
/// </remarks>
[Trait("TST", "TST-119")]
public sealed class RetentionAuditNetworkSuppressionTests(SqlServerFixture sql)
{
    private const string Procedure = "retention.usp_SuppressAuditEntryNetworks";

    private const string AppUser = "test_app_net";

    private const string RetentionUser = "test_retention_net";

    // The networks of the log seeded in tenant A (WorldAsync): every entry of A but the one without network.
    private const int NetworksOfA = 7;

    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000004f8"));

    private static readonly DateTime Old = new(2026, 3, 2, 15, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TST_119_e_the_signed_boundary_refuses_every_call_even_an_authorized_Network_Suppress_resolution_and_its_certificate_cannot_delete()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var entries = await EntriesAsync(database);
        var (location, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 11, "Cancellation", ("Location", "Suppress"));
        var (deliver, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 15, "Access", ("Network", "Deliver"));
        var run = await RunAsync(database, "Running", "{}");
        var completed = await RunAsync(database, "Completed", "{}");
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, AppUser, "jornada_app_role");
        }

        // Only the role executes it: the identity of the API gets 229 before the procedure runs. The role reaches neither the entries of the audit log,
        // the accounts, the resolutions nor the holds directly, and never inserts a network.
        (await RawAsync(database, Request(world.AnaRequest), user: AppUser)).Error.ShouldBe(229);
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            foreach (var statement in new[]
            {
                "SELECT TOP (1) ActorUserId FROM compl.AuditEntry;", "SELECT TOP (1) UserId FROM [identity].TenantMembership;",
                "SELECT TOP (1) CanonicalJson FROM compl.ArcoResolution;", "SELECT TOP (1) ScopeId FROM compl.LegalHold;",
                $"DELETE FROM compl.AuditEntry WHERE Id = {world.AnaSelf};",
                $"INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, RetainUntilUtc) VALUES ('{TestDatabase.TenantA.Value}', {world.AnaNoNetwork}, 0x01020304, 0x00, '2027-01-01');",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        (await RawAsync(database, [("@TenantId", null), ("@ArcoRequestId", world.AnaRequest)])).Error.ShouldBe(52001, "no tenant");
        (await RawAsync(database, [("@TenantId", TestDatabase.TenantA.Value)])).Error.ShouldBe(52001, "neither a run nor a request");
        (await RawAsync(database, [("@TenantId", TestDatabase.TenantA.Value), ("@RetentionRunId", run)])).Error.ShouldBe(52001, "a run without its cutoff");
        (await RawAsync(database, [.. Request(world.AnaRequest), ("@RecordedBefore", Old)])).Error.ShouldBe(52001, "a request with a cutoff");
        (await RawAsync(database, [.. Request(world.AnaRequest), ("@RetentionRunId", run), ("@RecordedBefore", Old)])).Error.ShouldBe(52001, "a run and a request");
        (await RawAsync(database, Request(world.AnaRequest), context: false)).Error.ShouldBe(52000, "no context");
        (await RawAsync(database, Request(world.AnaRequest), contextTenant: TestDatabase.TenantB)).Error.ShouldBe(52000, "the context of B");
        // The lock and the transaction are told apart from the refusal of every request by the message, not only by the number they share.
        foreach (var (answer, why) in new[]
        {
            (await RawAsync(database, Request(world.AnaRequest), locked: false), "without the lock"),
            (await RawAsync(database, Request(world.AnaRequest), transaction: false), "outside a transaction"),
        })
        {
            (answer.Error, answer.Message.Contains("con el candado de los legal holds", StringComparison.Ordinal)).ShouldBe((52002, true), why);
            answer.Message.ShouldNotContain("08 §4.10", Case.Sensitive, why);
        }

        // Open question 115: Ana's request is answered and its authorized resolution orders Network/Suppress once, and she is held by nothing; the listing
        // and the erasing call are refused all the same, with the ground of the log of security and no personal datum or id in the message. So are the
        // requests of another kind, another category, another tenant or none.
        foreach (var (request, why) in new[]
        {
            (world.AnaRequest, "an authorized Network/Suppress"), (world.BrunoRequest, "another titular"), (location, "only Location"), (deliver, "Deliver"),
            (world.BRequest, "of tenant B"), (Guid.CreateVersion7(), "unknown"),
        })
        {
            foreach (var ids in new[] { null, $"[{world.AnaSelf},{world.AnaOnBruno}]" })
            {
                var answer = await RawAsync(database, Request(request, ids));
                (answer.Error, answer.Rows.Count).ShouldBe((52002, 0), $"{why}, ids {ids ?? "none"}");
                answer.Message.ShouldContain("08 §4.10", Case.Sensitive, why);
                foreach (var personal in new object[] { world.Ana, world.Bruno, request, "201.150.10.47", "Navegador" })
                {
                    answer.Message.ShouldNotContain(Convert.ToString(personal, CultureInfo.InvariantCulture)!, Case.Insensitive, why);
                }
            }
        }

        // A run fails closed in both calls, whatever its cutoff (BLK-F2-001); one that does not exist or ended, too.
        foreach (var cutoff in new[] { Old, new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Utc) })
        {
            foreach (var (answer, why) in new[]
            {
                (await RawAsync(database, Run(run, cutoff)), "the listing of a run"),
                (await RawAsync(database, Run(run, cutoff, $"[{world.AnaSelf}]")), "the erasing call of a run"),
            })
            {
                (answer.Error, answer.Message.Contains("BLK-F2-001", StringComparison.Ordinal)).ShouldBe((52002, true), why);
                answer.Message.ShouldNotContain("no existe en esta organización o ya terminó", Case.Sensitive, why);
            }
        }

        // A run that ended or does not exist is refused by the check of its state, not by the deferral that follows it.
        foreach (var (answer, why) in new[]
        {
            (await RawAsync(database, Run(completed, Old)), "a run that ended"),
            (await RawAsync(database, Run(Guid.CreateVersion7(), Old)), "a run that does not exist"),
        })
        {
            (answer.Error, answer.Message.Contains("no existe en esta organización o ya terminó", StringComparison.Ordinal)).ShouldBe((52002, true), why);
            answer.Message.ShouldNotContain("BLK-F2-001", Case.Sensitive, why);
        }

        // The user of the certificate reads the state of the runs and nothing else: no DELETE on the network, no read of identity, the log or the holds.
        var signer = await SignerAsync(database);
        (await PermissionsOfAsync(database, signer)).ShouldBe(
            ["compl.RetentionRun|SELECT|Id", "compl.RetentionRun|SELECT|Status", "compl.RetentionRun|SELECT|TenantId"], ignoreOrder: true);

        // Even with a residual DELETE on the network granted to it, the boundary refuses the authorized request and erases nothing: the refusal is the
        // code of the procedure, not only the missing permission.
        await AsOwnerAsync(database, $"GRANT DELETE ON compl.AuditEntryNetwork TO [{signer}];");
        (await RawAsync(database, Request(world.AnaRequest, $"[{world.AnaSelf}]"))).Error.ShouldBe(52002, "with a residual DELETE");
        await AsOwnerAsync(database, $"REVOKE DELETE ON compl.AuditEntryNetwork FROM [{signer}];");

        (await NetworksAsync(database, TestDatabase.TenantA)).Count.ShouldBe(NetworksOfA, "nothing was erased");
        (await NetworksAsync(database, TestDatabase.TenantB)).Count.ShouldBe(1);
        (await EntriesAsync(database)).ShouldBe(entries, "no entry, commitment or hash of the chain changed");
    }

    [Fact]
    public async Task PA_115_a_generic_Network_resolution_erases_the_free_network_of_the_punches_keeps_the_network_of_the_log_and_separates_the_evidence_by_store()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var entries = await EntriesAsync(database);
        var bruno = await HoldAsync(database, "Employee", $"'{world.Bruno}'", ["Network"]);
        var audited = new List<string>();
        await using var retention = RetentionReadsTests.RetentionHost(await RetentionReadsTests.LoginAsync(database), signed: true, services =>
        {
            services.AddSchedulingModule().AddTimeTrackingModule();
            services.Replace(ServiceDescriptor.Scoped<IAuditTrail>(
                scope => new RetentionWritesTests.ReachedAudit(ActivatorUtilities.CreateInstance<AuditTrail>(scope), audited, static () => false)));
        });

        // Since part 33g-1f-2b (open question 118, #525) the role has no direct DML on the table: the transitional grant of §35 is retired. What keeps the
        // network of the log through the pipeline is the handler, and the boundary for any caller of the procedure; the permission is a third barrier.
        (await RoleOnAsync(database, "compl.AuditEntryNetwork")).ShouldBeEmpty("the transitional grant is retired (§37)");

        // The dry run and the real one of Ana: her free web punch is erased, her disputed one kept; each store answers apart.
        foreach (var dryRun in new[] { true, false })
        {
            var report = await SendAsync(retention, world.AnaRequest, world.AnaSha, dryRun);
            (report.AlreadyDone, report.ItemCount, report.HeldCount).ShouldBe((false, 1, 0), $"dry run {dryRun}");
            Stores(report).ShouldBe(
                [
                    $"Sql:compl.AuditEntryNetwork|{PersonalDataGround.SecurityAndIntegrity}|",
                    $"Sql:time.PunchNetwork||Deleted:{world.Ana}:1",
                    $"Sql:time.RejectedSubmission|{PersonalDataGround.SecurityAndIntegrity}|",
                ],
                $"dry run {dryRun}");
        }

        // Bruno is held: his punch is kept as held, and his network of the log is still not applicable (it would be kept without the hold too).
        var held = await SendAsync(retention, world.BrunoRequest, world.BrunoSha, dryRun: false);
        (held.ItemCount, held.HeldCount).ShouldBe((0, 1));
        Stores(held).ShouldContain($"Sql:compl.AuditEntryNetwork|{PersonalDataGround.SecurityAndIntegrity}|");

        // The repetition answers what was recorded, with the same digest.
        var again = await SendAsync(retention, world.AnaRequest, world.AnaSha, dryRun: false);
        (again.AlreadyDone, again.ItemCount, again.HeldCount).ShouldBe((true, 1, 0));

        // Every network of the log is kept: Ana's own entries included, the one HR left on her, Bruno's and B's. Of the punches, only Ana's free one is gone:
        // the dispute keeps the network of its punch and reaches nothing of the log.
        (await NetworksAsync(database, TestDatabase.TenantA)).Count.ShouldBe(NetworksOfA, "no network of the log was erased");
        (await NetworksAsync(database, TestDatabase.TenantB)).Count.ShouldBe(1);
        (await RowsAsync(database, "SELECT PunchId FROM [time].PunchNetwork;")).ShouldBe([world.AnaDisputed.ToString(), world.BrunoPunch.ToString()], ignoreOrder: true);
        (await EntriesAsync(database)).ShouldBe(entries, "no seeded entry, commitment or hash changed");

        // The purge log names only the punches; the run of the command counts only them, and its output names the grounds, never a person or an address.
        (await RowsAsync(database, "SELECT ArcoRequestId, Action, SubjectRef, ItemCount, LOWER(CONVERT(varchar(64), ItemsSha256, 2)) FROM compl.PurgeLogEntry;"))
            .ShouldBe(
                [
                    $"{world.AnaRequest}|Deleted|{world.Ana}|1|{Convert.ToHexStringLower(PersonalDataItems.Sha256([world.AnaPunch]))}",
                    $"{world.BrunoRequest}|HeldSkipped|{world.Bruno}|1|{Convert.ToHexStringLower(PersonalDataItems.Sha256([world.BrunoPunch]))}",
                ],
                ignoreOrder: true);
        (await RowsAsync(database, "SELECT ArcoRequestId, IsDryRun, ItemCount, HeldCount FROM compl.ArcoCommandRun WHERE IsDryRun = 0;"))
            .ShouldBe([$"{world.AnaRequest}|False|1|0", $"{world.BrunoRequest}|False|0|1"], ignoreOrder: true);

        audited.ShouldBe([PersonalDataPipeline.Simulated, PersonalDataPipeline.Processed, PersonalDataPipeline.Processed]);
        var written = (await AuditLogRows.ReadEntriesAsync(database, TestDatabase.TenantA)).Where(static entry => entry.Seq < 1000).ToList();
        written.Select(static entry => entry.Seq).ShouldBe([1L, 2L, 3L], "the repetition is not audited again");
        var verification = AuditChainVerifier.Verify(TestDatabase.TenantA.Value, written.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        await RetentionHoldParityTests.ReleaseAsync(database, bruno);
    }

    // What each store answered: the store, its ground when the operation does not apply, and its outcomes as action:subject:items.
    private static List<string> Stores(PersonalDataReport report) =>
    [
        .. report.Stores
            .Select(static store => $"{store.Store}|{store.Result.NotApplicableGround}|"
                + string.Join(',', store.Result.Outcomes.Select(static line => $"{line.Action}:{line.SubjectRef}:{line.ItemCount}")))
            .Order(StringComparer.Ordinal),
    ];

    // The permissions of a database principal, as object|permission|column (empty for the whole object).
    private static Task<List<string>> PermissionsOfAsync(TestDatabase database, string principal) => RowsAsync(
        database,
        $"""
        SELECT OBJECT_SCHEMA_NAME(p.major_id) + '.' + OBJECT_NAME(p.major_id), p.permission_name, ISNULL(c.name, '')
        FROM sys.database_permissions AS p
        LEFT JOIN sys.columns AS c ON c.object_id = p.major_id AND c.column_id = p.minor_id
        WHERE p.grantee_principal_id = DATABASE_PRINCIPAL_ID(N'{principal}') AND p.class = 1 AND p.state IN ('G', 'W');
        """);

    // The permissions of the retention role on a table.
    private static Task<List<string>> RoleOnAsync(TestDatabase database, string table) => RowsAsync(
        database,
        $"SELECT permission_name FROM sys.database_permissions WHERE grantee_principal_id = DATABASE_PRINCIPAL_ID(N'jornada_retention_role') AND major_id = OBJECT_ID(N'{table}') AND state IN ('G', 'W') ORDER BY 1;");

    private static async Task<PersonalDataReport> SendAsync(ServiceProvider services, Guid request, byte[] sha, bool dryRun)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(
            new ExecuteArcoMeasureCommand(TestDatabase.TenantA, request, sha, DataCategory.Network, PersonalDataOperation.Suppress, Hr, dryRun), Token);
        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : result.Error.ToString());
        return result.Value;
    }

    private static (string, object?)[] Request(Guid request, string? ids = null) =>
        [("@TenantId", TestDatabase.TenantA.Value), ("@ArcoRequestId", request), .. ids is null ? Array.Empty<(string, object?)>() : [("@AuditEntryIds", ids)]];

    private static (string, object?)[] Run(Guid run, DateTime cutoff, string? ids = null) =>
    [
        ("@TenantId", TestDatabase.TenantA.Value), ("@RetentionRunId", run), ("@RecordedBefore", cutoff),
        .. ids is null ? Array.Empty<(string, object?)>() : [("@AuditEntryIds", ids)],
    ];

    /// <summary>
    /// One call of the procedure on a connection of its own (no pool: the impersonation ends with it), as a member of the role without login (or
    /// <paramref name="user"/>), in the context of tenant A (or <paramref name="contextTenant"/>, or none), in a transaction (unless
    /// <paramref name="transaction"/> is false) with the lock of the legal holds of A (when <paramref name="locked"/>), rolled back. Returns the number of the
    /// error of SQL and its message, or null with the rows.
    /// </summary>
    private static async Task<(int? Error, string Message, List<string> Rows)> RawAsync(
        TestDatabase database,
        (string Name, object? Value)[] parameters,
        bool context = true,
        bool locked = true,
        bool transaction = true,
        string user = RetentionUser,
        TenantId? contextTenant = null)
    {
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(database.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(Token);
        if (context)
        {
            await using var set = connection.CreateCommand();
            set.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";
            set.Parameters.AddWithValue("@tenant", (contextTenant ?? TestDatabase.TenantA).Value);
            await set.ExecuteNonQueryAsync(Token);
        }

        await using var open = transaction ? (SqlTransaction)await connection.BeginTransactionAsync(Token) : null;
        try
        {
            await using (var impersonate = new SqlCommand($"EXECUTE AS USER = N'{user}';", connection, open))
            {
                await impersonate.ExecuteNonQueryAsync(Token);
            }

            if (locked && open is not null)
            {
                await using var take = new SqlCommand(
                    $"DECLARE @granted int; EXEC @granted = sp_getapplock @Resource = N'compl.LegalHold/{TestDatabase.TenantA.Value:N}', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0; IF @granted < 0 THROW 50001, N'lock', 1;",
                    connection,
                    open);
                await take.ExecuteNonQueryAsync(Token);
            }

            var rows = new List<string>();
            await using var command = new SqlCommand(Procedure, connection, open) { CommandType = System.Data.CommandType.StoredProcedure };
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            await using var reader = await command.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture))));
            }

            return (null, string.Empty, rows);
        }
        catch (SqlException exception)
        {
            return (exception.Number, exception.Message, []);
        }
    }

    // An active hold of tenant A with the scope, the categories and the period given.
    private static async Task<Guid> HoldAsync(TestDatabase database, string type, string scope, string[] categories, string from = "NULL", string to = "NULL")
    {
        var id = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantA,
            [
                LegalHoldQueriesTests.HoldOf(id, ("ScopeType", $"'{type}'"), ("ScopeId", scope), ("PeriodFrom", from), ("PeriodTo", to)),
                .. categories.Select(category => LegalHoldQueriesTests.CategoryOf(id, category)),
            ]);
        return id;
    }

    // The user of the certificate that signs the procedure.
    private static async Task<string> SignerAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT p.name FROM sys.crypt_properties AS cp
            JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint
            JOIN sys.database_principals AS p ON p.sid = c.sid
            WHERE cp.major_id = OBJECT_ID(@procedure);
            """;
        command.Parameters.AddWithValue("@procedure", Procedure);
        return (string)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task AsOwnerAsync(TestDatabase database, string statement)
    {
        await using var connection = await database.OpenAsync();
        await AppendOnlyTests.ExecuteAsync(connection, statement);
    }

    // The entries whose network is still kept in the tenant.
    private static Task<List<string>> NetworksAsync(TestDatabase database, TenantId tenant) =>
        RowsAsync(database, "SELECT AuditEntryId FROM compl.AuditEntryNetwork;", tenant);

    // The columns of the entries of the audit log of A seeded here (seq above 1000) that the chain and the access read: the actor, the commitment of the IP
    // and the hashes.
    private static Task<List<string>> EntriesAsync(TestDatabase database) => RowsAsync(
        database,
        "SELECT Id, Seq, OccurredAtUtc, ActorUserId, Action, EntityId, CONVERT(varchar(64), IpCommitment, 2), CONVERT(varchar(64), PrevHash, 2), CONVERT(varchar(64), EntryHash, 2) "
            + "FROM compl.AuditEntry WHERE Seq > 1000 ORDER BY Seq;");

    private static async Task<List<string>> RowsAsync(TestDatabase database, string query, TenantId? tenant = null)
    {
        await using var connection = await database.OpenAsync(tenant ?? TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture))));
        }

        return rows;
    }

    private static async Task ExecuteAsync(TestDatabase database, TenantId tenant, string statements)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = statements;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<Guid> RunAsync(TestDatabase database, string status, string summary)
    {
        var run = Guid.CreateVersion7();
        var day = status == "Completed" ? "2026-12-02" : "2026-12-03";
        var completed = status == "Completed" ? $"'{day}T09:10:00'" : "NULL";
        await ExecuteAsync(database, TestDatabase.TenantA, "INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson) "
            + $"VALUES ('{run}', @tenant, '{day}', '{day}T09:00:00', {completed}, '{status}', N'{summary}');");
        return run;
    }

    // An entry of the audit log by the user given (or the system), with its network when asked, its hashes random (the chain is not under test for these
    // seeded rows, only that they never change). Returns its id.
    private static async Task<long> EntryAsync(TestDatabase database, TenantId tenant, long seq, Guid? actor, Guid about, bool network = true)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO compl.AuditEntry (TenantId, Seq, OccurredAtUtc, ActorUserId, ActorKind, ActorRole, Action, EntityType, EntityId, IpCommitment, PrevHash, EntryHash)
            VALUES (@tenant, {seq}, DATEADD(second, {seq - 1000}, '2026-03-02T15:00:00'), @actor, 'User', 'Employee', 'EmployeeContactChanged', 'Employee', @about,
                CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32));
            DECLARE @entry bigint = SCOPE_IDENTITY();
            IF @network = 1
                INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, UserAgent, RetainUntilUtc)
                VALUES (@tenant, @entry, 0xC9960A2F, CRYPT_GEN_RANDOM(32), N'Navegador', '2027-03-02T15:00:00');
            SELECT @entry;
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@actor", actor is { } user ? user : Hr.Value);
        command.Parameters.AddWithValue("@about", about.ToString());
        command.Parameters.AddWithValue("@network", network);
        return (long)(await command.ExecuteScalarAsync(Token))!;
    }

    /// <summary>
    /// In tenant A: Ana (Mérida, Alfa) and Bruno (Cancún, Alfa), each with an account; Ana's entries on herself and on Bruno with their network, one of hers
    /// without network, HR's on her with HR's network, Bruno's on himself with his network, the entry with network of the account of a worker who is only
    /// B's, one of another account, and one on Ana of a user whose only account, in B, carries Ana's id (identity has no row-level security); Ana with a
    /// free web punch and a disputed one, Bruno with one; answered ARCO requests of Ana, Bruno and the worker of B whose resolution orders the suppression of
    /// Network. In tenant B: its worker with a request, an entry with network of Ana's user, and the account with Ana's id of that other user.
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database)
    {
        var (ana, bruno, bAna, other) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var (anaUser, brunoUser, foreignUser, otherUser, bOnlyUser) =
            (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var a = await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        var b = await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantB, bAna, Guid.CreateVersion7());
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, anaUser, ana, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, brunoUser, bruno, "Suspended");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, foreignUser, bAna, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, otherUser, other, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantB, bOnlyUser, ana, "Active");
        }

        var (anaRequest, anaSha) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, ana, 1, "Cancellation", ("Network", "Suppress"));
        var (brunoRequest, brunoSha) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, bruno, 2, "Cancellation", ("Network", "Suppress"));
        var (foreignRequest, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, bAna, 3, "Cancellation", ("Network", "Suppress"));
        var (bRequest, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantB, bAna, 1, "Cancellation", ("Network", "Suppress"));
        return new World(
            a,
            ana,
            bruno,
            AnaSelf: await EntryAsync(database, TestDatabase.TenantA, 1001, anaUser, ana),
            AnaOnBruno: await EntryAsync(database, TestDatabase.TenantA, 1002, anaUser, bruno),
            AnaNoNetwork: await EntryAsync(database, TestDatabase.TenantA, 1003, anaUser, ana, network: false),
            HrOnAna: await EntryAsync(database, TestDatabase.TenantA, 1004, null, ana),
            BrunoSelf: await EntryAsync(database, TestDatabase.TenantA, 1005, brunoUser, bruno),
            ForeignSelf: await EntryAsync(database, TestDatabase.TenantA, 1006, foreignUser, bAna),
            OtherSelf: await EntryAsync(database, TestDatabase.TenantA, 1007, otherUser, other),
            BAccountInA: await EntryAsync(database, TestDatabase.TenantA, 1008, bOnlyUser, ana),
            AnaInB: await EntryAsync(database, TestDatabase.TenantB, 1001, anaUser, ana),
            AnaPunch: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, ana, Old),
            AnaDisputed: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, ana, Old.AddMinutes(1), disputed: true),
            BrunoPunch: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, bruno, Old.AddMinutes(2)),
            BAnaPunch: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantB, b, bAna, Old),
            anaRequest,
            anaSha,
            brunoRequest,
            brunoSha,
            foreignRequest,
            bRequest);
    }

    // Platform, Organization, the identity, Compliance, Integrity and TimeTracking, signed by the migrator; and a member of the role without login.
    private async Task<TestDatabase> DatabaseAsync()
    {
        var database = await TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true, withPunches: true);
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, RetentionUser, "jornada_retention_role");
        return database;
    }

    private sealed record World(
        LegalHoldQueriesTests.Structure Structure,
        Guid Ana,
        Guid Bruno,
        long AnaSelf,
        long AnaOnBruno,
        long AnaNoNetwork,
        long HrOnAna,
        long BrunoSelf,
        long ForeignSelf,
        long OtherSelf,
        long BAccountInA,
        long AnaInB,
        Guid AnaPunch,
        Guid AnaDisputed,
        Guid BrunoPunch,
        Guid BAnaPunch,
        Guid AnaRequest,
        byte[] AnaSha,
        Guid BrunoRequest,
        byte[] BrunoSha,
        Guid ForeignRequest,
        Guid BRequest);
}
