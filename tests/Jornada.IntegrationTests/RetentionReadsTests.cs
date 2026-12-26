using System.Globalization;
using System.Security.Cryptography;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.DbMigrator;
using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Integrity;
using Jornada.Modules.Organization;
using Jornada.Modules.Platform;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The reads of the pipeline of personal data and of <c>IsHeld()</c> through the signed procedures of <c>retention</c> (06 §8, access of the pipeline,
/// <c>PA-021-19</c>; resolution of the owner of 22-dic-2026 for the placements of <c>org</c>; ADR-IMP-015; BLK-F1-033 part 33g-1b): the run, the ARCO
/// request with its resolution, what a measure already executed, the legal holds with their categories and where a worker was placed, each procedure with
/// a certificate whose user holds exactly the columns of the inventory. Every case runs with the permissions the migrator gives, never with those of a
/// test helper: as a member of <c>jornada_retention_role</c> impersonated, or as a real login of the role behind the composition of the retention host.
/// The writes of the operation (TST-119 (e), (j)) are in <see cref="RetentionWritesTests"/> (part 33g-1c); the audit log ((k) on it), in <see cref="RetentionAuditTests"/> (part 33g-1d).
/// </summary>
[Trait("TST", "TST-119")]
public sealed class RetentionReadsTests(SqlServerFixture sql)
{
    private const string RetentionUser = "test_retention";

    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000004f2"));

    // TST-119 (k) and 06 §8: the tables these procedures read, which the role never reads directly.
    private static readonly string[] Read =
    [
        "compl.RetentionRun", "compl.ArcoRequest", "compl.ArcoResolution", "compl.ArcoCommandRun", "compl.LegalHold", "compl.LegalHoldCategory", "org.Employee",
        "org.Employment", "org.EmployeeAssignment",
    ];

    private const string EmptyJson = "{}";

    private static readonly DateInterval March2026 = new(new LocalDate(2026, 3, 1), new LocalDate(2026, 3, 31));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SEC_004_each_read_has_its_certificate_with_exactly_the_columns_of_the_inventory_and_the_role_only_executes_it()
    {
        await using var database = await DatabaseAsync();
        await using var connection = await database.OpenAsync();
        var inventory = RetentionInventory.Embedded;
        inventory.Procedures.Count.ShouldBe(
            18,
            "the account of 33g-1a, the five reads of 33g-1b, the four writes of 33g-1c, the three of the audit log of 33g-1d, the three suppressions of time of 33g-1e, that of the network of the audit log of 33g-1f-1 and the boundary of the notifications of 33g-1f-2b");

        var role = await PermissionsAsync(connection, "jornada_retention_role");
        foreach (var procedure in inventory.Procedures.Values)
        {
            role.ShouldContain($"{procedure.Name} EXECUTE G");
            var certificate = inventory.Certificates[procedure.Certificate];
            (await PermissionsAsync(connection, certificate.Name)).ShouldBe(
                [
                    .. certificate.Permissions.SelectMany(static permission => permission.Columns.Count == 0
                        ? [$"{permission.Target} {permission.Permission} G"]
                        : permission.Columns.Select(column => $"{permission.Target}({column}) {permission.Permission} G")),
                ],
                ignoreOrder: true,
                $"{certificate.Name}: the columns its procedure reads, the operation it writes, and not even CONNECT");
            (await RowsAsync(connection, $"""
                SELECT c.name, CONVERT(nvarchar(1), IS_OBJECTSIGNED('OBJECT', cp.major_id, 'certificate', cp.thumbprint)), c.pvt_key_encryption_type
                FROM sys.crypt_properties AS cp JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint WHERE cp.major_id = OBJECT_ID(N'{procedure.Name}');
                """)).ShouldBe([$"{certificate.Name}|1|NA"], $"{procedure.Name}: signed by its certificate, whose private key is gone");
        }

        foreach (var table in Read)
        {
            role.ShouldNotContain(permission => permission.StartsWith(table + " ", StringComparison.Ordinal), table);
        }

        (await RetentionSignatureReader.FindAsync(
                connection, inventory, TestDatabase.Classification, await TableCatalogReader.ReadAsync(connection, null, Token), Token))
            .ShouldBeEmpty("the verification of the migrator agrees");
    }

    [Fact]
    public async Task SEC_002_each_read_returns_only_the_rows_of_the_tenant_of_the_session_and_fails_without_it_or_with_another()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        var b = await WorldAsync(database, TestDatabase.TenantB);
        await using var tenantA = await database.OpenAsync(TestDatabase.TenantA);
        await using var noTenant = await database.OpenAsync();

        await using (DatabasePermissionsTests.ImpersonateAsync(tenantA, RetentionUser))
        {
            foreach (var table in Read)
            {
                (await Should.ThrowAsync<SqlException>(() => RowsAsync(tenantA, $"SELECT TOP (1) TenantId FROM {table};"))).Number
                    .ShouldBe(229, $"{table}: the role does not read it directly");
            }

            foreach (var table in new[] { "compl.RetentionRun", "org.Employee", "org.Employment", "org.EmployeeAssignment" })
            {
                (await Should.ThrowAsync<SqlException>(() => RowsAsync(tenantA, $"UPDATE {table} SET TenantId = TenantId WHERE 1 = 0;"))).Number
                    .ShouldBe(229, $"{table}: nor writes it (TST-119 (k))");
            }

            foreach (var (call, world) in new[] { (Calls(a, TestDatabase.TenantA), a), (Calls(b, TestDatabase.TenantA), b) })
            {
                foreach (var (procedure, parameters) in call.Where(call => world == a || call.Procedure != "retention.usp_ListLegalHolds"))
                {
                    var rows = await CallAsync(tenantA, procedure, parameters);
                    if (world == a)
                    {
                        rows.ShouldNotBeEmpty($"{procedure}: the rows of A with the context of A");
                    }
                    else
                    {
                        rows.Where(static row => !row.StartsWith('#')).ShouldBeEmpty($"{procedure}: the ids of B are no rows of A");
                    }
                }
            }

            foreach (var (procedure, parameters) in Calls(b, TestDatabase.TenantB))
            {
                (await Should.ThrowAsync<SqlException>(() => CallAsync(tenantA, procedure, parameters))).Number
                    .ShouldBe(52000, $"{procedure}: with the context of A, the tenant of B fails before reading");
            }

            foreach (var (procedure, parameters) in Calls(a, null))
            {
                (await Should.ThrowAsync<SqlException>(() => CallAsync(tenantA, procedure, parameters))).Number.ShouldBe(52001, $"{procedure}: no tenant");
            }
        }

        // The rows themselves: the columns the pipeline and IsHeld() use, of A only.
        await using (DatabasePermissionsTests.ImpersonateAsync(tenantA, RetentionUser))
        {
            var calls = Calls(a, TestDatabase.TenantA).ToDictionary(static call => call.Procedure, static call => call.Parameters);
            (await CallAsync(tenantA, "retention.usp_GetRetentionRun", calls["retention.usp_GetRetentionRun"])).ShouldBe(["Completed|{}"]);
            (await CallAsync(tenantA, "retention.usp_GetArcoResolution", calls["retention.usp_GetArcoResolution"])).ShouldHaveSingleItem()
                .ShouldStartWith($"Answered|{a.Ana}|");
            (await CallAsync(tenantA, "retention.usp_FindArcoCommandRun", calls["retention.usp_FindArcoCommandRun"])).ShouldBe([$"3|1|{new string('a', 64)}"]);
            (await CallAsync(tenantA, "retention.usp_ListLegalHolds", calls["retention.usp_ListLegalHolds"])).ShouldBe(
                [$"{a.Hold}|WorkSite|{a.Structure.Merida}|null|null|Active|{Hr}|2026-12-01 16:00:00|Location"], "the released hold is not read");
            var placements = await CallAsync(tenantA, "retention.usp_GetHoldPlacements", calls["retention.usp_GetHoldPlacements"]);
            (placements.Count, placements[0], placements[1], placements[3], placements[4]).ShouldBe((5, $"{a.Ana}", "#1", "#2", $"{a.Structure.Merida}|2026-01-01|null"));
            placements[2].ShouldEndWith($"|{a.Structure.Alfa}|2026-01-01|null", Case.Sensitive, "the worker, their labour relation and their adscription: nothing else");
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(noTenant, RetentionUser))
        {
            foreach (var (procedure, parameters) in Calls(a, TestDatabase.TenantA))
            {
                (await Should.ThrowAsync<SqlException>(() => CallAsync(noTenant, procedure, parameters))).Number
                    .ShouldBe(52000, $"{procedure}: without a context of tenant it fails without rows");
            }
        }

        // Another identity of the application cannot run them.
        await DatabasePermissionsTests.CreateUserInRoleAsync(tenantA, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(tenantA, "test_api"))
        {
            foreach (var (procedure, parameters) in Calls(a, TestDatabase.TenantA))
            {
                (await Should.ThrowAsync<SqlException>(() => CallAsync(tenantA, procedure, parameters))).Number.ShouldBe(229, procedure);
            }
        }
    }

    [Fact]
    public async Task D28_in_the_retention_host_IsHeld_and_the_account_of_a_worker_are_read_only_through_the_signed_procedures_with_the_real_role()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        var b = await WorldAsync(database, TestDatabase.TenantB);
        await using var retention = RetentionHost(await LoginAsync(database), signed: true);
        await using var direct = RetentionHost(await LoginAsync(database), signed: false);

        var ana = PersonalDataSubject.Of(EmployeeId.From(a.Ana));
        var bruno = PersonalDataSubject.Of(EmployeeId.From(a.Bruno));
        (await IsHeldAsync(retention, ana, DataCategory.Location, March2026)).Holds.ShouldBe([a.Hold], "Ana was at Mérida in March 2026 (her adscription)");
        (await IsHeldAsync(retention, ana, DataCategory.Selfie, March2026)).ShouldBe(LegalHoldVerdict.NotHeld, "a category the hold does not name");
        (await IsHeldAsync(retention, bruno, DataCategory.Location, March2026)).ShouldBe(LegalHoldVerdict.NotHeld, "Bruno was at Cancún");
        (await IsHeldAsync(retention, bruno, DataCategory.Location, new DateInterval(new LocalDate(2025, 6, 1), new LocalDate(2025, 6, 30))))
            .Holds.ShouldBe([a.Hold], "before his adscription Bruno cannot be placed: a hold of a work site holds it (it fails closed)");
        (await IsHeldAsync(retention, PersonalDataSubject.Of(EmployeeId.From(b.Ana)), DataCategory.Location, March2026))
            .ShouldBe(LegalHoldVerdict.Unresolved, "a worker of B is not one of A: the placements of B are never read");
        (await IsHeldAsync(retention, PersonalDataSubject.Of(EmployeeId.From(Guid.CreateVersion7())), DataCategory.Location, null)).ShouldBe(LegalHoldVerdict.Unresolved);

        // What only a hold of a legal entity, a hold with a period and a hold without categories read of the signed rows (review of #518, 5032646856): the
        // labour relations, the two ends of the period and a hold with no category.
        var (employer, otherEmployer, period, everything) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantA,
            LegalHoldQueriesTests.HoldOf(employer, ("ScopeType", "'Employer'"), ("ScopeId", $"'{a.Structure.Alfa}'")),
            LegalHoldQueriesTests.CategoryOf(employer, "Selfie"),
            LegalHoldQueriesTests.HoldOf(otherEmployer, ("ScopeType", "'Employer'"), ("ScopeId", $"'{Guid.CreateVersion7()}'")),
            LegalHoldQueriesTests.CategoryOf(otherEmployer, "Account"),
            LegalHoldQueriesTests.HoldOf(period, ("ScopeId", $"'{a.Ana}'"), ("PeriodFrom", "'2026-03-10'"), ("PeriodTo", "'2026-03-20'")),
            LegalHoldQueriesTests.CategoryOf(period, "TimeRecord"),
            LegalHoldQueriesTests.HoldOf(everything, ("ScopeId", $"'{a.Bruno}'")));
        (await IsHeldAsync(retention, ana, DataCategory.Selfie, March2026)).Holds.ShouldBe([employer], "Ana works for Alfa (her labour relation)");
        (await IsHeldAsync(retention, ana, DataCategory.Account, March2026)).ShouldBe(LegalHoldVerdict.NotHeld, "nor for another legal entity");
        (await IsHeldAsync(retention, ana, DataCategory.TimeRecord, March2026)).Holds.ShouldBe([period], "March meets the period");
        (await IsHeldAsync(retention, ana, DataCategory.TimeRecord, new DateInterval(new LocalDate(2026, 3, 1), new LocalDate(2026, 3, 9))))
            .ShouldBe(LegalHoldVerdict.NotHeld, "before the period");
        (await IsHeldAsync(retention, ana, DataCategory.TimeRecord, new DateInterval(new LocalDate(2026, 3, 21), new LocalDate(2026, 3, 31))))
            .ShouldBe(LegalHoldVerdict.NotHeld, "after the period");
        (await IsHeldAsync(retention, bruno, DataCategory.Location, March2026)).Holds.ShouldBe([everything], "a hold read without categories holds every category");

        (await InTransactionAsync(retention, services => services.GetRequiredService<IEmployeeAccounts>().FindUserAsync(EmployeeId.From(a.Ana), Token).AsTask()))
            .ShouldBe(UserId.From(a.AnaUser));
        (await InTransactionAsync(retention, services => services.GetRequiredService<IEmployeeAccounts>().FindUserAsync(EmployeeId.From(b.Ana), Token).AsTask()))
            .ShouldBeNull("the account of the worker of B is not of A");
        await Should.ThrowAsync<NotSupportedException>(
            () => InTransactionAsync(retention, services => services.GetRequiredService<IEmployeeAccounts>().FindActiveUserAsync(EmployeeId.From(a.Ana), Token).AsTask()));

        // Outside the transaction of a command the session has no tenant of its own: the signed read fails instead of opening a connection.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = retention.CreateAsyncScope();
            await Should.ThrowAsync<InvalidOperationException>(
                async () => await scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>().IsHeldAsync(TestDatabase.TenantA, ana, DataCategory.Location, null, Token));
        }

        // Control: with the reads of every other host, the same role reaches none of those tables.
        (await Should.ThrowAsync<SqlException>(() => IsHeldAsync(direct, ana, DataCategory.Location, March2026))).Number.ShouldBe(229);
        (await Should.ThrowAsync<SqlException>(
            () => InTransactionAsync(direct, services => services.GetRequiredService<IEmployeeAccounts>().FindUserAsync(EmployeeId.From(a.Ana), Token).AsTask()))).Number
            .ShouldBe(229);
    }

    [Fact]
    public async Task D56_in_the_retention_host_the_pipeline_reads_the_run_the_resolution_and_what_was_executed_only_through_the_signed_procedures()
    {
        await using var database = await DatabaseAsync();
        var a = await WorldAsync(database, TestDatabase.TenantA);
        var b = await WorldAsync(database, TestDatabase.TenantB);
        var (request, sha) = await PersonalDataPipelineTests.AnsweredRequestAsync(database, a.Ana);
        var run = await PersonalDataPipelineTests.RunningRunAsync(database);
        await using var retention = RetentionHost(await LoginAsync(database), signed: true);
        await using var direct = RetentionHost(await LoginAsync(database), signed: false);

        // The run: unknown, of another tenant, already recorded for the category and measure, unreadable, closed.
        (await SendAsync(retention, Expire(Guid.CreateVersion7()))).Error!.Code.ShouldBe(PersonalDataPipeline.RetentionRunNotFound);
        (await SendAsync(retention, Expire(b.Run))).Error!.Code.ShouldBe(PersonalDataPipeline.RetentionRunNotFound, "the run of B is not one of A");
        await ExecuteAsync(database, $"UPDATE compl.RetentionRun SET SummaryJson = N'{{\"Location\":{{\"Delete\":{{\"items\":4,\"held\":2,\"outputSha256\":\"{new string('b', 64)}\"}}}}}}' WHERE Id = '{run}';");
        var recorded = (await SendAsync(retention, Expire(run))).Value;
        (recorded.AlreadyDone, recorded.ItemCount, recorded.HeldCount, Convert.ToHexStringLower(recorded.OutputSha256.Span)).ShouldBe((true, 4, 2, new string('b', 64)));
        await ExecuteAsync(database, $"UPDATE compl.RetentionRun SET SummaryJson = N'{{\"Location\":1}}' WHERE Id = '{run}';");
        (await SendAsync(retention, Expire(run))).Error!.Code.ShouldBe(PersonalDataPipeline.RetentionRunSummaryUnreadable);
        (await SendAsync(retention, Expire(a.Run))).Error!.Code.ShouldBe(PersonalDataPipeline.RetentionRunClosed);

        // The request: unknown, of another tenant, another resolution, a measure it does not order, already executed, not answered.
        (await SendAsync(retention, Arco(Guid.CreateVersion7(), sha, PersonalDataOperation.Suppress))).Error!.Code.ShouldBe(PersonalDataPipeline.ArcoRequestNotFound);
        (await SendAsync(retention, Arco(b.Request, sha, PersonalDataOperation.Suppress))).Error!.Code.ShouldBe(PersonalDataPipeline.ArcoRequestNotFound);
        (await SendAsync(retention, Arco(request, new byte[32], PersonalDataOperation.Suppress))).Error!.Code.ShouldBe(PersonalDataPipeline.ArcoResolutionMismatch);
        (await SendAsync(retention, Arco(request, sha, PersonalDataOperation.Block))).Error!.Code.ShouldBe(PersonalDataPipeline.ArcoMeasureNotResolved);
        await ExecuteAsync(database, Executed(request, sha, dryRun: true, items: 9, output: 'd'));
        var effected = ArcoVocabulary.EventRows.Single(static row => row.From == ArcoRequestStatus.Answered && row.To == ArcoRequestStatus.Effected);
        await ExecuteAsync(database, $"""
            INSERT INTO compl.ArcoRequestEvent (Id, TenantId, ArcoRequestId, Act, FromStatus, ToStatus, ActedAs, ActorKind, ActorUserId, RecordedAtUtc)
            VALUES ('{Guid.CreateVersion7()}', @tenant, '{request}', '{effected.Act}', 'Answered', 'Effected', '{effected.Part}', 'User', '{Hr}', '2027-07-20T17:00:00');
            UPDATE compl.ArcoRequest SET Status = 'Effected', ClosedAtUtc = '2027-07-20T17:00:00' WHERE Id = '{request}';
            """);
        (await SendAsync(retention, Arco(request, sha, PersonalDataOperation.Suppress))).Error!.Code
            .ShouldBe(PersonalDataPipeline.ArcoRequestNotAnswered, "a dry run is no execution, and the request is no longer answered");
        await ExecuteAsync(database, Executed(request, sha, dryRun: false, items: 5, output: 'c'));
        var executed = (await SendAsync(retention, Arco(request, sha, PersonalDataOperation.Suppress))).Value;
        (executed.AlreadyDone, executed.ItemCount, executed.HeldCount, Convert.ToHexStringLower(executed.OutputSha256.Span))
            .ShouldBe((true, 5, 0, new string('c', 64)), "the real execution, read before the state of the request");

        // Control: with the reads of every other host, the same role reaches none of those tables.
        (await Should.ThrowAsync<SqlException>(() => SendAsync(direct, Expire(run)))).Number.ShouldBe(229);
        (await Should.ThrowAsync<SqlException>(() => SendAsync(direct, Arco(request, sha, PersonalDataOperation.Suppress)))).Number.ShouldBe(229);
    }

    // What every procedure is called with for the rows of a world, in the context given as @TenantId (none: NULL).
    private static List<(string Procedure, (string Name, object? Value)[] Parameters)> Calls(World world, TenantId? tenant)
    {
        object? id = tenant is { } value ? value.Value : null;
        return
        [
            ("retention.usp_GetRetentionRun", [("@TenantId", id), ("@RetentionRunId", world.Run)]),
            ("retention.usp_GetArcoResolution", [("@TenantId", id), ("@ArcoRequestId", world.Request)]),
            ("retention.usp_FindArcoCommandRun", [("@TenantId", id), ("@ArcoRequestId", world.Request), ("@Measure", "Suppress"), ("@DataCategory", "Location")]),
            ("retention.usp_ListLegalHolds", [("@TenantId", id)]),
            ("retention.usp_GetHoldPlacements", [("@TenantId", id), ("@EmployeeId", world.Ana)]),
        ];
    }

    private static ExpirePersonalDataCommand Expire(Guid run) => new(
        TestDatabase.TenantA, run, DataCategory.Location, RetentionMeasure.Delete, new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 6, 1, 0, 0)), DryRun: false);

    private static ExecuteArcoMeasureCommand Arco(Guid request, byte[] sha, PersonalDataOperation operation) =>
        new(TestDatabase.TenantA, request, sha, DataCategory.Location, operation, UserId.From(Guid.CreateVersion7()), DryRun: false);

    // An execution of the suppression of Location, real or a dry run, with no item held and an output of one repeated hex digit (@tenant is the tenant
    // of the connection).
    private static string Executed(Guid request, byte[] sha, bool dryRun, int items, char output) => $"""
        INSERT INTO compl.ArcoCommandRun (Id, TenantId, ArcoRequestId, ResolutionSha256, Measure, DataCategory, IsDryRun, OperatorUserId, StartedAtUtc,
            CompletedAtUtc, ItemCount, HeldCount, OutputSha256)
        VALUES (NEWID(), @tenant, '{request}', 0x{Convert.ToHexString(sha)}, 'Suppress', 'Location', {(dryRun ? 1 : 0)}, '{Hr}', '2027-07-16T10:00:00',
            '2027-07-16T10:00:01', {items}, 0, 0x{new string(output, 64)});
        """;

    private static async Task<LegalHoldVerdict> IsHeldAsync(ServiceProvider services, PersonalDataSubject subject, DataCategory category, DateInterval? days) =>
        await InTransactionAsync(
            services, scope => scope.GetRequiredService<ILegalHoldQueries>().IsHeldAsync(TestDatabase.TenantA, subject, category, days, Token).AsTask());

    // One call in the tenant of A, in the transaction of the unit of work of its scope, as the pipeline makes it.
    private static async Task<T> InTransactionAsync<T>(ServiceProvider services, Func<IServiceProvider, Task<T>> call)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<T>(
            async _ => Result.Success(await call(scope.ServiceProvider)), Token);
        return result.Value;
    }

    private static async Task<Result<PersonalDataReport>> SendAsync(ServiceProvider services, ICommand<PersonalDataReport> command)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, Token);
    }

    // The modules of the Worker over a connection of the real role, with the reads of the retention host (Jornada.Worker RetentionHost.AddRetentionReads)
    // or without them (the reads of every other host).
    internal static ServiceProvider RetentionHost(string connectionString, bool signed, Action<IServiceCollection>? more = null) =>
        TestDatabase.BuildServices(connectionString, services =>
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddPlatformModule();
        services.AddScoped<ITenantMembers>(_ => new LegalHoldQueriesTests.Members(new Dictionary<UserId, EmployeeId?>()));
        services.AddOrganizationModule();
        services.AddComplianceModule();
        services.AddAuditLogOfTheHost();
        services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
        if (signed)
        {
            services.AddSignedEmployeeAccounts().AddComplianceRetentionHost().AddIntegrityRetentionHost();
        }

        more?.Invoke(services);
    });

    // Platform, Organization, the identity, Compliance, Integrity and TimeTracking: every object of the procedures exists, so the migrator signs them all;
    // and a member of the role without login, to impersonate.
    private async Task<TestDatabase> DatabaseAsync()
    {
        var database = await TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true, withPunches: true);
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, RetentionUser, "jornada_retention_role");
        return database;
    }

    /// <summary>A login of <c>jornada_retention_role</c> and only of it, and its connection string.</summary>
    internal static async Task<string> LoginAsync(TestDatabase database)
    {
        var login = "ret_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE jornada_retention_role ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }

    // In a tenant: Alfa with Mérida and Cancún, Ana at Mérida with an account and Bruno at Cancún; a hold of Location on Mérida and a released one; a
    // completed run; and an answered request of Ana with a real execution of its suppression of Location.
    private static async Task<World> WorldAsync(TestDatabase database, TenantId tenant)
    {
        var (ana, bruno, anaUser, hold, released, run, request) =
            (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var structure = await LegalHoldQueriesTests.StructureAsync(database, tenant, ana, bruno);
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            tenant,
            LegalHoldQueriesTests.HoldOf(hold, ("ScopeType", "'WorkSite'"), ("ScopeId", $"'{structure.Merida}'"), ("PlacedByUserId", $"'{Hr}'")),
            LegalHoldQueriesTests.CategoryOf(hold, "Location"),
            LegalHoldQueriesTests.HoldOf(
                released, ("ScopeId", $"'{ana}'"), ("Status", "'Released'"), ("ReleasedByUserId", $"'{Hr}'"), ("ReleasedAtUtc", "'2026-12-02T16:00:00'"),
                ("ReleaseReason", "N'Sentencia firme'")),
            LegalHoldQueriesTests.CategoryOf(released, "TimeRecord"),
            "INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson) "
            + $"VALUES ('{run}', @tenant, '2026-12-13', '2026-12-13T09:00:00', '2026-12-13T09:10:00', 'Completed', N'{{}}');",
            $"""
            INSERT INTO compl.ArcoRequest (Id, TenantId, FolioNumber, Folio, Kind, Controller, Intake, Channel, SubjectEmployeeId, RequesterIsSubject,
                ReceivedAtUtc, ReceivedDate, Status, PreventiveAlertDate, ResponseDueDate, AnsweredAtUtc, OutcomeCode, EffectDueDate, CreatedByUserId)
            VALUES ('{request}', @tenant, 90, 'A-0090', 'Cancellation', 'Employer', 'HumanResources', 'Email', '{ana}', 1, '2027-07-01T15:00:00', '2027-07-01',
                'Answered', '2027-07-22', '2027-07-29', '2027-07-15T17:00:00', 'Granted', '2027-08-05', '{Hr}');
            """,
            $"""
            INSERT INTO compl.ArcoResolution (TenantId, ArcoRequestId, CanonicalVersion, DecidedByUserId, DecidedAtUtc, OutcomeCode, CanonicalJson, ResolutionSha256)
            VALUES (@tenant, '{request}', 1, '{Hr}', '2027-07-15T17:00:00', 'Granted', N'{EmptyJson}', 0x{new string('e', 64)});
            """,
            $"""
            INSERT INTO compl.ArcoCommandRun (Id, TenantId, ArcoRequestId, ResolutionSha256, Measure, DataCategory, IsDryRun, OperatorUserId, StartedAtUtc,
                CompletedAtUtc, ItemCount, HeldCount, OutputSha256)
            VALUES (NEWID(), @tenant, '{request}', 0x{new string('e', 64)}, 'Suppress', 'Location', 0, '{Hr}', '2027-07-16T11:00:00', '2027-07-16T11:00:01', 3, 1,
                0x{new string('a', 64)});
            """);
        await using (var connection = await database.OpenAsync())
        {
            await CorrectionNotificationsTests.AddAccountAsync(connection, tenant, anaUser, ana, "Active");
        }

        return new World(ana, bruno, anaUser, hold, run, request, structure);
    }

    private static async Task ExecuteAsync(TestDatabase database, string statement)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBeGreaterThan(0, statement);
    }

    // Every result set of the procedure, its rows as columns joined by '|' and each later set after a line "#n": null, lower-case hex for binary,
    // invariant text for the rest.
    private static async Task<List<string>> CallAsync(SqlConnection connection, string procedure, (string Name, object? Value)[] parameters)
    {
        await using var command = new SqlCommand(procedure, connection) { CommandType = System.Data.CommandType.StoredProcedure };
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return await ReadAsync(command);
    }

    private static async Task<List<string>> RowsAsync(SqlConnection connection, string query)
    {
        await using var command = new SqlCommand(query, connection);
        return await ReadAsync(command);
    }

    private static async Task<List<string>> PermissionsAsync(SqlConnection connection, string principal) =>
        await RowsAsync(connection, $"""
            SELECT ISNULL(OBJECT_SCHEMA_NAME(major_id) + N'.' + OBJECT_NAME(major_id), class_desc) + ISNULL(N'(' + COL_NAME(major_id, NULLIF(minor_id, 0)) + N')', N'')
                   + N' ' + permission_name + N' ' + state
            FROM sys.database_permissions WHERE grantee_principal_id = DATABASE_PRINCIPAL_ID(N'{principal}');
            """);

    private static async Task<List<string>> ReadAsync(SqlCommand command)
    {
        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        var set = 0;
        do
        {
            if (set > 0)
            {
                rows.Add($"#{set}");
            }

            while (await reader.ReadAsync(Token))
            {
                rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => reader.IsDBNull(column) ? "null"
                    : reader.GetValue(column) switch
                    {
                        byte[] bytes => Convert.ToHexStringLower(bytes),
                        DateTime { TimeOfDay.Ticks: 0 } day when reader.GetDataTypeName(column) == "date" => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        DateTime instant => instant.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                        var value => Convert.ToString(value, CultureInfo.InvariantCulture),
                    })));
            }

            set++;
        }
        while (await reader.NextResultAsync(Token));

        return rows;
    }

    private sealed record World(Guid Ana, Guid Bruno, Guid AnaUser, Guid Hold, Guid Run, Guid Request, LegalHoldQueriesTests.Structure Structure);
}
