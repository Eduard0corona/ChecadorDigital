using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jornada.Application;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Organization;
using Jornada.Modules.Platform;
using Jornada.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The single pipeline of personal data on real SQL (BLK-F1-033 part 33c-2a; D28, D56, PRV-025): a fake handler of <c>time.PunchLocation</c> stands for
/// the handlers of the modules (33g and later), and the pipeline puts the lock of the legal holds of the tenant, the idempotency of the run or the
/// resolution, the filter of <c>IsHeld()</c> that fails closed, the purge log with the digest of the ids, and the audit log, all in one transaction.
/// </summary>
public sealed class PersonalDataPipelineTests(SqlServerFixture sql)
{
    private static readonly DateInterval March2026 = new(new LocalDate(2026, 3, 1), new LocalDate(2026, 3, 31));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task D28_a_run_counts_first_then_deletes_only_what_no_hold_covers_logs_it_with_the_digest_of_its_ids_and_never_runs_twice()
    {
        var store = new LocationStore();
        await using var database = await DatabaseAsync(store);
        var (_, bruno, stranger) = await WorldAsync(database, store);
        var run = await RunningRunAsync(database);
        var probes = new List<int>();
        store.During = async () => probes.Add(await ProbeLockAsync(database));

        var simulated = (await SendAsync(database, Expire(run, dryRun: true))).Value;
        (simulated.AlreadyDone, simulated.ItemCount, simulated.HeldCount).ShouldBe((false, 3, 3));
        store.Items.Count.ShouldBe(6, "a dry run touches nothing");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);
        (await RowsAsync(database, "SELECT SummaryJson FROM compl.RetentionRun;")).ShouldBe(["{}"]);

        var done = (await SendAsync(database, Expire(run, dryRun: false))).Value;
        (done.AlreadyDone, done.ItemCount, done.HeldCount).ShouldBe((false, 3, 3));
        store.Items.Select(static item => item.Id).ShouldBe([4L, 5L, 6L], "Bruno is held, and so is a worker who cannot be placed (D28)");
        (await RowsAsync(database, "SELECT RetentionRunId, ArcoRequestId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256 FROM compl.PurgeLogEntry;"))
            .ShouldBe(
                [
                    $"{run}|null|Location|Sql|Deleted|null|3|{Hex(1, 2, 3)}", $"{run}|null|Location|Sql|HeldSkipped|{bruno}|2|{Hex(4, 5)}",
                    $"{run}|null|Location|Sql|HeldSkipped|{stranger}|1|{Hex(6)}",
                ],
                ignoreOrder: true);
        (await RowsAsync(database, "SELECT SummaryJson FROM compl.RetentionRun;")).ShouldBe(
            [
                "{\"Location\":{\"Delete\":{\"items\":3,\"held\":3,\"outputSha256\":\"" + Convert.ToHexStringLower(done.OutputSha256.Span)
                + "\",\"stores\":{\"Sql:time.PunchLocation\":{\"Deleted\":3,\"HeldSkipped\":3}}}}}",
            ]);
        (await RowsAsync(database, "SELECT Action, EntityType, EntityId FROM compl.AuditEntry ORDER BY Seq;"))
            .ShouldBe([$"PersonalDataSimulated|RetentionRun|{run}", $"PersonalDataProcessed|RetentionRun|{run}"]);
        (await RowsAsync(database, "SELECT ScopeJson FROM compl.AuditEntry;")).ShouldAllBe(json => !json.Contains(bruno.ToString()), "counts, never a person");
        probes.ShouldBe([-1, -1], "the lock of the legal holds of the tenant is held while the handler works, in the dry run too");

