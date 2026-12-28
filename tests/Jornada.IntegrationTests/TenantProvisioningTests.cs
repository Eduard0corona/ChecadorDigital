using System.Security.Cryptography;
using System.Text.Json;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Contracts.IntegrationEvents;
using Jornada.Modules.Platform.Persistence;
using Jornada.Modules.Platform.Tenants;
using Jornada.Modules.Requests;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The provisioning of a new tenant and the seed of its routes of approval (06 §9.3, ENT-ApprovalRoute «Rutas iniciales»; BLK-F2-004 part 4h-2b-3a,
/// resolution of the owner on <c>PA-F2-004-58</c>, option (b)): the creation of the tenant writes its provisioning pending in its own transaction; the
/// step of the worker, in the scope of the new tenant, marks it done and writes <c>TenantCreatedV1</c> to the outbox in one transaction; Requests consumes
/// it in the tenant of the envelope, with the inbox and the insert-only seed in one transaction. The hourly job stays as the reconciliation.
/// </summary>
public sealed class TenantProvisioningTests(SqlServerFixture sql)
{
    // 05:30 UTC of 1 March 2026: still 28 February in Mexico City, already 1 March in Cancún.
    private static readonly Instant NearMidnight = Instant.FromUtc(2026, 3, 1, 5, 30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_creation_of_a_tenant_writes_its_provisioning_pending_in_its_own_transaction_and_a_rollback_leaves_neither_nor_an_event()
    {
        await using var database = await CreateAsync();
        await using var api = Api(database, NearMidnight);
        var created = await CreateTenantAsync(api, "America/Mexico_City");

        // The tenant and its pending row, from the same instant; no event: the creation has no tenant in scope.
        (await ProvisioningAsync(database, created)).ShouldBe((NearMidnight.ToDateTimeUtc(), (DateTime?)null));
        (await PunchPipelineTests.EventsAsync(database)).ShouldBeEmpty();

        // A creation whose transaction rolls back after the handler wrote both rows (a participant of the commit fails) leaves neither.
        await using var failing = Api(database, NearMidnight, failBeforeCommit: true);
        await Should.ThrowAsync<InvalidOperationException>(() => CreateTenantAsync(failing, "America/Mexico_City"));
        (await ScalarAsync(database, "SELECT COUNT(*) FROM plat.Tenant;")).ShouldBe(1);
        (await ScalarAsync(database, "SELECT COUNT(*) FROM plat.TenantProvisioning;")).ShouldBe(1);
        (await PunchPipelineTests.EventsAsync(database)).ShouldBeEmpty("a rolled back creation never reaches the outbox");
    }

    [Fact]
    public async Task A_stop_between_the_creation_and_the_step_is_resumed_by_the_fan_out_and_the_event_is_written_once_in_the_scope_of_the_tenant()
    {
        await using var database = await CreateAsync();
        await using var api = Api(database, NearMidnight);
        var first = await CreateTenantAsync(api, "America/Mexico_City");
        var second = await CreateTenantAsync(api, "America/Mexico_City");

        // A tenant of before this part has no row: it is never provisioned by the event (the hourly job reconciles it).
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantA.Value, "Antes");

        // The process stopped after the creation: nothing ran. The fan-out finds both pending tenants, each with its tenant as argument.
        (await FanOutAsync(database)).ShouldBe([first, second], ignoreOrder: true);

        // Without its scope, or inside another tenant, the step refuses to run and writes nothing.
        await using (var scope = database.Services.CreateAsyncScope())
        {
            await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<ProvisionTenantJob>().RunAsync(first, Token));
        }

        using (TenantScope.Begin(second))
        {
            await using var scope = database.Services.CreateAsyncScope();
            await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<ProvisionTenantJob>().RunAsync(first, Token));
        }

        (await TenantEventsAsync(database)).ShouldBeEmpty();

        // The step of the first tenant: done once, with one event in its scope; again, nothing.
        (await ProvisionAsync(database, first)).ShouldBeTrue();
        (await ProvisionAsync(database, first)).ShouldBeFalse("a step already done is skipped");
        var events = await TenantEventsAsync(database);
        var message = events.ShouldHaveSingleItem();
        message.TenantId.ShouldBe(first.Value, "the envelope carries the new tenant");
        PunchPipelineTests.Read<TenantCreatedV1>(message).TenantId.ShouldBe(first);
        (await ProvisioningAsync(database, first)).CompletedAtUtc.ShouldNotBeNull();

        // Two steps of the second tenant at once: one does it, the other finds it done.
        var both = await Task.WhenAll(Task.Run(() => ProvisionAsync(database, second)), Task.Run(() => ProvisionAsync(database, second)));
        both.Count(static done => done).ShouldBe(1);
        (await TenantEventsAsync(database)).Select(static message => message.TenantId).ShouldBe([first.Value, second.Value], ignoreOrder: true);

        // Nothing pending is left for the fan-out.
        (await FanOutAsync(database)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_event_committed_before_a_stop_is_delivered_later_and_seeds_once_from_the_date_of_creation_in_the_zone_of_the_tenant()
    {
        var logs = new AnchorWorld.CapturedLogs();
        await using var database = await CreateAsync(logs: logs);
        await using var api = Api(database, NearMidnight);
        var mexicoCity = await CreateTenantAsync(api, "America/Mexico_City");
        var cancun = await CreateTenantAsync(api, "America/Cancun");

        // Mexico City already configured its own route of vacations before the seed: it is never touched.
        await RouteAsync(database, mexicoCity, "Vacation", "2027-01-10");
        var configured = await RoutesAsync(database, mexicoCity);

        // The steps committed their events; the process stopped before the dispatcher delivered them.
        (await ProvisionAsync(database, mexicoCity)).ShouldBeTrue();
        (await ProvisionAsync(database, cancun)).ShouldBeTrue();
        (await RoutesAsync(database, mexicoCity)).ShouldBe(configured);
        (await RoutesAsync(database, cancun)).ShouldBeEmpty();

        // Delivered later: the eleven kinds without a route of the tenant, version 1 from 28 February (the date of creation in Mexico City, not the 1st of
        // UTC nor the day of the delivery), without an end or an author; the configured route stays as it was. Cancún, from 1 March.
        await DeliverAsync(database);
        var seeded = await RoutesAsync(database, mexicoCity);
        configured.ShouldAllBe(route => seeded.Contains(route), "a route of the tenant is never closed, rewritten or overwritten");
        var added = seeded.Where(route => !configured.Contains(route)).ToList();
        added.Select(static route => route.Kind).Order(StringComparer.Ordinal)
            .ShouldBe(RouteDefaults.All.Select(static route => route.Kind.ToString()).Where(static kind => kind != "Vacation").Order(StringComparer.Ordinal));
        added.ShouldAllBe(static route =>
            route.Scope == "Tenant" && route.Version == 1 && route.ValidFrom == new DateOnly(2026, 2, 28) && route.ValidTo == null && route.Author == null);
        var inCancun = await RoutesAsync(database, cancun);
        inCancun.Count.ShouldBe(12);
        inCancun.ShouldAllBe(static route => route.ValidFrom == new DateOnly(2026, 3, 1) && route.Version == 1);

        // The same message again (same id): the inbox skips it. Another event of the tenant (another id): the unique identity of the routes keeps it a
        // no-op. Nothing changes in either tenant.
        var delivered = (await TenantEventsAsync(database)).Single(message => message.TenantId == mexicoCity.Value);
        await ExecuteAsync(database, $"UPDATE outbox.OutboxMessage SET ProcessedAtUtc = NULL WHERE Id = {delivered.Id};");
        await SendAsync(database, mexicoCity, new TenantCreatedV1(mexicoCity));
        await DeliverAsync(database);
        (await ScalarAsync(database, $"SELECT COUNT(*) FROM outbox.InboxMessage WHERE MessageId = '{delivered.MessageId}';")).ShouldBe(1);
        (await RoutesAsync(database, mexicoCity)).ShouldBe(seeded);
        (await RoutesAsync(database, cancun)).ShouldBe(inCancun);

        // SEC-047: the consumer logs a count, never the tenant, its zone or its date.
        var seededLogs = logs.Snapshot().Where(static log => log.Message.Contains("of a new tenant inserted", StringComparison.Ordinal)).ToList();
        seededLogs.Select(static log => log.Message).ShouldContain(static message => message.Contains("inserted 11 routes", StringComparison.Ordinal));
        logs.Snapshot().ShouldAllBe(log =>
            !log.Message.Contains(mexicoCity.Value.ToString(), StringComparison.OrdinalIgnoreCase)
            && !log.Message.Contains(cancun.Value.ToString(), StringComparison.OrdinalIgnoreCase)
            && !log.Message.Contains("America/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Two_consumers_at_once_and_the_hourly_job_racing_the_event_leave_one_version_1_of_each_kind()
    {
        await using var database = await CreateAsync();
        await using var api = Api(database, NearMidnight);
        var tenant = await CreateTenantAsync(api, "America/Mexico_City");
        (await ProvisionAsync(database, tenant)).ShouldBeTrue();
        var message = (await TenantEventsAsync(database)).ShouldHaveSingleItem();
        await ExecuteAsync(database, $"UPDATE outbox.OutboxMessage SET ProcessedAtUtc = SYSUTCDATETIME() WHERE Id = {message.Id};");

        // Two deliveries of the event (two ids, as two events) and the hourly job, at once. The losers fail with a duplicate key (2601), their
        // transaction and record of the inbox roll back, and their retry inserts nothing.
        var transport = database.Services.GetRequiredService<IIntegrationEventTransport>();
        Func<Task>[] racers =
        [
            () => transport.DeliverAsync(Envelope(tenant), Token),
            () => transport.DeliverAsync(Envelope(tenant), Token),
            () => SeedJobAsync(database, tenant),
        ];
        var failures = await Task.WhenAll(racers.Select(racer => Task.Run(() => TryAsync(racer))));
        failures.Where(static failure => failure is not null).ShouldAllBe(static failure => IsDuplicateOrVictim(failure!));
        foreach (var (racer, failure) in racers.Zip(failures))
        {
            if (failure is not null)
            {
                await racer();
            }
        }

        var routes = await RoutesAsync(database, tenant);
        routes.Count.ShouldBe(12);
        routes.Select(static route => route.Kind).Distinct().Count().ShouldBe(12);
        routes.ShouldAllBe(static route => route.Version == 1 && route.Scope == "Tenant" && route.ValidFrom == new DateOnly(2026, 2, 28));
    }

    [Fact]
    public async Task A_payload_that_names_another_tenant_than_its_envelope_writes_nothing_in_either()
    {
        var logs = new AnchorWorld.CapturedLogs();
        await using var database = await CreateAsync(logs: logs);
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantA.Value, "A");
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantB.Value, "B");

        // In the outbox of A, an event that names B.
        await SendAsync(database, TestDatabase.TenantA, new TenantCreatedV1(TestDatabase.TenantB));
        await DeliverAsync(database);

        (await RoutesAsync(database, TestDatabase.TenantA)).ShouldBeEmpty("the tenant of the envelope is not seeded on a payload that names another");
        (await RoutesAsync(database, TestDatabase.TenantB)).ShouldBeEmpty("and the tenant of the payload is never written from the scope of another");
        var dropped = logs.Snapshot().Where(static log => log.Message.Contains("TenantCreatedV1 whose tenant is not the tenant of its envelope", StringComparison.Ordinal));
        dropped.ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Warning);
        logs.Snapshot().ShouldAllBe(static log =>
            !log.Message.Contains(TestDatabase.TenantA.Value.ToString(), StringComparison.OrdinalIgnoreCase)
            && !log.Message.Contains(TestDatabase.TenantB.Value.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_suspended_tenant_keeps_its_provisioning_pending_until_it_operates_again_and_nothing_reaches_another_tenant()
    {
        await using var database = await CreateAsync();
        await using var api = Api(database, NearMidnight);
        var suspended = await CreateTenantAsync(api, "America/Mexico_City");
        var other = await CreateTenantAsync(api, "America/Mexico_City");
        await ExecuteAsync(database, $"UPDATE plat.Tenant SET Status = 'Suspended' WHERE Id = '{suspended.Value}';");

        // Suspended: not enqueued, and its step, run anyway, does nothing.
        (await FanOutAsync(database)).ShouldBe([other]);
        (await ProvisionAsync(database, suspended)).ShouldBeFalse();
        (await ProvisioningAsync(database, suspended)).CompletedAtUtc.ShouldBeNull();
        (await TenantEventsAsync(database)).ShouldBeEmpty();

        // Active again: provisioned with its date of creation, and only it is seeded; the other one, still pending, has nothing.
        await ExecuteAsync(database, $"UPDATE plat.Tenant SET Status = 'Active' WHERE Id = '{suspended.Value}';");
        (await FanOutAsync(database)).ShouldBe([suspended, other], ignoreOrder: true);
        (await ProvisionAsync(database, suspended)).ShouldBeTrue();
        await DeliverAsync(database);
        var routes = await RoutesAsync(database, suspended);
        routes.Count.ShouldBe(12);
        routes.ShouldAllBe(static route => route.ValidFrom == new DateOnly(2026, 2, 28));
        (await RoutesAsync(database, other)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_zone_that_is_not_valid_fails_the_delivery_closed_and_its_retry_seeds_once_the_zone_is_valid()
    {
        await using var database = await CreateAsync();
        await using var api = Api(database, NearMidnight);
        var tenant = await CreateTenantAsync(api, "America/Mexico_City");
        await ExecuteAsync(database, $"UPDATE plat.Tenant SET DefaultTimeZone = 'Etc/GMT+6' WHERE Id = '{tenant.Value}';");
        (await ProvisionAsync(database, tenant)).ShouldBeTrue("Platform does not read the zone: the consumer does");

        // The delivery fails closed: nothing written, not recorded in the inbox, to be retried.
        var dispatcher = database.Services.GetRequiredService<OutboxDispatcher>();
        await dispatcher.DispatchBatchAsync(Token);
        var failed = (await TenantEventsAsync(database)).ShouldHaveSingleItem();
        (failed.ProcessedAtUtc, failed.Attempts, failed.LastError).ShouldBe(((DateTime?)null, (short)1, typeof(InvalidOperationException).FullName));
        (await RoutesAsync(database, tenant)).ShouldBeEmpty();
        (await ScalarAsync(database, "SELECT COUNT(*) FROM outbox.InboxMessage;")).ShouldBe(0);

        // With a valid zone, the retry seeds from the date of creation in it.
        await ExecuteAsync(database, $"UPDATE plat.Tenant SET DefaultTimeZone = 'America/Cancun' WHERE Id = '{tenant.Value}';");
        await ExecuteAsync(database, $"UPDATE outbox.OutboxMessage SET AvailableAtUtc = DATEADD(SECOND, -1, SYSUTCDATETIME()) WHERE Id = {failed.Id};");
        await DeliverAsync(database);
        var routes = await RoutesAsync(database, tenant);
        routes.Count.ShouldBe(12);
        routes.ShouldAllBe(static route => route.ValidFrom == new DateOnly(2026, 3, 1));
    }

    [Fact]
    public async Task On_hangfire_the_worker_registers_the_fan_out_every_minute_and_the_step_of_a_pending_tenant_runs_inside_it()
    {
        await using var database = await CreateAsync(withJobs: true);
        await using var api = Api(database, NearMidnight);
        var tenant = await CreateTenantAsync(api, "America/Mexico_City");

        await using (await StartJobServerAsync(database))
        {
            using var connection = database.Services.GetRequiredService<JobStorage>().GetConnection();
            var recurring = connection.GetRecurringJobs([ProvisionTenantsSchedule.RecurringJobId]).ShouldHaveSingleItem();
            (recurring.Cron, recurring.Job.Queue, recurring.TimeZoneId).ShouldBe(("* * * * *", JornadaQueues.Default, "Etc/UTC"));
            (recurring.Job.Type, recurring.Job.Method.Name).ShouldBe((typeof(ProvisionTenantsFanOut), nameof(ProvisionTenantsFanOut.RunAsync)));

            var monitoring = database.Services.GetRequiredService<JobStorage>().GetMonitoringApi();
            var fanOut = ((IRecurringJobManagerV2)database.Services.GetRequiredService<IRecurringJobManager>()).TriggerJob(ProvisionTenantsSchedule.RecurringJobId);
            (await WaitForFinalStateAsync(monitoring, fanOut)).ShouldBe("Succeeded");
            var step = await WaitForJobAsync(monitoring, typeof(ProvisionTenantJob));
            (await WaitForFinalStateAsync(monitoring, step)).ShouldBe("Succeeded");
            var details = monitoring.JobDetails(step);
            details.Job.Queue.ShouldBe(JornadaQueues.Default);
            details.Job.Args[0].ShouldBe(tenant);
        }

        var message = (await TenantEventsAsync(database)).ShouldHaveSingleItem();
        message.TenantId.ShouldBe(tenant.Value);
        (await ProvisioningAsync(database, tenant)).CompletedAtUtc.ShouldNotBeNull();
    }

    [Fact]
    [Trait("SEC", "SEC-002")]
    public async Task The_table_belongs_to_the_platform_without_row_level_security_and_only_the_worker_marks_a_step_done()
    {
        await using var database = await CreateAsync(withRoles: true);
        await using (var owner = await database.OpenAsync())
        {
            (await ScalarAsync(owner, "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'plat.TenantProvisioning') AND name = N'TenantId';")).ShouldBe(0);
            (await ScalarAsync(owner, "SELECT COUNT(*) FROM sys.security_predicates WHERE target_object_id = OBJECT_ID(N'plat.TenantProvisioning');")).ShouldBe(0);
        }

        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantA.Value, "A");
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantB.Value, "B");
        var insert = $"INSERT INTO plat.TenantProvisioning (Id, RequestedAtUtc) VALUES ('{TestDatabase.TenantA.Value}', SYSUTCDATETIME());";
        const string Select = "SELECT COUNT(*) FROM plat.TenantProvisioning;";
        const string Complete = "UPDATE plat.TenantProvisioning SET CompletedAtUtc = SYSUTCDATETIME();";
        const string Rewrite = "UPDATE plat.TenantProvisioning SET RequestedAtUtc = SYSUTCDATETIME();";
        const string Delete = "DELETE FROM plat.TenantProvisioning;";

        // The Api writes the pending row with the tenant and reads it; it never marks it done, rewrites it or deletes it.
        await using (var app = new SqlConnection(await LoginAsync(database, "jornada_app_role")))
        {
            await app.OpenAsync(Token);
            (await AppendOnlyTests.ExecuteAsync(app, insert)).ShouldBe(1);
            (await ScalarAsync(app, Select)).ShouldBe(1);
            foreach (var write in new[] { Complete, Rewrite, Delete })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(app, write))).Number.ShouldBe(229, write);
            }
        }

        // The worker marks it done, and nothing else.
        await using (var worker = new SqlConnection(await LoginAsync(database, "jornada_worker_role")))
        {
            await worker.OpenAsync(Token);
            (await AppendOnlyTests.ExecuteAsync(worker, Complete)).ShouldBe(1);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(worker, Rewrite))).Number.ShouldBe(230, "only CompletedAtUtc");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(worker, Delete))).Number.ShouldBe(229);
        }

        // A row is the provisioning of an existing tenant, once.
        await using (var owner = await database.OpenAsync())
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(owner, insert))).Number.ShouldBe(2627, "one row per tenant");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(owner, $"INSERT INTO plat.TenantProvisioning (Id, RequestedAtUtc) VALUES ('{Guid.NewGuid()}', SYSUTCDATETIME());")))
                .Number.ShouldBe(547, "only of a tenant of plat.Tenant");
        }

        foreach (var role in new[] { "jornada_identity_role", "jornada_retention_role", "jornada_reader_role" })
        {
            await using var other = new SqlConnection(await LoginAsync(database, role));
            await other.OpenAsync(Token);
            (await Should.ThrowAsync<SqlException>(() => ScalarAsync(other, Select))).Number.ShouldBe(229, role);
        }
    }

    // The schemas plat, req and outbox (and Hangfire), and the services of the worker of this part: Platform with its step and fan-out, the dispatcher of
    // the outbox with the consumer of Requests, and the hourly seed (as AddPlatformWorker and AddRequestsWorker register them).
    private Task<TestDatabase> CreateAsync(bool withJobs = false, bool withRoles = false, AnchorWorld.CapturedLogs? logs = null) =>
        TestDatabase.CreateAsync(sql, withOutbox: true, withPlatform: true, withRequests: true, withJobs: withJobs, withRoles: withRoles, configure: services =>
        {
            services.AddLogging(builder =>
            {
                if (logs is not null)
                {
                    builder.AddProvider(logs);
                }
            });
            services.AddMetrics();
            services.TryAddSingleton(TimeProvider.System);
            services.AddPlatformModule();
            services.AddScoped<ProvisionTenantJob>();
            services.AddScoped<ProvisionTenantsFanOut>();
            services.AddTenantDbContext<RequestsDbContext>(RequestsModule.Schema);
            services.AddScoped<ApprovalRouteCatalog>();
            services.AddScoped<TenantCalendar>();
            services.AddScoped<SeedApprovalRoutesJob>();
            services.AddScoped<IApprovalRoutesReadiness, ApprovalRoutesReadiness>();
            services.AddOutboxDispatcher();
            services.AddIntegrationEventConsumer<TenantCreatedV1, TenantCreatedConsumer>();
            if (withJobs)
            {
                services.AddHostedService<ProvisionTenantsSchedule>();
                services.AddJornadaJobServer(options =>
                {
                    options.WorkerCount = 1;
                    options.SchedulePollingInterval = TimeSpan.FromSeconds(1);
                });
            }
            else
            {
                services.AddUnusedHangfire();
            }
        });

    // The API of the platform that creates tenants, at a fixed instant; with failBeforeCommit, a participant of the commit fails after the handler wrote.
    private static ServiceProvider Api(TestDatabase database, Instant now, bool failBeforeCommit = false) =>
        TestDatabase.BuildServices(database.ConnectionString, services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.AddPlatformModule();
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTime(now)));
            if (failBeforeCommit)
            {
                services.AddScoped<ICommitParticipant, FailingParticipant>();
            }
        });

    // POST /platform/tenants without its HTTP: the command, with no tenant in scope.
    private static async Task<TenantId> CreateTenantAsync(ServiceProvider api, string zone)
    {
        await using var scope = api.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>()
            .Send(new CreateTenantCommand(new TenantDraft("Tenant " + RandomNumberGenerator.GetHexString(6), zone)), Token);
        result.IsSuccess.ShouldBeTrue();
        return TenantId.From(result.Value.Id);
    }

    // The step inside its tenant, as TenantJobFilter runs it.
    private static async Task<bool> ProvisionAsync(TestDatabase database, TenantId tenant)
    {
        using (TenantScope.Begin(tenant))
        {
            await using var scope = database.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ProvisionTenantJob>().ProvisionAsync(Token);
        }
    }

    // The hourly seed inside its tenant.
    private static async Task SeedJobAsync(TestDatabase database, TenantId tenant)
    {
        using (TenantScope.Begin(tenant))
        {
            await using var scope = database.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<SeedApprovalRoutesJob>().SeedAsync(Token);
        }
    }

    // What the fan-out enqueues, with a client of Hangfire that records instead.
    private static async Task<List<TenantId>> FanOutAsync(TestDatabase database)
    {
        var client = new RecordingClient();
        await using var scope = database.Services.CreateAsyncScope();
        await new ProvisionTenantsFanOut(scope.ServiceProvider.GetRequiredService<PlatformDbContext>(), client).RunAsync(Token);
        client.Created.ShouldAllBe(static created =>
            created.Job.Type == typeof(ProvisionTenantJob) && created.Job.Queue == JornadaQueues.Default && created.State.Name == EnqueuedState.StateName);
        return [.. client.Created.Select(static created => (TenantId)created.Job.Args[0]!)];
    }

    // An event written as Platform does: in the outbox of a transaction of the tenant.
    private static async Task SendAsync(TestDatabase database, TenantId tenant, TenantCreatedV1 integrationEvent)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            _ =>
            {
                outbox.Add(integrationEvent);
                return Task.FromResult(Result.Success(0));
            },
            Token);
        result.IsSuccess.ShouldBeTrue();
    }

    // Every message delivered as the worker does, each without an error.
    private static async Task DeliverAsync(TestDatabase database)
    {
        var dispatcher = database.Services.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }

        (await PunchPipelineTests.EventsAsync(database)).ShouldAllBe(static message => message.ProcessedAtUtc != null && message.LastError == null);
    }

    // An envelope of TenantCreatedV1 of the tenant with a new id, as a second event would be.
    private static OutboxEnvelope Envelope(TenantId tenant) =>
        new(
            Guid.CreateVersion7(),
            tenant,
            nameof(TenantCreatedV1),
            JsonSerializer.Serialize(new TenantCreatedV1(tenant), IntegrationEventRegistry.JsonOptions),
            SystemClock.Instance.GetCurrentInstant());

    private static async Task<Exception?> TryAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
