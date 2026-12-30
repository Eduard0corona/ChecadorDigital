using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Notifications;
using Jornada.Modules.Notifications.Templates;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The handlers of the category <c>Notifications</c> (D56; 06 §8: <c>notif.Notification</c> and <c>notif.NotificationDelivery</c>, 90 days, DELETE; 08 §4.10;
/// BLK-F1-021 part 21e-1) and the signed boundary of their suppression, <c>retention.usp_SuppressNotifications</c> (BLK-F1-033 part 33g-1f-2b; ADR-IMP-015;
/// delegated resolution of the owner of 25-dic-2026 on #527, open question 120). The boundary, called by a real login of <c>jornada_retention_role</c>,
/// checks the parameters, the context, the lock and the authorization of the operation, and then refuses both branches with a 52002 of their own: the ARCO
/// request until the recipient has a verifiable historical attribution (open question 116; identity and 33h/TST-098), the run until BLK-F2-001. Its
/// certificate cannot delete, update or read <c>notif</c>, and the role has no direct DML on either table any more. The handlers ask it before any row or
/// account is read, dry run included, so nothing is erased, counted or credited; the access still delivers, with the identity of the application.
/// </summary>
/// <remarks>
/// Not here, because they need what this part does not have: the historical attribution of the recipient (33h/TST-098), the policy of the run
/// (BLK-F2-001), and the legal holds evaluated inside the procedure under its lock (open questions 111 and 114), which are the conditions to enable it.
/// </remarks>
[Trait("TST", "TST-119")]
public sealed class NotificationRetentionTests(SqlServerFixture sql)
{
    private const string Notifications = "notif.Notification";
    private const string Deliveries = "notif.NotificationDelivery";
    private const string Procedure = "retention.usp_SuppressNotifications";
    private const string AppUser = "test_app_ntf";
    private const string RetentionUser = "test_retention_ntf";

    // What tells the branches of 52002 apart: each answer carries its own and none of the others.
    private const string Lock = "con el candado de los legal holds del tenant";
    private const string RequestUnknown = "la solicitud no existe en esta organización o no tiene su resolución autorizada";
    private const string RequestNotOrdered = "no ordena una sola vez la supresión de Notifications";
    private const string RequestNotAnswered = "la solicitud no está respondida";
    private const string RequestDeferred = "atribución histórica verificable del destinatario";
    private const string RunGone = "la corrida no existe en esta organización o ya terminó";
    private const string RunDeferred = "BLK-F2-001";

    private static readonly string[] Branches = [Lock, RequestUnknown, RequestNotOrdered, RequestNotAnswered, RequestDeferred, RunGone, RunDeferred];

    private static readonly Instant Now = Instant.FromUtc(2027, 3, 1, 18, 0);
    private static readonly Instant Cutoff = Now - Duration.FromDays(90);
    private static readonly DateTime CutoffUtc = Cutoff.ToDateTimeUtc();
    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000004f9"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TST_119_e_the_signed_boundary_refuses_both_branches_with_their_own_52002_after_authorizing_them_and_its_certificate_cannot_touch_notif()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var before = await SnapshotAsync(database);
        var (location, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 11, "Cancellation", ("Location", "Suppress"));
        var (deliver, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 12, "Access", ("Notifications", "Deliver"));
        var (closed, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 13, "Cancellation", ("Notifications", "Suppress"));
        await CloseAsync(database, closed);
        var run = await RunAsync(database, "Running");
        var completed = await RunAsync(database, "Completed");
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, AppUser, "jornada_app_role");
        }

        // Only the role executes it: the identity of the API gets 229 before the procedure runs.
        (await RawAsync(database, Request(world.AnaRequest), user: AppUser)).Error.ShouldBe(229);

        (await RawAsync(database, [("@TenantId", null), ("@ArcoRequestId", world.AnaRequest)])).Error.ShouldBe(52001, "no tenant");
        (await RawAsync(database, [("@TenantId", TestDatabase.TenantA.Value)])).Error.ShouldBe(52001, "neither a run nor a request");
        (await RawAsync(database, [.. Request(world.AnaRequest), ("@RecordedBefore", CutoffUtc)])).Error.ShouldBe(52001, "a request with a cutoff");
        (await RawAsync(database, [.. Request(world.AnaRequest), ("@RetentionRunId", run)])).Error.ShouldBe(52001, "a run and a request");
        (await RawAsync(database, Request(world.AnaRequest), context: false)).Error.ShouldBe(52000, "no context");
        (await RawAsync(database, Request(world.AnaRequest), contextTenant: TestDatabase.TenantB)).Error.ShouldBe(52000, "the context of B");
        ShouldBeOnly(await RawAsync(database, Request(world.AnaRequest), locked: false), Lock, "without the lock");
        ShouldBeOnly(await RawAsync(database, Request(world.AnaRequest), transaction: false), Lock, "outside a transaction");

        // An operation the contract does not authorize is refused as such, not as deferred.
        foreach (var (request, expected, why) in new[]
        {
            (Guid.CreateVersion7(), RequestUnknown, "unknown"), (world.BRequest, RequestUnknown, "of tenant B"), (location, RequestNotOrdered, "only Location"),
            (deliver, RequestNotOrdered, "an access"), (closed, RequestNotAnswered, "effected, no longer answered"),
        })
        {
            foreach (var ids in new[] { null, $"[\"{world.AnaFirst}\"]" })
            {
                ShouldBeOnly(await RawAsync(database, Request(request, ids)), expected, $"{why}, ids {ids ?? "none"}");
            }
        }

        // Open question 120: Ana's request is answered and its authorized resolution orders Notifications/Suppress once; the listing and the erasing call
        // are refused all the same until the historical attribution, with no personal datum or id in the message.
        foreach (var ids in new[] { null, $"[\"{world.AnaFirst}\",\"{world.AnaSecond}\"]" })
        {
            var answer = await RawAsync(database, Request(world.AnaRequest, ids));
            ShouldBeOnly(answer, RequestDeferred, $"an authorized Notifications/Suppress, ids {ids ?? "none"}");
            foreach (var personal in new object[] { world.Ana, world.AnaUser, world.AnaRequest, world.AnaFirst })
            {
                answer.Message.ShouldNotContain(Convert.ToString(personal, CultureInfo.InvariantCulture)!, Case.Insensitive);
            }
        }

        // A run in progress is refused by the deferral (by age or by people, listing or erasing); one that ended or does not exist, by the check of its state.
        foreach (var (cutoff, ids) in new (DateTime?, string?)[]
        {
            (CutoffUtc, null), (null, null), (CutoffUtc, $"[\"{world.Old}\"]"), (new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Utc), null),
        })
        {
            ShouldBeOnly(await RawAsync(database, Run(run, cutoff, ids)), RunDeferred, $"a run in progress, cutoff {cutoff?.ToString("O", CultureInfo.InvariantCulture) ?? "none"}");
        }

        ShouldBeOnly(await RawAsync(database, Run(completed, CutoffUtc)), RunGone, "a run that ended");
        ShouldBeOnly(await RawAsync(database, Run(Guid.CreateVersion7(), CutoffUtc)), RunGone, "a run that does not exist");

        // The user of the certificate reads the state of the run and of the request and the resolution, nothing of notif, identity, the log or the holds.
        var signer = await SignerAsync(database);
        (await PermissionsOfAsync(database, signer)).ShouldBe(
            [
                "compl.ArcoRequest|SELECT|Id", "compl.ArcoRequest|SELECT|Status", "compl.ArcoRequest|SELECT|TenantId",
                "compl.ArcoResolution|SELECT|ArcoRequestId", "compl.ArcoResolution|SELECT|CanonicalJson", "compl.ArcoResolution|SELECT|TenantId",
                "compl.RetentionRun|SELECT|Id", "compl.RetentionRun|SELECT|Status", "compl.RetentionRun|SELECT|TenantId",
            ],
            ignoreOrder: true);

        // Even with a residual DELETE on both tables granted to it, the boundary refuses the authorized request: the refusal is the code, not only the
        // missing permission.
        await AsOwnerAsync(database, $"GRANT DELETE ON notif.NotificationDelivery TO [{signer}]; GRANT DELETE ON notif.Notification TO [{signer}];");
        ShouldBeOnly(await RawAsync(database, Request(world.AnaRequest, $"[\"{world.AnaFirst}\"]")), RequestDeferred, "with a residual DELETE");
        ShouldBeOnly(await RawAsync(database, Run(run, CutoffUtc, $"[\"{world.Old}\"]")), RunDeferred, "with a residual DELETE");
        await AsOwnerAsync(database, $"REVOKE DELETE ON notif.NotificationDelivery FROM [{signer}]; REVOKE DELETE ON notif.Notification FROM [{signer}];");

        (await SnapshotAsync(database)).ShouldBe(before, "nothing of notif changed, in A or in B");
    }

    [Fact]
    public async Task SEC_004_a_real_login_of_the_retention_role_has_no_direct_dml_on_the_notifications_or_their_deliveries_with_or_without_the_purge_mode()
    {
        // Open questions 120 and 122: the three direct grants of both tables are retired in the same cut; the role reaches them only through the boundary.
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var before = await SnapshotAsync(database);
        await using var login = new SqlConnection(await RetentionReadsTests.LoginAsync(database));
        await login.OpenAsync(Token);
        await AppendOnlyTests.ExecuteAsync(login, $"EXEC sys.sp_set_session_context @key = N'TenantId', @value = '{TestDatabase.TenantA.Value}', @read_only = 1;");
        foreach (var purge in new[] { false, true })
        {
            if (purge)
            {
                await AppendOnlyTests.ExecuteAsync(login, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'Retention';");
            }

            foreach (var statement in new[]
            {
                "SELECT TOP (1) Id FROM notif.Notification;", $"UPDATE notif.Notification SET ReadAtUtc = ReadAtUtc WHERE Id = '{world.AnaFirst}';",
                $"DELETE FROM notif.Notification WHERE Id = '{world.AnaFirst}';", "SELECT TOP (1) NotificationId FROM notif.NotificationDelivery;",
                $"UPDATE notif.NotificationDelivery SET Attempts = Attempts WHERE NotificationId = '{world.AnaFirst}';",
                $"DELETE FROM notif.NotificationDelivery WHERE NotificationId = '{world.AnaFirst}';",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(login, statement))).Number.ShouldBe(229, $"{statement} (purge mode {purge})");
            }
        }

        (await SnapshotAsync(database)).ShouldBe(before);
    }

    [Fact]
    public async Task PA_120_through_the_pipeline_with_a_real_login_the_suppression_and_the_term_fail_closed_at_the_boundary_before_the_account_is_read_and_keep_every_row()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var run = await RunAsync(database, "Running");
        var before = await SnapshotAsync(database);
        var compliance = await ComplianceRowsAsync(database);
        await using var retention = RetentionReadsTests.RetentionHost(
            await RetentionReadsTests.LoginAsync(database), signed: true, static services => services.AddNotificationsModule());

        // The ARCO request: with the real recipients of Organization, the account of the worker would be read through the current link of
        // identity.TenantMembership, which the role cannot read (229). The answer is the 52002 of the boundary instead: it was asked first, dry run
        // included. Another attempt after the rollback answers the same.
        foreach (var dryRun in new[] { true, false, false })
        {
            var refused = await Should.ThrowAsync<SqlException>(() => SendAsync(
                retention,
                new ExecuteArcoMeasureCommand(TestDatabase.TenantA, world.AnaRequest, world.AnaSha, DataCategory.Notifications, PersonalDataOperation.Suppress, Hr, dryRun)));
            ShouldBeOnly((refused.Number, refused.Message), RequestDeferred, $"dry run {dryRun}");
            refused.Message.ShouldNotContain("TenantMembership", Case.Sensitive, "the current link is never reached");
        }

        // The run by term (by age), dry run or not.
        foreach (var dryRun in new[] { true, false })
        {
            var refused = await Should.ThrowAsync<SqlException>(() => SendAsync(
                retention,
                new ExpirePersonalDataCommand(TestDatabase.TenantA, run, DataCategory.Notifications, RetentionMeasure.Delete, new RetentionSelection.RecordedBefore(Cutoff), dryRun)));
            ShouldBeOnly((refused.Number, refused.Message), RunDeferred, $"dry run {dryRun}");
        }

        // Nothing erased in A or B, no effect recorded: no run of the command, no purge log, no audit entry, no summary of the run.
        (await SnapshotAsync(database)).ShouldBe(before);
        (await ComplianceRowsAsync(database)).ShouldBe(compliance);
    }

    [Fact]
    public async Task PA_120_each_store_asks_the_boundary_itself_so_the_deliveries_never_answer_an_empty_result_that_hides_the_refusal_of_the_notifications()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var run = await RunAsync(database, "Running");
        var before = await SnapshotAsync(database);
        var accounts = new Accounts();
        var holds = new Holds();
        await using var retention = RetentionReadsTests.RetentionHost(await RetentionReadsTests.LoginAsync(database), signed: true, services =>
        {
            services.AddNotificationsModule();
            services.Replace(ServiceDescriptor.Singleton<IRecipientQueries>(accounts));
        });
        var subject = PersonalDataSubject.Of(EmployeeId.From(world.Ana));

        foreach (var store in new[] { Notifications, Deliveries })
        {
            foreach (var dryRun in new[] { true, false })
            {
                var suppress = await Should.ThrowAsync<SqlException>(() => HandlerAsync(
                    retention, store, handler => handler.SuppressAsync(new(TestDatabase.TenantA, world.AnaRequest, subject, dryRun, holds), Token)));
                ShouldBeOnly((suppress.Number, suppress.Message), RequestDeferred, $"{store}, suppression, dry run {dryRun}");
                foreach (var selection in new RetentionSelection[] { new RetentionSelection.RecordedBefore(Cutoff), new RetentionSelection.OfSubjects(subject) })
                {
                    var expire = await Should.ThrowAsync<SqlException>(() => HandlerAsync(
                        retention, store, handler => handler.ExpireAsync(new(TestDatabase.TenantA, run, RetentionMeasure.Delete, selection, dryRun, holds), Token)));
                    ShouldBeOnly((expire.Number, expire.Message), RunDeferred, $"{store}, term {selection.GetType().Name}, dry run {dryRun}");
                }
            }

            var unlocked = await Should.ThrowAsync<SqlException>(() => HandlerAsync(
                retention, store, handler => handler.SuppressAsync(new(TestDatabase.TenantA, world.AnaRequest, subject, false, holds), Token), locked: false));
            ShouldBeOnly((unlocked.Number, unlocked.Message), Lock, $"{store}, outside the lock of the operation");
        }

        accounts.Asked.ShouldBeEmpty("the account of the worker is never looked for to suppress");
        holds.Asked.ShouldBe(0, "nothing is erased, so no hold is asked");
        (await SnapshotAsync(database)).ShouldBe(before);
    }

    [Fact]
    public async Task The_access_still_delivers_the_notifications_of_the_worker_of_an_ARCO_request_and_their_deliveries_and_a_hold_does_not_stop_it()
    {
        // The access is apart from the suppression and runs with the identity of the application (part 33i-1a); it is a read, never credited as exhaustive
        // by the current link of the account (open question 116).
        var titular = Guid.CreateVersion7();
        var employee = EmployeeId.From(Guid.CreateVersion7());
        await using var database = await TestDatabase.CreateAsync(
            sql,
            withNotifications: true,
            configure: services => services.AddLogging().AddNotificationsModule().AddSingleton<IRecipientQueries>(new Accounts((employee, titular))));
        var first = await AddAsync(database, TestDatabase.TenantA, titular, Now - Duration.FromDays(2));
        var second = await AddAsync(database, TestDatabase.TenantA, titular, Now - Duration.FromDays(1));
        await AddAsync(database, TestDatabase.TenantA, Guid.CreateVersion7(), Now - Duration.FromDays(1));
        await AddAsync(database, TestDatabase.TenantB, titular, Now - Duration.FromDays(1));
        PersonalDataContext Personal(ILegalHoldFilter holds) => new(TestDatabase.TenantA, Guid.CreateVersion7(), PersonalDataSubject.Of(employee), false, holds);

        var access = await RunAsync(database.Services, Notifications, handler => handler.AccessAsync(Personal(new Holds()), Token));
        access.Outcomes.ShouldBe([PersonalDataOutcome.Of(PersonalDataAction.Delivered, employee.Value, [first, second])]);
        var deliveries = await RunAsync(database.Services, Deliveries, handler => handler.AccessAsync(Personal(new Holds(held: true)), Token));
        deliveries.Outcomes.ShouldBe(
            [new PersonalDataOutcome(PersonalDataAction.Delivered, employee.Value, 4, Digest($"{first:D}/Email", $"{first:D}/Push", $"{second:D}/Email", $"{second:D}/Push"))],
            "a hold does not stop an access");
    }

    private static void ShouldBeOnly((int? Error, string Message) answer, string expected, string why)
    {
        answer.Error.ShouldBe(52002, why);
        answer.Message.ShouldContain(expected, Case.Sensitive, why);
        foreach (var other in Branches.Where(branch => branch != expected))
        {
            answer.Message.ShouldNotContain(other, Case.Sensitive, $"{why}: not the answer of another branch");
        }
    }

    private static void ShouldBeOnly((int? Error, string Message, List<string> Rows) answer, string expected, string why)
    {
        answer.Rows.ShouldBeEmpty(why);
        ShouldBeOnly((answer.Error, answer.Message), expected, why);
    }

    private static (string, object?)[] Request(Guid request, string? ids = null) =>
        [("@TenantId", TestDatabase.TenantA.Value), ("@ArcoRequestId", request), .. ids is null ? Array.Empty<(string, object?)>() : [("@NotificationIds", ids)]];

    private static (string, object?)[] Run(Guid run, DateTime? cutoff, string? ids = null) =>
    [
        ("@TenantId", TestDatabase.TenantA.Value), ("@RetentionRunId", run), ("@RecordedBefore", cutoff),
        .. ids is null ? Array.Empty<(string, object?)>() : [("@NotificationIds", ids)],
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
                await TakeLockAsync(open);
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

    private static async Task TakeLockAsync(SqlTransaction transaction)
    {
        await using var take = new SqlCommand(
            $"DECLARE @granted int; EXEC @granted = sp_getapplock @Resource = N'compl.LegalHold/{TestDatabase.TenantA.Value:N}', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0; IF @granted < 0 THROW 50001, N'lock', 1;",
            transaction.Connection,
            transaction);
        await take.ExecuteNonQueryAsync(Token);
    }

    private static async Task<PersonalDataReport> SendAsync(ServiceProvider services, ICommand<PersonalDataReport> command)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, Token);
        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : result.Error.ToString());
        return result.Value;
    }

    /// <summary>
    /// One call of a handler as the pipeline makes it: in the tenant of A, in the transaction of the unit of work of its scope, with the lock of the legal
    /// holds of A taken first (unless <paramref name="locked"/> is false).
    /// </summary>
    private static async Task<PersonalDataResult> HandlerAsync(
        ServiceProvider services, string store, Func<IPersonalDataHandler, Task<PersonalDataResult>> call, bool locked = true)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        var handler = Handlers(scope)[store];
        var unitOfWork = scope.ServiceProvider.GetRequiredService<UnitOfWorkConnection>();
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(
            async _ =>
            {
                if (locked)
                {
                    await TakeLockAsync((SqlTransaction)unitOfWork.CurrentTransaction!);
                }

                return await call(handler);
            },
            Token);
        return result.Value;
    }

    /// <summary>One call of a handler in the tenant of A, in the transaction of the unit of work of its scope, committed.</summary>
    private static async Task<PersonalDataResult> RunAsync(IServiceProvider services, string store, Func<IPersonalDataHandler, Task<PersonalDataResult>> call)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        var handler = Handlers(scope)[store];
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(async _ => await call(handler), Token);
        return result.Value;
    }

    /// <summary>The two handlers of the category, as the container gives them to the pipeline, in the scope of the operation, by store.</summary>
    private static Dictionary<string, IPersonalDataHandler> Handlers(AsyncServiceScope scope)
    {
        var handlers = scope.ServiceProvider.GetServices<IPersonalDataHandler>()
            .Where(static handler => handler.Category == DataCategory.Notifications)
            .ToDictionary(static handler => handler.Store.Name);
        handlers.Keys.ShouldBe([Deliveries, Notifications], ignoreOrder: true);
        return handlers;
    }

    /// <summary>The SHA-256 of the JCS array of the ids in ordinal order (the version 1 of 33c-2), written here by hand.</summary>
    private static byte[] Digest(params string[] items) =>
        SHA256.HashData(Encoding.UTF8.GetBytes("[" + string.Join(',', items.Order(StringComparer.Ordinal).Select(static item => $"\"{item}\"")) + "]"));

    /// <summary>A notification N-07 of <paramref name="recipient"/> created at <paramref name="createdAt"/>, with its push and its e-mail skipped, as 21e-1 writes it.</summary>
    private static async Task<Guid> AddAsync(TestDatabase database, TenantId tenant, Guid recipient, Instant createdAt)
    {
        var id = Guid.CreateVersion7();
        await NotificationCenterTests.InsertAsync(database, tenant.Value, recipient, id, createdAt, NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2026-11-12"}""");
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO notif.NotificationDelivery (TenantId, NotificationId, Channel, Status, Attempts, LastErrorCode)
            VALUES (@tenant, @id, 'Push', 'Skipped', 0, 'ChannelDisabled'), (@tenant, @id, 'Email', 'Skipped', 0, 'ChannelDisabled');
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@id", id);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(2);
        return id;
    }

    /// <summary>Every notification and delivery of A and of B, as the owner reads them: what must never change here.</summary>
    private static async Task<List<string>> SnapshotAsync(TestDatabase database) =>
    [
        .. await RowsAsync(database, "SELECT 'N', Id, RecipientUserId, CONVERT(varchar(30), CreatedAtUtc, 126) FROM notif.Notification ORDER BY Id;", TestDatabase.TenantA),
        .. await RowsAsync(database, "SELECT 'D', NotificationId, Channel, Status FROM notif.NotificationDelivery ORDER BY NotificationId, Channel;", TestDatabase.TenantA),
        .. await RowsAsync(database, "SELECT 'N', Id, RecipientUserId FROM notif.Notification ORDER BY Id;", TestDatabase.TenantB),
        .. await RowsAsync(database, "SELECT 'D', NotificationId, Channel FROM notif.NotificationDelivery ORDER BY NotificationId, Channel;", TestDatabase.TenantB),
    ];

    /// <summary>What an effect would leave in Compliance of A: the runs of the commands, the purge log, the audit log and the summaries of the runs.</summary>
    private static async Task<List<string>> ComplianceRowsAsync(TestDatabase database) =>
    [
        .. await RowsAsync(database, "SELECT 'C', COUNT(*) FROM compl.ArcoCommandRun;", TestDatabase.TenantA),
        .. await RowsAsync(database, "SELECT 'P', COUNT(*) FROM compl.PurgeLogEntry;", TestDatabase.TenantA),
        .. await RowsAsync(database, "SELECT 'A', COUNT(*) FROM compl.AuditEntry;", TestDatabase.TenantA),
        .. await RowsAsync(database, "SELECT 'R', Id, Status, SummaryJson FROM compl.RetentionRun ORDER BY Id;", TestDatabase.TenantA),
    ];

    private static async Task<List<string>> RowsAsync(TestDatabase database, string query, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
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

    // The permissions of a database principal, as object|permission|column (empty for the whole object).
    private static async Task<List<string>> PermissionsOfAsync(TestDatabase database, string principal)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT OBJECT_SCHEMA_NAME(p.major_id) + '.' + OBJECT_NAME(p.major_id), p.permission_name, ISNULL(c.name, '')
            FROM sys.database_permissions AS p
            LEFT JOIN sys.columns AS c ON c.object_id = p.major_id AND c.column_id = p.minor_id
            WHERE p.grantee_principal_id = DATABASE_PRINCIPAL_ID(@principal) AND p.class = 1 AND p.state IN ('G', 'W');
            """;
        command.Parameters.AddWithValue("@principal", principal);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add($"{reader.GetString(0)}|{reader.GetString(1)}|{reader.GetString(2)}");
        }

        return rows;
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

    private static async Task ExecuteAsync(TestDatabase database, string statement)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBeGreaterThan(0, statement);
    }

    private static async Task<Guid> RunAsync(TestDatabase database, string status)
    {
        var run = Guid.CreateVersion7();
        var day = status == "Completed" ? "2027-03-01" : "2027-03-02";
        var completed = status == "Completed" ? $"'{day}T09:10:00'" : "NULL";
        await ExecuteAsync(database, "INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson) "
            + $"VALUES ('{run}', @tenant, '{day}', '{day}T09:00:00', {completed}, '{status}', N'{{}}');");
        return run;
    }

    // The request, effected: no longer answered.
    private static async Task CloseAsync(TestDatabase database, Guid request)
    {
        var effected = ArcoVocabulary.EventRows.Single(static row => row.From == ArcoRequestStatus.Answered && row.To == ArcoRequestStatus.Effected);
        await ExecuteAsync(database, $"""
            INSERT INTO compl.ArcoRequestEvent (Id, TenantId, ArcoRequestId, Act, FromStatus, ToStatus, ActedAs, ActorKind, ActorUserId, RecordedAtUtc)
            VALUES ('{Guid.CreateVersion7()}', @tenant, '{request}', '{effected.Act}', 'Answered', 'Effected', '{effected.Part}', 'User', '{Hr}', '2027-07-20T17:00:00');
            UPDATE compl.ArcoRequest SET Status = 'Effected', ClosedAtUtc = '2027-07-20T17:00:00' WHERE Id = '{request}';
            """);
    }

    /// <summary>
    /// In tenant A: Ana (with an account) and Bruno, in the structure of the holds; two recent notifications of Ana's user and an old one of another person,
    /// each with its push and its e-mail; an answered request of Ana whose authorized resolution orders Notifications/Suppress. In tenant B: a worker with
    /// the same kind of request, and an old notification of Ana's user.
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database)
    {
        var (ana, bruno, anaUser, bWorker) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantB, bWorker, Guid.CreateVersion7());
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, anaUser, ana, "Active");
        }

        var (anaRequest, anaSha) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, ana, 1, "Cancellation", ("Notifications", "Suppress"));
        var (bRequest, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantB, bWorker, 1, "Cancellation", ("Notifications", "Suppress"));
        var first = await AddAsync(database, TestDatabase.TenantA, anaUser, Now - Duration.FromDays(2));
        var second = await AddAsync(database, TestDatabase.TenantA, anaUser, Now - Duration.FromDays(1));
        var old = await AddAsync(database, TestDatabase.TenantA, Guid.CreateVersion7(), Cutoff - Duration.FromDays(1));
        await AddAsync(database, TestDatabase.TenantB, anaUser, Cutoff - Duration.FromDays(1));
        return new World(ana, anaUser, anaRequest, anaSha, bRequest, first, second, old);
    }

    // Platform, Organization, the identity, Compliance, Integrity and Notifications, signed by the migrator; and a member of the role without login.
    private async Task<TestDatabase> DatabaseAsync()
    {
        var database = await TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true, withNotifications: true);
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, RetentionUser, "jornada_retention_role");
        return database;
    }

    private sealed record World(Guid Ana, Guid AnaUser, Guid AnaRequest, byte[] AnaSha, Guid BRequest, Guid AnaFirst, Guid AnaSecond, Guid Old);

    /// <summary>The accounts of the workers (Organization, <c>Recipients</c>): the user of each worker given, and whom it was asked about.</summary>
    private sealed class Accounts(params (EmployeeId Employee, Guid User)[] accounts) : IRecipientQueries
    {
        public List<EmployeeId> Asked { get; } = [];

        public ValueTask<WorkerRecipient?> FindWorkerAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for a recipient to notify.");

        public ValueTask<UserId?> FindUserOfWorkerAsync(EmployeeId employee, CancellationToken cancellationToken)
        {
            Asked.Add(employee);
            return ValueTask.FromResult(accounts.Where(account => account.Employee == employee).Select(static account => (UserId?)UserId.From(account.User)).FirstOrDefault());
        }

        public ValueTask<EmployerWorkerRecipients> ListWorkersOfEmployerAsync(
            Guid employer, Instant at, EmployeeId? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");

        public ValueTask<UserId?> FindEscalationManagerAsync(EmployeeId employee, LocalDate workdayDate, Instant at, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");

        public ValueTask<EscalationHrRecipients> ListEscalationHrAsync(
            EmployeeId employee, LocalDate workdayDate, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");

        public ValueTask<ObjectionCaseHrRecipients> ListObjectionCaseHrAsync(
            EmployeeId employee, LocalDate weekStart, Guid? after, int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A handler of personal data never looks for recipients to notify.");
    }

    /// <summary>The filter of legal holds: it holds everybody when <paramref name="held"/>, and records how many times it was asked.</summary>
    private sealed class Holds(bool held = false) : ILegalHoldFilter
    {
        public int Asked { get; private set; }

        public ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken)
        {
            Asked++;
            return ValueTask.FromResult(held ? LegalHoldVerdict.CoveredBy(Guid.CreateVersion7()) : LegalHoldVerdict.NotHeld);
        }
    }
}
