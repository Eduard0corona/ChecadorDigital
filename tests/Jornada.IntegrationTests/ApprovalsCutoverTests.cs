using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Contracts.Features;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NodaTime;
using NodaTime.Text;
using Shouldly;
using static Jornada.IntegrationTests.ApprovalRouteSnapshotTests;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The mark of the cutover of 19h to 4i (BLK-F2-004 part 4i-3b-1, decision of the owner of 31 December 2026, option (a); 06 ENT-FeatureFlag and
/// ENT-ApprovalRoute «Corte de 19h a 4i»): <c>plat.FeatureFlag</c> is of the platform, one row per key and scope and only read by the application; the
/// reader takes only its global row, on, with an instant in UTC that has come; and with <c>Approvals:FreezeRoutes</c> on, a subject created at or after
/// the mark is frozen with the levels after the mandatory ones, while a condition the facts of the subject cannot evaluate fails closed without writing.
/// </summary>
public sealed partial class ApprovalsCutoverTests(SqlServerFixture sql)
{
    private const string Insert = "INSERT INTO plat.FeatureFlag (Id, [Key], ScopeType, ScopeId, Enabled, ValueJson, UpdatedAtUtc) VALUES ";

    // 09:00 of 15 January 2027 in Mexico City (the punches) and noon of the 17th (the first correction).
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Later = Instant.FromUtc(2027, 1, 17, 18, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SUPUESTO_217_the_table_belongs_to_the_platform_with_one_row_per_key_and_scope_and_the_application_only_reads_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPlatform: true, withRoles: true);
        await using (var owner = await database.OpenAsync())
        {
            (await ScalarAsync(owner, "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'plat.FeatureFlag') AND name = N'TenantId';")).ShouldBe(0);
            (await ScalarAsync(owner, "SELECT COUNT(*) FROM sys.security_predicates WHERE target_object_id = OBJECT_ID(N'plat.FeatureFlag');")).ShouldBe(0);
            (await ScalarAsync(owner, "SELECT COUNT(*) FROM sys.indexes WHERE name = N'UQ_FeatureFlag_Key_ScopeType_ScopeId' AND is_unique = 1 AND has_filter = 0;"))
                .ShouldBe(1, "06: UQ (Key, ScopeType, ScopeId), with no filter on the null ScopeId");

            // One global row of a key: a second one, with the same null ScopeId, is refused; the same key in another scope, or another key, is not.
            (await AppendOnlyTests.ExecuteAsync(owner, Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"2027-01-17T19:00:00Z\"', SYSUTCDATETIME());")).ShouldBe(1);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                owner, Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 0, NULL, SYSUTCDATETIME());"))).Number.ShouldBe(2601, "two global rows of one key");
            (await AppendOnlyTests.ExecuteAsync(owner, Insert + $"(NEWID(), 'Approvals.v2_cutover_completed', 'Tenant', '{TestDatabase.TenantA.Value}', 1, NULL, SYSUTCDATETIME());")).ShouldBe(1);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                owner, Insert + $"(NEWID(), 'Approvals.v2_cutover_completed', 'Tenant', '{TestDatabase.TenantA.Value}', 0, NULL, SYSUTCDATETIME());"))).Number.ShouldBe(2601, "two rows of one tenant");
            (await AppendOnlyTests.ExecuteAsync(owner, Insert + "(NEWID(), 'Other.key', 'Global', NULL, 1, N'{\"a\":1}', SYSUTCDATETIME());")).ShouldBe(1);

            // The closed vocabulary of the scope and a JSON value (06 §2); controls of the same shape: the inserts above.
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                owner, Insert + "(NEWID(), 'Another.key', 'Org', NULL, 1, NULL, SYSUTCDATETIME());"))).Number.ShouldBe(547, "a scope outside 06");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                owner, Insert + "(NEWID(), 'Another.key', 'Global', NULL, 1, N'2027-01-17T19:00:00Z', SYSUTCDATETIME());"))).Number.ShouldBe(547, "not JSON");
        }

        const string Select = "SELECT COUNT(*) FROM plat.FeatureFlag;";
        const string Write = Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Ring', 'r1', 1, NULL, SYSUTCDATETIME());";
        const string Update = "UPDATE plat.FeatureFlag SET Enabled = 0;";
        const string Delete = "DELETE FROM plat.FeatureFlag;";

        // The Api and the worker read it, and write nothing: nothing in the code writes a row (SUPUESTO 219).
        foreach (var role in new[] { "jornada_app_role", "jornada_worker_role" })
        {
            await using var reader = new SqlConnection(await LoginAsync(database, role));
            await reader.OpenAsync(Token);
            (await ScalarAsync(reader, Select)).ShouldBe(3, role);
            foreach (var write in new[] { Write, Update, Delete })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(reader, write))).Number.ShouldBe(229, $"{role}: {write}");
            }
        }

        foreach (var role in new[] { "jornada_identity_role", "jornada_retention_role", "jornada_reader_role" })
        {
            await using var other = new SqlConnection(await LoginAsync(database, role));
            await other.OpenAsync(Token);
            (await Should.ThrowAsync<SqlException>(() => ScalarAsync(other, Select))).Number.ShouldBe(229, role);
        }
    }

    [Fact]
    public async Task SUPUESTO_218_the_reader_takes_only_the_global_row_on_with_an_instant_in_utc_that_has_come()
    {
        // The clock of the host is replaced (AddJornadaPersistence already added TimeProvider.System, so TryAdd would keep the real clock; MAJOR 5107343274).
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 1, 20, 5, 0, 0, TimeSpan.Zero));
        await using var database = await TestDatabase.CreateAsync(sql, withPlatform: true, configure: services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(time));
            services.AddPlatformModule();
        });
        var mark = Instant.FromUtc(2027, 1, 20, 6, 0);
        const string Global = "WHERE [Key] = 'Approvals.v2_cutover_completed' AND ScopeType = 'Global' AND ScopeId IS NULL;";

        // No row.
        (await ReadAsync(database)).ShouldBeNull();

        // The fake clock is the one read: the same canonical global row is no mark at 05:00 and is the mark at 18:00.
        await ExecuteAsync(database, Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"2027-01-20T06:00:00Z\"', SYSUTCDATETIME());");
        (await ReadAsync(database)).ShouldBeNull("06:00 has not come at 05:00");
        time.SetUtcNow(new DateTimeOffset(2027, 1, 20, 18, 0, 0, TimeSpan.Zero));
        (await ReadAsync(database)).ShouldBe(mark);

        // With the global row off, rows of the key for a tenant, a ring, with a ScopeId under Global or of another key by its case, all on with an
        // instant that has come, are no mark: no tenant switches the cutover for the platform.
        await ExecuteAsync(database, "UPDATE plat.FeatureFlag SET Enabled = 0 " + Global);
        (await ReadAsync(database)).ShouldBeNull("Enabled = 0");
        await ExecuteAsync(database, Insert + $"(NEWID(), 'Approvals.v2_cutover_completed', 'Tenant', '{TestDatabase.TenantA.Value}', 1, N'\"2027-01-20T06:00:00Z\"', SYSUTCDATETIME());");
        await ExecuteAsync(database, Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Ring', 'r1', 1, N'\"2027-01-20T06:00:00Z\"', SYSUTCDATETIME());");
        await ExecuteAsync(database, Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Global', 'x', 1, N'\"2027-01-20T06:00:00Z\"', SYSUTCDATETIME());");
        await ExecuteAsync(database, Insert + "(NEWID(), 'approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"2027-01-20T06:00:00Z\"', SYSUTCDATETIME());");
        (await ReadAsync(database)).ShouldBeNull("only the global row of the exact key");

        // The global row on, without a value, in another shape, or in the future, is "sin marca" at 18:00.
        foreach (var value in new[] { "NULL", "N'\"2027-01-20T06:00:00+00:00\"'", "N'\"2027-01-20T00:00:00\"'", "N'{\"at\":\"2027-01-20T06:00:00Z\"}'", "N'1800000000'", "N'\"2027-01-21T06:00:00Z\"'" })
        {
            await ExecuteAsync(database, $"UPDATE plat.FeatureFlag SET Enabled = 1, ValueJson = {value} WHERE [Key] = 'Approvals.v2_cutover_completed' AND ScopeType = 'Global' AND ScopeId IS NULL;");
            (await ReadAsync(database)).ShouldBeNull(value);
        }

        // The future one, once its instant comes (the clock of the host); and the canonical value.
        time.SetUtcNow(new DateTimeOffset(2027, 1, 21, 6, 0, 0, TimeSpan.Zero));
        (await ReadAsync(database)).ShouldBe(Instant.FromUtc(2027, 1, 21, 6, 0));
        await ExecuteAsync(database, "UPDATE plat.FeatureFlag SET ValueJson = N'\"2027-01-20T06:00:00Z\"' WHERE [Key] = 'Approvals.v2_cutover_completed' AND ScopeType = 'Global' AND ScopeId IS NULL;");
        (await ReadAsync(database)).ShouldBe(mark);

        // And off again: no cache keeps it.
        await ExecuteAsync(database, "UPDATE plat.FeatureFlag SET Enabled = 0 WHERE [Key] = 'Approvals.v2_cutover_completed' AND ScopeType = 'Global' AND ScopeId IS NULL;");
        (await ReadAsync(database)).ShouldBeNull();
    }

    [Fact]
    public async Task SUPUESTO_220_with_the_switch_on_a_subject_created_after_the_mark_freezes_the_level_after_the_mandatory_one_and_without_it_as_today()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (bruno, brunoClient) = await WorkerAsync(identity, api);
        var (carla, carlaClient) = await WorkerAsync(identity, api);
        var (diego, diegoClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);
        var brunoPunch = await RiskSignalAdditionTests.PunchAsync(brunoClient, Nine);
        var carlaPunch = await RiskSignalAdditionTests.PunchAsync(carlaClient, Nine);
        var diegoPunch = await RiskSignalAdditionTests.PunchAsync(diegoClient, Nine);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant", null);
        var anaBoss = await ManagerAsync(identity, admin, ana);
        var brunoBoss = await ManagerAsync(identity, admin, bruno);
        var diegoBoss = await ManagerAsync(identity, admin, diego);

        // The route of a correction with a level 2 of HR without a condition: a correction has no optional level (PA-F2-004-44), so only SQL writes it.
        var logger = new FakeLogger<OpenApprovalConsumer>();
        await using var worker = Worker(identity.Database, clock, freeze: true, logger);
        var route = await ForgedRouteAsync(identity.Database, worker, new ConfiguredLevel(2, LevelAssignee.HrOfScope));

        // Without the mark (no row), as today: the mandatory level only, the level 2 deferred.
        clock.Now = Later;
        var (anaCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();
        (await RouteJsonAsync(identity.Database, anaCorrection)).ShouldBe(Frozen(anaBoss, levelTwo: false), "the text of today, deferred");
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, anaCorrection), "Level", "AssigneeKind", "AssigneeEmployeeId", "Status", "RouteRevision")
            .ShouldBe([(byte)1, "DirectManager", anaBoss, "Pending", 0]);

        // Carla asks half an hour later; the deployment registers the mark for an hour later (in the future when it is written, so not a mark yet); Diego
        // asks at the very instant of the mark (MINOR 5107343703), and Bruno two hours later. All are delivered once the mark has come.
        clock.Now = Later.Plus(Duration.FromMinutes(30));
        var (carlaCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(carlaClient, CorrectionAcceptanceTests.ChangeTime(carla, carlaPunch, "2027-01-15T14:45:00.000Z"));
        var mark = Later.Plus(Duration.FromHours(1));
        await ExecuteAsync(identity.Database, Insert + $"(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"{InstantPattern.ExtendedIso.Format(mark)}\"', SYSUTCDATETIME());");
        clock.Now = mark;
        var (diegoCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(diegoClient, CorrectionAcceptanceTests.ChangeTime(diego, diegoPunch, "2027-01-15T14:45:00.000Z"));
        clock.Now = Later.Plus(Duration.FromHours(2));
        var (brunoCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(brunoClient, CorrectionAcceptanceTests.ChangeTime(bruno, brunoPunch, "2027-01-15T14:45:00.000Z"));
        await ApprovalInboxTests.SendAsync(worker, Open(brunoCorrection, bruno), TestDatabase.TenantB);
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();

        // Bruno's subject was created after the mark: the level 2 is frozen (RN-201 over both levels) and nothing is deferred; the step is the one of
        // level 1, with the instance and the revision 0, and 48 calendar hours.
        (await RouteJsonAsync(identity.Database, brunoCorrection)).ShouldBe(Frozen(brunoBoss, levelTwo: true));
        var brunoStep = await ApprovalInboxTests.StepAsync(identity.Database, brunoCorrection);
        Pick(brunoStep, "Level", "AssigneeKind", "AssigneeEmployeeId", "Status", "DueAtUtc", "RouteRevision")
            .ShouldBe([(byte)1, "DirectManager", brunoBoss, "Pending", new DateTime(2027, 1, 19, 20, 0, 0), 0]);
        var snapshot = await RowAsync(identity.Database, "SELECT * FROM req.ApprovalRouteSnapshot WHERE SubjectId = @id;", brunoCorrection);
        Pick(snapshot, "ApprovalRouteId", "RouteVersion", "Revision", "Cause").ShouldBe([route, 1, 0, "Opened"]);
        brunoStep["FlowInstanceId"].ShouldBe(snapshot["FlowInstanceId"]);

        // Diego's was created at the instant of the mark: OccurredAt >= mark, so after it (SUPUESTO 220).
        (await RouteJsonAsync(identity.Database, diegoCorrection)).ShouldBe(Frozen(diegoBoss, levelTwo: true), "the instant of the mark already counts");

        // Carla's was created before the mark (SUPUESTO 220): frozen as before it, though delivered after. Carla has no manager: HR of the scope (A-2).
        var carlaRoute = JsonNode.Parse(await RouteJsonAsync(identity.Database, carlaCorrection))!;
        carlaRoute["levels"]!.AsArray().Count.ShouldBe(1);
        (carlaRoute["levels"]![0]!["assignee"]!.GetValue<string>(), carlaRoute["optionalLevelsDeferred"]!.GetValue<bool>()).ShouldBe(("HrOfScope", true));

        // A delivery again after the commit, once the mark is off: a no-op (idempotent by subject), without a second instance nor a change of the frozen
        // text.
        var brunoText = await RouteJsonAsync(identity.Database, brunoCorrection);
        await ExecuteAsync(identity.Database, "UPDATE plat.FeatureFlag SET Enabled = 0 WHERE [Key] = 'Approvals.v2_cutover_completed' AND ScopeType = 'Global' AND ScopeId IS NULL;");
        await ApprovalInboxTests.SendAsync(worker, Open(brunoCorrection, bruno));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();
        (await RouteJsonAsync(identity.Database, brunoCorrection)).ShouldBe(brunoText);

        // One instance and one step per subject; nothing in tenant B, whose correction it is not.
        (await SnapshotsAsync(identity.Database), await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe((4, 4));
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantB), await ApprovalInboxTests.CountAsync(identity.Database, TestDatabase.TenantB)).ShouldBe((0, 0));
        logger.Collector.GetSnapshot().ShouldAllBe(static record => record.Id.Id != 1917 && record.Id.Id != 1918, "the routes were ready");
    }

    [Fact]
    public async Task SUPUESTO_220_a_mark_that_appears_between_two_attempts_of_a_delivery_applies_on_the_retry_by_the_instant_each_subject_was_created()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (bruno, brunoClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);
        var brunoPunch = await RiskSignalAdditionTests.PunchAsync(brunoClient, Nine);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant", null);
        var anaBoss = await ManagerAsync(identity, admin, ana);
        var brunoBoss = await ManagerAsync(identity, admin, bruno);
        await using var worker = Worker(identity.Database, clock, freeze: true, new FakeLogger<OpenApprovalConsumer>());

        // Bruno asks two hours before Ana. Nothing is seeded and there is no mark: the first attempt of both fails before its commit and writes nothing.
        clock.Now = Later.Minus(Duration.FromHours(2));
        var (brunoCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(brunoClient, CorrectionAcceptanceTests.ChangeTime(bruno, brunoPunch, "2027-01-15T14:45:00.000Z"));
        clock.Now = Later;
        var (anaCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBe([(1, "System.InvalidOperationException"), (1, "System.InvalidOperationException")]);
        (await SnapshotsAsync(identity.Database), await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe((0, 0));

        // Between the attempts the routes become ready (the level 2 of HR forged as above) and the mark appears, an hour before Ana's subject.
        await ForgedRouteAsync(identity.Database, worker, new ConfiguredLevel(2, LevelAssignee.HrOfScope));
        await ExecuteAsync(identity.Database, Insert + $"(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"{InstantPattern.ExtendedIso.Format(Later.Minus(Duration.FromHours(1)))}\"', SYSUTCDATETIME());");
        clock.Now = Later.Plus(Duration.FromHours(1));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();

        // The retry applies the mark by the instant of the envelope: Ana's subject (created after it) freezes the level 2; Bruno's (created before), as before.
        (await RouteJsonAsync(identity.Database, anaCorrection)).ShouldBe(Frozen(anaBoss, levelTwo: true));
        (await RouteJsonAsync(identity.Database, brunoCorrection)).ShouldBe(Frozen(brunoBoss, levelTwo: false));
        (await SnapshotsAsync(identity.Database), await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe((2, 2));
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantB), await ApprovalInboxTests.CountAsync(identity.Database, TestDatabase.TenantB)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task SUPUESTO_221_after_the_mark_a_condition_the_facts_of_the_subject_cannot_evaluate_fails_closed_without_writing_and_without_the_mark_opens()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);

        // The level 2 with a condition on the minutes, which no contract gives for a correction (only by SQL, as above); the mark is in force.
        await using var worker = Worker(identity.Database, clock, freeze: true, new FakeLogger<OpenApprovalConsumer>());
        await ForgedRouteAsync(identity.Database, worker, new ConfiguredLevel(2, LevelAssignee.HrOfScope, when: new RouteThreshold("minutes", 60)));
        await ExecuteAsync(identity.Database, Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"2027-01-15T00:00:00Z\"', SYSUTCDATETIME());");
        clock.Now = Later;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));

        // Never guessed nor left out: nothing is written, the delivery fails and is retried, and a retry does not change it.
        foreach (var attempt in new[] { 1, 2 })
        {
            clock.Now = clock.Now.Plus(Duration.FromHours(1));
            await DispatchAsync(worker);
            (await PendingAsync(identity.Database)).ShouldBe([(attempt, "System.InvalidOperationException")]);
            (await SnapshotsAsync(identity.Database), await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe((0, 0));
            (await EventsAsync(identity.Database)).ShouldNotContain(static message => message.Type == nameof(ApprovalStepOpenedV1));
        }

        // Control of the same shape: the same delivery, the same route and the same date, with the mark off (Enabled = 0), opens as today.
        await ExecuteAsync(identity.Database, "UPDATE plat.FeatureFlag SET Enabled = 0 WHERE [Key] = 'Approvals.v2_cutover_completed' AND ScopeType = 'Global' AND ScopeId IS NULL;");
        clock.Now = clock.Now.Plus(Duration.FromHours(1));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();
        var frozen = JsonNode.Parse(await RouteJsonAsync(identity.Database, correction))!;
        (frozen["levels"]!.AsArray().Count, frozen["optionalLevelsDeferred"]!.GetValue<bool>()).ShouldBe((1, true));
        (await SnapshotsAsync(identity.Database), await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe((1, 1));
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantB), await ApprovalInboxTests.CountAsync(identity.Database, TestDatabase.TenantB)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task SUPUESTO_221_control_with_the_mark_in_force_the_same_worker_and_route_without_the_condition_opens_both_levels()
    {
        // Review 5107542981 of #599: the control of SUPUESTO_221 with the mark on. The same worker without a manager (placed, A-2) and the same route but for
        // the condition opens with its 2 levels after the mark, so what makes SUPUESTO_221 fail closed is only the condition the facts cannot evaluate.
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);

        await using var worker = Worker(identity.Database, clock, freeze: true, new FakeLogger<OpenApprovalConsumer>());
        await ForgedRouteAsync(identity.Database, worker, new ConfiguredLevel(2, LevelAssignee.HrOfScope));
        await ExecuteAsync(identity.Database, Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"2027-01-15T00:00:00Z\"', SYSUTCDATETIME());");
        clock.Now = Later;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));

        clock.Now = clock.Now.Plus(Duration.FromHours(1));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();
        var frozen = JsonNode.Parse(await RouteJsonAsync(identity.Database, correction))!;
        (frozen["levels"]!.AsArray().Count, frozen["optionalLevelsDeferred"]!.GetValue<bool>()).ShouldBe((2, false));
        (await SnapshotsAsync(identity.Database), await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe((1, 1));
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantB), await ApprovalInboxTests.CountAsync(identity.Database, TestDatabase.TenantB)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task SUPUESTO_224_a_manager_with_an_ended_adscription_and_an_appointment_in_force_is_not_frozen_and_the_valid_control_opens()
    {
        // Recommendation of the authorized assistant, comment 8249225527: the appointment W→M in force, but M's adscription ended before the day.
        // GetDirectManagerAsync still answers M and the chain above; the opening after the mark accredits every link first, so it fails closed.
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant", null);
        var anaBoss = await ManagerAsync(identity, admin, ana);

        await using var worker = Worker(identity.Database, clock, freeze: true, new FakeLogger<OpenApprovalConsumer>());
        await ForgedRouteAsync(identity.Database, worker, new ConfiguredLevel(2, LevelAssignee.HrOfScope));
        await ExecuteAsync(identity.Database, Insert + "(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"2027-01-15T00:00:00Z\"', SYSUTCDATETIME());");
        await ExecuteInTenantAsync(identity.Database, $"UPDATE org.EmployeeAssignment SET ValidTo = '2027-01-10' WHERE EmployeeId = '{anaBoss:D}' AND ValidTo IS NULL;");
        clock.Now = Later;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));

        clock.Now = clock.Now.Plus(Duration.FromHours(1));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBe([(1, "System.InvalidOperationException")]);
        (await SnapshotsAsync(identity.Database), await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe((0, 0));
        (await EventsAsync(identity.Database)).ShouldNotContain(static message => message.Type == nameof(ApprovalStepOpenedV1));

        // Control of the same shape: the same adscription in force again (ending after the day), and the retry opens with both levels for the boss.
        await ExecuteInTenantAsync(identity.Database, $"UPDATE org.EmployeeAssignment SET ValidTo = '2027-02-01' WHERE EmployeeId = '{anaBoss:D}' AND ValidTo = '2027-01-10';");
        clock.Now = clock.Now.Plus(Duration.FromHours(1));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();
        (await RouteJsonAsync(identity.Database, correction)).ShouldBe(Frozen(anaBoss, levelTwo: true));
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantB), await ApprovalInboxTests.CountAsync(identity.Database, TestDatabase.TenantB)).ShouldBe((0, 0));
    }

    [Theory]
    [InlineData("ManagerOfManager", false)]
    [InlineData("DirectManager", false)]
    [InlineData("DirectManager", true)]
    public async Task SUPUESTO_224_after_the_mark_every_level_resolves_over_the_whole_chain_of_managers_and_without_it_as_today(string second, bool hrReference)
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (bruno, brunoClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);
        var brunoPunch = await RiskSignalAdditionTests.PunchAsync(brunoClient, Nine);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant", null);

        // Ana and Bruno → M → G, from 2026 (D38), nobody in conflict; with hrReference, the key of the correction says hr_of_scope from 1 January 2027.
        var m = await ManagerAsync(identity, admin, ana);
        await AssignAsync(admin, bruno, m);
        var g = await ManagerAsync(identity, admin, m);
        if (hrReference)
        {
            await ApprovalMultilevelAdvanceTests.PolicyAsync(identity.Database, "Correction", "employee_request_approver", "\"hr_of_scope\"");
        }

        await using var worker = Worker(identity.Database, clock, freeze: true, new FakeLogger<OpenApprovalConsumer>());
        await ForgedRouteAsync(identity.Database, worker, new ConfiguredLevel(2, Enum.Parse<LevelAssignee>(second)));

        // Control of the same shape, without the mark: as today, the level 1 only, over the chart of one level.
        clock.Now = Later;
        var (anaCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));
        await DispatchAsync(worker);
        var beforeText = await RouteJsonAsync(identity.Database, anaCorrection);
        var before = JsonNode.Parse(beforeText)!;
        if (!hrReference)
        {
            beforeText.ShouldBe(Frozen(m, levelTwo: false));
        }

        before["levels"]!.AsArray().Select(static level => (string?)level!["assignee"]).ShouldBe([hrReference ? "HrOfScope" : "DirectManager"]);
        before["optionalLevelsDeferred"]!.GetValue<bool>().ShouldBeTrue();

        // After the mark, Bruno's level 2 resolves over the whole chain: (a) ManagerOfManager is G; (b) DirectManager with require_distinct_approvers
        // (frozen true) climbs from M, who decides level 1, to G; (c) with the reference saying HR, DirectManager is M. Never HR for want of the chart.
        await ExecuteAsync(identity.Database, Insert + $"(NEWID(), 'Approvals.v2_cutover_completed', 'Global', NULL, 1, N'\"{InstantPattern.ExtendedIso.Format(Later.Plus(Duration.FromHours(1)))}\"', SYSUTCDATETIME());");
        clock.Now = Later.Plus(Duration.FromHours(2));
        var (brunoCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(brunoClient, CorrectionAcceptanceTests.ChangeTime(bruno, brunoPunch, "2027-01-15T14:45:00.000Z"));
        await DispatchAsync(worker);
        (await PendingAsync(identity.Database)).ShouldBeEmpty();
        var after = await RouteJsonAsync(identity.Database, brunoCorrection);
        if (!hrReference)
        {
            after.ShouldBe(Frozen(m, $$"""{"level":2,"route":"{{second}}","assignee":"ManagerOfManager","employeeId":"{{g:D}}","userId":null}"""));
        }
        else
        {
            var levels = JsonNode.Parse(after)!["levels"]!.AsArray();
            levels.Select(static level => ((string?)level!["route"], (string?)level["assignee"], (string?)level["employeeId"]))
                .ShouldBe([("HrOfScope", "HrOfScope", null), ("DirectManager", "DirectManager", m.ToString("D"))]);
            JsonNode.Parse(after)!["optionalLevelsDeferred"]!.GetValue<bool>().ShouldBeFalse();
        }

        Pick(await ApprovalInboxTests.StepAsync(identity.Database, brunoCorrection), "Level", "AssigneeKind", "AssigneeEmployeeId")
            .ShouldBe([(byte)1, hrReference ? "HrOfScope" : "DirectManager", hrReference ? null : m]);
    }

    // The frozen text of a correction of a worker with a manager, as OpenApprovalConsumer writes it: before the mark, the level 1 with the level 2
    // deferred; after it, the level 2 of HR too.
    private static string Frozen(Guid boss, bool levelTwo) =>
        Frozen(boss, levelTwo ? """{"level":2,"route":"HrOfScope","assignee":"HrOfScope","employeeId":null,"userId":null}""" : null);

    // The same with the text of its level 2, or without it (deferred, before the mark).
    private static string Frozen(Guid boss, string? levelTwo)
    {
        var two = levelTwo is null ? string.Empty : "," + levelTwo;
        return $$$"""{"levels":[{"level":1,"route":"DirectManager","policy":{"key":"Correction.employee_request_approver","valueId":null,"value":"direct_manager"},"assignee":"DirectManager","employeeId":"{{{boss:D}}}","userId":null}{{{two}}}],"escalation":{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null},"optionalLevelsDeferred":{{{(levelTwo is null ? "true" : "false")}}},"distinctApprovers":{"key":"Approval.require_distinct_approvers","valueId":null,"value":true,"provisional":false}}""";
    }

    // Names an existing person direct manager of the worker from 2026 (D38), as ManagerAsync does for a new one.
    private static async Task AssignAsync(HttpClient admin, Guid employee, Guid manager)
    {
        var (assigned, body) = await ReviewPunchTests.PostAsync(
            admin, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = manager.ToString(), ["validFrom"] = "2026-01-01" }, Guid.NewGuid());
        assigned.ShouldBe(System.Net.HttpStatusCode.Created, body.ToJsonString());
    }

    // The route of a correction of tenant A from 1 January 2027, with the seeded level 1 and its escalation and the level given, written by SQL (no API nor
    // seed writes a level 2 of a correction); then the seed of the other eleven kinds, so the routes of the tenant are ready.
    private static async Task<Guid> ForgedRouteAsync(TestDatabase database, ServiceProvider worker, ConfiguredLevel second)
    {
        var seeded = RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.PunchCorrection);
        var id = Guid.CreateVersion7();
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO req.ApprovalRoute (Id, TenantId, SubjectKind, ScopeType, LevelsJson, EscalationJson, Version, ValidFrom)
                VALUES (@id, @tenant, 'PunchCorrection', 'Tenant', @levels, @escalation, 1, '2027-01-01');
                """;
            command.Parameters.AddWithValue("@id", id);
            command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
            command.Parameters.AddWithValue("@levels", RouteJson.WriteLevels([.. seeded.Levels, second]));
            command.Parameters.AddWithValue("@escalation", RouteJson.WriteEscalation(seeded.Escalation));
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = worker.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<ApprovalRouteCatalog>().SeedDefaultsAsync(new LocalDate(2027, 1, 1), Token)).ShouldBe(11);
        }

        return id;
    }

    private static async Task<string> RouteJsonAsync(TestDatabase database, Guid subject) =>
        (string)(await RowAsync(database, "SELECT RouteJson FROM req.ApprovalRouteSnapshot WHERE SubjectId = @id;", subject))["RouteJson"]!;

    private static async Task<Instant?> ReadAsync(TestDatabase database)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IApprovalsCutover>().CompletedAtAsync(Token);
    }

    private static async Task ExecuteAsync(TestDatabase database, string sqlText)
    {
        await using var connection = await database.OpenAsync();
        (await AppendOnlyTests.ExecuteAsync(connection, sqlText)).ShouldBeGreaterThan(0, sqlText);
    }

    // A statement over a table of a tenant: the connection carries the tenant in SESSION_CONTEXT, so RLS lets it reach the rows (review 5107616498).
    private static async Task ExecuteInTenantAsync(TestDatabase database, string sqlText)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        (await AppendOnlyTests.ExecuteAsync(connection, sqlText)).ShouldBeGreaterThan(0, sqlText);
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sqlText)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        return Convert.ToInt32(await command.ExecuteScalarAsync(Token), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<string> LoginAsync(TestDatabase database, string role)
    {
        var login = "ffl_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE {role} ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }
}