#pragma warning disable CA1031 // The race reports what failed; the test checks it is only a duplicate key or a deadlock victim.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return exception;
        }
    }

    // A duplicate key of the unique identity of the routes (2601, 2627) or, at worst, a deadlock victim (1205): each rolls back and is retried.
    // A duplicate or a deadlock victim, the outcomes the race allows. EF's execution strategy may wrap the victim in an InvalidOperationException
    // ("likely due to a transient failure"), so that wrapper is looked through (CI of #578: 1205 inside InvalidOperationException → DbUpdateException).
    private static bool IsDuplicateOrVictim(Exception exception) => exception switch
    {
        InvalidOperationException { InnerException: { } inner } => IsDuplicateOrVictim(inner),
        DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 or 1205 } } => true,
        SqlException { Number: 1205 } => true,
        _ => false,
    };

    private static async Task<List<Jornada.Infrastructure.Outbox.OutboxMessageRow>> TenantEventsAsync(TestDatabase database) =>
        [.. (await PunchPipelineTests.EventsAsync(database)).Where(static message => message.Type == nameof(TenantCreatedV1))];

    private static async Task<(DateTime RequestedAtUtc, DateTime? CompletedAtUtc)> ProvisioningAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT RequestedAtUtc, CompletedAtUtc FROM plat.TenantProvisioning WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", tenant.Value);
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue("the creation wrote its provisioning");
        return (reader.GetDateTime(0), reader.IsDBNull(1) ? null : reader.GetDateTime(1));
    }

    private static async Task RouteAsync(TestDatabase database, TenantId tenant, string kind, string from)
    {
        var route = RouteDefaults.All.Single(route => route.Kind.ToString() == kind);
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalRoute (Id, TenantId, SubjectKind, ScopeType, ScopeId, LevelsJson, EscalationJson, Version, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, @kind, 'Tenant', NULL, @levels, @escalation, 1, @from, NULL);
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@levels", RouteJson.WriteLevels(route.Levels));
        command.Parameters.AddWithValue("@escalation", """{"mode":"Escalation","window":"PT24H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""");
        command.Parameters.AddWithValue("@from", DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture));
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private sealed record StoredRoute(Guid Id, string Kind, string Scope, int Version, DateOnly ValidFrom, DateOnly? ValidTo, string Levels, string Escalation, Guid? Author);

    // Every version of the tenant, read through row-level security, in the order of its id.
    private static async Task<List<StoredRoute>> RoutesAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, SubjectKind, ScopeType, Version, ValidFrom, ValidTo, LevelsJson, EscalationJson, CreatedByUserId FROM req.ApprovalRoute ORDER BY Id;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<StoredRoute> routes = [];
        while (await reader.ReadAsync(Token))
        {
            routes.Add(new StoredRoute(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                DateOnly.FromDateTime(reader.GetDateTime(4)),
                reader.IsDBNull(5) ? null : DateOnly.FromDateTime(reader.GetDateTime(5)),
                reader.GetString(6),
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetGuid(8)));
        }

        return routes;
    }

    private static async Task ExecuteAsync(TestDatabase database, string sqlText)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<int> ScalarAsync(TestDatabase database, string sqlText)
    {
        await using var connection = await database.OpenAsync();
        return await ScalarAsync(connection, sqlText);
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sqlText)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        return Convert.ToInt32(await command.ExecuteScalarAsync(Token), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<string> LoginAsync(TestDatabase database, string role)
    {
        var login = "tpv_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE {role} ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }

    // Only the server of Hangfire and the schedule of the provisioning.
    private static async Task<IAsyncDisposable> StartJobServerAsync(TestDatabase database)
    {
        // Not the dispatcher of the outbox: the test reads the event the step wrote before anything delivers it.
        var services = database.Services.GetServices<IHostedService>().Where(static service => service is not OutboxDispatcher).ToList();
        foreach (var service in services)
        {
            await service.StartAsync(Token);
        }

        return new HostedServices(services);
    }

    private static async Task<string> WaitForJobAsync(IMonitoringApi monitoring, Type type)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(30);
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            var found = monitoring.SucceededJobs(0, 50).Select(static job => (job.Key, job.Value.Job?.Type))
                .Concat(monitoring.FailedJobs(0, 50).Select(static job => (job.Key, job.Value.Job?.Type)))
                .Concat(monitoring.ProcessingJobs(0, 50).Select(static job => (job.Key, job.Value.Job?.Type)))
                .FirstOrDefault(job => job.Type == type);
            if (found.Key is not null)
            {
                return found.Key;
            }

            await Task.Delay(100, Token);
        }

        throw new TimeoutException($"No job of {type.Name} ran.");
    }

    private static async Task<string> WaitForFinalStateAsync(IMonitoringApi monitoring, string jobId)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(30);
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            var state = monitoring.JobDetails(jobId)?.History.FirstOrDefault()?.StateName;
            if (state is "Succeeded" or "Failed" or "Deleted")
            {
                return state;
            }

            await Task.Delay(100, Token);
        }

        return "Timeout";
    }

    private sealed class HostedServices(List<IHostedService> services) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            foreach (var service in Enumerable.Reverse(services))
            {
                await service.StopAsync(CancellationToken.None);
            }
        }
    }

    private sealed class FixedTime(Instant now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToDateTimeOffset();
    }

    // A write of the commit that fails after the handler: the transaction of the creation rolls back.
    private sealed class FailingParticipant : ICommitParticipant
    {
        public Task BeforeCommitAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("The commit of the test fails.");
    }

    private sealed class RecordingClient : IBackgroundJobClient
    {
        public List<(Job Job, IState State)> Created { get; } = [];

        public string Create(Job job, IState state)
        {
            Created.Add((job, state));
            return Created.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new InvalidOperationException("Not used.");
    }
}