        var again = (await SendAsync(database, Expire(run, dryRun: false))).Value;
        (again.AlreadyDone, again.ItemCount, again.HeldCount).ShouldBe((true, 3, 3));
        again.OutputSha256.ToArray().ShouldBe(done.OutputSha256.ToArray(), "what the run recorded");
        store.Calls.ShouldBe(2, "nothing ran again");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["3"]);

        await ExecuteAsync(database, $"UPDATE compl.RetentionRun SET Status = 'Completed', CompletedAtUtc = '2026-12-14T09:10:00' WHERE Id = '{run}';");
        (await SendAsync(database, Expire(run, dryRun: true))).Error!.Code.ShouldBe(PersonalDataPipeline.RetentionRunClosed);
        (await SendAsync(database, Expire(Guid.CreateVersion7(), dryRun: true))).Error!.Code.ShouldBe(PersonalDataPipeline.RetentionRunNotFound);
    }

    [Fact]
    public async Task D28_a_handler_that_erases_without_asking_IsHeld_is_refused_and_nothing_of_the_operation_is_kept()
    {
        var store = new LocationStore { AskNothing = true };
        await using var database = await DatabaseAsync(store);
        await WorldAsync(database, store);
        var run = await RunningRunAsync(database);

        (await Should.ThrowAsync<InvalidOperationException>(() => SendAsync(database, Expire(run, dryRun: false))))
            .Message.ShouldContain(nameof(PersonalDataProblem.ErasedWithoutAskingTheFilter));
        (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.PurgeLogEntry), (SELECT COUNT(*) FROM compl.AuditEntry), (SELECT SummaryJson FROM compl.RetentionRun);"))
            .ShouldBe(["0|0|{}"]);
        await Should.ThrowAsync<InvalidOperationException>(
            () => SendAsync(database, Expire(run, dryRun: true) with { Tenant = TestDatabase.TenantB }), "an operation of another tenant than the scope's");
        store.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task D56_an_ARCO_measure_executes_only_the_authorized_resolution_through_the_same_handlers_once_and_records_its_simulations()
    {
        var store = new LocationStore();
        await using var database = await DatabaseAsync(store);
        var (ana, _, _) = await WorldAsync(database, store);
        var (request, sha) = await AnsweredRequestAsync(database, ana);

        (await SendAsync(database, Arco(request, new byte[32], PersonalDataOperation.Suppress, dryRun: true))).Error!.Code
            .ShouldBe(PersonalDataPipeline.ArcoResolutionMismatch);
        (await SendAsync(database, Arco(request, sha, PersonalDataOperation.Block, dryRun: true))).Error!.Code
            .ShouldBe(PersonalDataPipeline.ArcoMeasureNotResolved, "the resolution suppresses, it does not block");
        (await SendAsync(database, Arco(Guid.CreateVersion7(), sha, PersonalDataOperation.Suppress, dryRun: true))).Error!.Code
            .ShouldBe(PersonalDataPipeline.ArcoRequestNotFound);

        var simulated = (await SendAsync(database, Arco(request, sha, PersonalDataOperation.Suppress, dryRun: true))).Value;
        store.Items.Count.ShouldBe(6, "a dry run touches nothing");
        var done = (await SendAsync(database, Arco(request, sha, PersonalDataOperation.Suppress, dryRun: false))).Value;
        var again = (await SendAsync(database, Arco(request, sha, PersonalDataOperation.Suppress, dryRun: false))).Value;

        (simulated.ItemCount, done.ItemCount, done.HeldCount, again.AlreadyDone, again.ItemCount).ShouldBe((3, 3, 0, true, 3));
        again.OutputSha256.ToArray().ShouldBe(done.OutputSha256.ToArray());
        store.Items.Select(static item => item.Id).ShouldBe([4L, 5L, 6L], "the data of Ana only");
        (await RowsAsync(database, "SELECT RetentionRunId, ArcoRequestId, Action, SubjectRef, ItemCount, ItemsSha256 FROM compl.PurgeLogEntry;"))
            .ShouldBe([$"null|{request}|Deleted|{ana}|3|{Hex(1, 2, 3)}"]);
        (await RowsAsync(database, "SELECT Measure, DataCategory, IsDryRun, ItemCount, HeldCount, OutputSha256 FROM compl.ArcoCommandRun ORDER BY IsDryRun DESC;"))
            .ShouldBe(
            [
                $"Suppress|Location|True|3|0|{Convert.ToHexStringLower(simulated.OutputSha256.Span)}",
                $"Suppress|Location|False|3|0|{Convert.ToHexStringLower(done.OutputSha256.Span)}",
            ]);
        (await RowsAsync(database, "SELECT Action, EntityType, EntityId FROM compl.AuditEntry ORDER BY Seq;"))
            .ShouldBe([$"PersonalDataSimulated|ArcoRequest|{request}", $"PersonalDataProcessed|ArcoRequest|{request}"]);
    }

    private static ExpirePersonalDataCommand Expire(Guid run, bool dryRun) => new(
        TestDatabase.TenantA, run, DataCategory.Location, RetentionMeasure.Delete, new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 6, 1, 0, 0)), dryRun);

    private static ExecuteArcoMeasureCommand Arco(Guid request, byte[] sha, PersonalDataOperation operation, bool dryRun) =>
        new(TestDatabase.TenantA, request, sha, DataCategory.Location, operation, UserId.From(Guid.CreateVersion7()), dryRun);

    private static string Hex(params long[] ids) => Convert.ToHexStringLower(PersonalDataItems.Sha256(ids));

    private static async Task<Result<PersonalDataReport>> SendAsync(TestDatabase database, ICommand<PersonalDataReport> command)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, Token);
    }

    // The host of the Worker: Platform, Organization (the placements), Compliance and the audit log, with the fake handler of the coordinates.
    private Task<TestDatabase> DatabaseAsync(LocationStore store) => TestDatabase.CreateAsync(sql, withRoles: true, withDataKeys: true, withLedger: true, configure: services =>
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddPlatformModule();
        services.AddOrganizationModule();
        services.AddComplianceModule();
        services.AddAuditLogOfTheHost();
        services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
        services.AddScoped<IPersonalDataHandler>(_ => new LocationHandler(store));
    });

    // Ana at Mérida and Bruno at Cancún, Bruno under a hold of Location; three coordinates of Ana, two of Bruno and one of a worker no one can place.
    private static async Task<(Guid Ana, Guid Bruno, Guid Stranger)> WorldAsync(TestDatabase database, LocationStore store)
    {
        var (ana, bruno, stranger, hold) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{bruno}'")), LegalHoldQueriesTests.CategoryOf(hold, "Location"));
        store.Items.AddRange([(1, ana), (2, ana), (3, ana), (4, bruno), (5, bruno), (6, stranger)]);
        return (ana, bruno, stranger);
    }

    // A cancellation of the coordinates of the worker, answered, with its authorized resolution in canonical form (JCS) and its SHA-256.
    private static async Task<(Guid Request, byte[] Sha)> AnsweredRequestAsync(TestDatabase database, Guid subject)
    {
        var (request, user) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var json = $$"""{"controller":"Employer","decidedAt":"2027-07-15T17:00:00.000Z","decidedBy":"{{user}}","decisions":[{"admissibility":"Admissible","category":"Location","grounds":[],"measure":"Suppress"}],"folio":"A-0001","requestId":"{{request}}","right":"Cancellation","v":1}""";
        var sha = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        await ExecuteAsync(database, $"""
            INSERT INTO compl.ArcoRequest (Id, TenantId, FolioNumber, Folio, Kind, Controller, Intake, Channel, SubjectEmployeeId, RequesterIsSubject,
                ReceivedAtUtc, ReceivedDate, Status, PreventiveAlertDate, ResponseDueDate, AnsweredAtUtc, OutcomeCode, EffectDueDate, CreatedByUserId)
            VALUES ('{request}', @tenant, 1, 'A-0001', 'Cancellation', 'Employer', 'HumanResources', 'Email', '{subject}', 1, '2027-07-01T15:00:00', '2027-07-01',
                'Answered', '2027-07-22', '2027-07-29', '2027-07-15T17:00:00', 'Granted', '2027-08-05', '{user}');
            INSERT INTO compl.ArcoResolution (TenantId, ArcoRequestId, CanonicalVersion, DecidedByUserId, DecidedAtUtc, OutcomeCode, CanonicalJson, ResolutionSha256)
            VALUES (@tenant, '{request}', 1, '{user}', '2027-07-15T17:00:00', 'Granted', N'{json}', 0x{Convert.ToHexString(sha)});
            """);
        return (request, sha);
    }

    // The run of tenant A of December 14, 2026, open and with nothing counted yet.
    private static async Task<Guid> RunningRunAsync(TestDatabase database)
    {
        var run = Guid.CreateVersion7();
        await ExecuteAsync(
            database,
            "INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson) "
            + $"VALUES ('{run}', @tenant, '2026-12-14', '2026-12-14T09:00:00', NULL, 'Running', N'{{}}');");
        return run;
    }

    // Whether another session could take the lock of the legal holds of tenant A right now: -1 while the pipeline holds it.
    private static async Task<int> ProbeLockAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @granted int;
            EXEC @granted = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0;
            IF @granted >= 0 EXEC sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';
            SELECT @granted;
            """;
        command.Parameters.AddWithValue("@resource", $"compl.LegalHold/{TestDatabase.TenantA.Value:N}");
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task ExecuteAsync(TestDatabase database, string statement)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        await command.ExecuteNonQueryAsync(Token);
    }

    // Each row of tenant A as its columns joined by '|': null, lower-case hex for binary, invariant text for the rest.
    private static async Task<List<string>> RowsAsync(TestDatabase database, string query)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => reader.IsDBNull(column) ? "null"
                : reader.GetValue(column) is byte[] bytes ? Convert.ToHexStringLower(bytes) : Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture))));
        }

        return rows;
    }

    /// <summary>The coordinates a fake store keeps in memory, by item and worker; <see cref="During"/> runs while a handler works.</summary>
    private sealed class LocationStore
    {
        public List<(long Id, Guid Employee)> Items { get; } = [];

        public int Calls { get; set; }

        public Func<Task>? During { get; set; }

        /// <summary>A handler that breaks the contract: it never asks <c>IsHeld()</c>.</summary>
        public bool AskNothing { get; init; }
    }

    /// <summary>A handler of <c>Location</c> in <c>time.PunchLocation</c>, as a module would write it: it asks the filter for each person and skips the held.</summary>
    private sealed class LocationHandler(LocationStore store) : IPersonalDataHandler
    {
        public DataCategory Category => DataCategory.Location;

        public PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchLocation");

        public PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum);

        public Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken) =>
            EraseAsync([.. store.Items], null, context.DryRun, context.LegalHolds, cancellationToken);

        public Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken) => Task.FromResult(
            PersonalDataResult.Of(PersonalDataOutcome.Of(PersonalDataAction.Delivered, context.Subject.Employee!.Value.Value, Of(context.Subject).Select(static item => item.Id))));

        public Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken) =>
            Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.CapturedTechnicalDatum));

        public Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken) =>
            EraseAsync(Of(context.Subject), context.Subject.Employee!.Value.Value, context.DryRun, context.LegalHolds, cancellationToken);

        private List<(long Id, Guid Employee)> Of(PersonalDataSubject subject) => [.. store.Items.Where(item => item.Employee == subject.Employee!.Value.Value)];

        private async Task<PersonalDataResult> EraseAsync(
            List<(long Id, Guid Employee)> candidates, Guid? subject, bool dryRun, ILegalHoldFilter holds, CancellationToken cancellationToken)
        {
            store.Calls++;
            if (store.During is { } during)
            {
                await during();
            }

            var outcomes = new List<PersonalDataOutcome>();
            var erased = new List<long>();
            foreach (var person in candidates.GroupBy(static item => item.Employee))
            {
                if (!store.AskNothing
                    && (await holds.IsHeldAsync(PersonalDataSubject.Of(EmployeeId.From(person.Key)), March2026, cancellationToken)).IsHeld)
                {
                    outcomes.Add(PersonalDataOutcome.Of(PersonalDataAction.HeldSkipped, person.Key, person.Select(static item => item.Id)));
                    continue;
                }

                erased.AddRange(person.Select(static item => item.Id));
            }

            outcomes.Add(PersonalDataOutcome.Of(PersonalDataAction.Deleted, subject, erased));
            if (!dryRun)
            {
                store.Items.RemoveAll(item => erased.Contains(item.Id));
            }

            return PersonalDataResult.Of(outcomes);
        }
    }
}
