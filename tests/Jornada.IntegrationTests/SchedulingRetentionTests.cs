using System.Globalization;
using Jornada.Application;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Organization;
using Jornada.Modules.Platform;
using Jornada.Modules.Scheduling;
using Jornada.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The measures of the handlers of <c>sched</c> (BLK-F1-033 part 33i-1c-2; D28, D56; 06 §8) over SQL Server, as the pipeline of Compliance calls them, with
/// a legal hold active on the worker: nothing of <c>sched</c> is ever erased by the application (the record of the workday is kept by law; the dissociation
/// keeps the pseudonymous rows and erases the agreement of remote work and the reason of a change of shift only through the privileged path of part 33g-1;
/// the block is of BLK-F2-001), so no hold is asked, what needs another path fails closed through the pipeline, the block of a resolution records only the
/// resolution, and every row of tenants A and B stays as it was, under the row-level security of <c>sched</c>.
/// </summary>
public sealed class SchedulingRetentionTests(SqlServerFixture sql)
{
    private static readonly string[] Tables = ["sched.ScheduleAssignment", "sched.HybridPattern", "sched.WorkModeAssignment", "sched.ShiftOverride"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task D28_under_a_legal_hold_a_resolution_on_the_worker_erases_nothing_of_sched_and_asks_no_hold_since_nothing_of_it_is_erased()
    {
        await using var database = await DatabaseAsync();
        var (ana, bruno) = await WorldAsync(database);
        var before = await SnapshotAsync(database);

        // Ana is held; Bruno is not: for both, the suppression does not apply (the record of the workday is kept by law), says why and asks nothing.
        foreach (var worker in new[] { ana, bruno })
        {
            foreach (var table in Tables)
            {
                var suppressed = await RunAsync(database, table, (handler, holds) => handler.SuppressAsync(Personal(worker, dryRun: false, holds), Token));
                (suppressed.Result.Applies, suppressed.Result.NotApplicableGround, suppressed.Result.Outcomes.Count, suppressed.Asked)
                    .ShouldBe((false, PersonalDataGround.LegalObligation, 0, 0), table);
            }
        }

        // The block of an ARCO resolution of TimeRecord (cancellation not admissible: block, 08 §4.10) records only the resolution (§4, SUPUESTO 11).
        var (request, sha) = await AnsweredRequestAsync(database, ana);
        var blocked = (await SendAsync(database, new ExecuteArcoMeasureCommand(
            TestDatabase.TenantA, request, sha, DataCategory.TimeRecord, PersonalDataOperation.Block, UserId.From(Guid.CreateVersion7()), DryRun: false))).Value;
        (blocked.AlreadyDone, blocked.ItemCount, blocked.HeldCount).ShouldBe((false, 0, 0));
        blocked.Stores.Where(static store => store.Store.Name.StartsWith("sched.", StringComparison.Ordinal))
            .Select(static store => $"{store.Store.Name}|{store.Result.Applies}|{store.Result.Outcomes.Count}|{store.Asked}")
            .ShouldBe(["sched.HybridPattern|True|0|0", "sched.ScheduleAssignment|True|0|0", "sched.ShiftOverride|True|0|0", "sched.WorkModeAssignment|True|0|0"]);
        (await RowsAsync(database, "SELECT Measure, DataCategory, IsDryRun, ItemCount, HeldCount FROM compl.ArcoCommandRun;")).ShouldBe(["Block|TimeRecord|False|0|0"]);

        (await SnapshotAsync(database)).ShouldBe(before, "nothing of sched changed, in A or in B");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);
    }

    [Fact]
    public async Task D28_under_a_legal_hold_the_retention_by_term_dissociates_the_pseudonymous_rows_as_they_are_and_fails_closed_on_the_rest()
    {
        await using var database = await DatabaseAsync();
        var (ana, bruno) = await WorldAsync(database);
        var before = await SnapshotAsync(database);
        var selections = new RetentionSelection[]
        {
            new RetentionSelection.OfSubjects([PersonalDataSubject.Of(EmployeeId.From(ana)), PersonalDataSubject.Of(EmployeeId.From(bruno))]),
            new RetentionSelection.RecordedBefore(Instant.FromUtc(2027, 1, 1, 0, 0)),
        };

        // Store by store, in the transaction of the unit of work, with the real filter of TimeRecord: the dissociation keeps the schedules and the hybrid
        // calendars as they are; the agreement of remote work and the reason of a change of shift go only with the privileged path (part 33g-1); the block
        // is of BLK-F2-001; R-LAB never deletes. No hold is asked: nothing is erased.
        foreach (var table in Tables)
        {
            foreach (var selection in selections)
            {
                foreach (var measure in Enum.GetValues<RetentionMeasure>())
                {
                    var pending = (table, measure) switch
                    {
                        (_, RetentionMeasure.Block) => "BLK-F2-001",
                        (_, RetentionMeasure.Delete) => "does not apply",
                        ("sched.WorkModeAssignment" or "sched.ShiftOverride", _) => "33g-1",
                        _ => null,
                    };
                    LegalHoldFilter? filter = null;
                    async Task<PersonalDataResult> Expire() =>
                        (await RunAsync(database, table, (handler, holds) => handler.ExpireAsync(Term(measure, selection, holds), Token), used => filter = used)).Result;
                    if (pending is null)
                    {
                        (await Expire()).Outcomes.ShouldBeEmpty($"{table} {measure}: 06 §8 keeps the pseudonymous row");
                    }
                    else
                    {
                        (await Should.ThrowAsync<InvalidOperationException>(Expire, $"{table} {measure}")).Message.ShouldContain(pending, Case.Sensitive);
                    }

                    filter!.Asked.ShouldBe(0, $"{table} {measure}");
                }
            }
        }

        // Through the pipeline, as the retention job runs it: the category fails closed, and nothing is recorded.
        var run = await RunningRunAsync(database);
        foreach (var (measure, pending) in new[] { (RetentionMeasure.Dissociate, "33g-1"), (RetentionMeasure.Block, "BLK-F2-001") })
        {
            var refused = await Should.ThrowAsync<InvalidOperationException>(
                () => SendAsync(database, new ExpirePersonalDataCommand(TestDatabase.TenantA, run, DataCategory.TimeRecord, measure, selections[0], DryRun: false)));
            refused.Message.ShouldContain(pending, Case.Sensitive, $"{measure}");
        }

        (await SnapshotAsync(database)).ShouldBe(before, "nothing of sched changed, in A or in B");
        (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.PurgeLogEntry), (SELECT COUNT(*) FROM compl.AuditEntry), (SELECT SummaryJson FROM compl.RetentionRun);"))
            .ShouldBe(["0|0|{}"]);
    }

    private static PersonalDataContext Personal(Guid worker, bool dryRun, ILegalHoldFilter holds) =>
        new(TestDatabase.TenantA, Guid.CreateVersion7(), PersonalDataSubject.Of(EmployeeId.From(worker)), dryRun, holds);

    private static RetentionContext Term(RetentionMeasure measure, RetentionSelection selection, ILegalHoldFilter holds) =>
        new(TestDatabase.TenantA, Guid.CreateVersion7(), measure, selection, false, holds);

    /// <summary>
    /// One call of the handler of <paramref name="table"/> as the pipeline makes it: in the tenant of A, in the transaction of the unit of work of its scope,
    /// with the real filter of the legal holds of <c>TimeRecord</c>; what it answered and how many times it asked.
    /// </summary>
    private static async Task<(PersonalDataResult Result, int Asked)> RunAsync(
        TestDatabase database, string table, Func<IPersonalDataHandler, ILegalHoldFilter, Task<PersonalDataResult>> call, Action<LegalHoldFilter>? used = null)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IPersonalDataHandler>()
            .Single(handler => handler.Category == DataCategory.TimeRecord && handler.Store.Name == table);
        var filter = new LegalHoldFilter(scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>(), TestDatabase.TenantA, DataCategory.TimeRecord, NullLogger.Instance);
        used?.Invoke(filter);
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(
            async _ => await call(handler, filter),
            Token);
        return (result.Value, filter.Asked);
    }

    private static async Task<Result<PersonalDataReport>> SendAsync(TestDatabase database, ICommand<PersonalDataReport> command)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, Token);
    }

    // The host of the Worker: Platform, Organization (its handlers and the placements of the holds), Scheduling (its handlers), Compliance and the audit log.
    private Task<TestDatabase> DatabaseAsync() =>
        TestDatabase.CreateAsync(sql, withRoles: true, withDataKeys: true, withLedger: true, withSchedules: true, configure: services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.AddPlatformModule();
            services.AddOrganizationModule();
            services.AddSchedulingModule();
            services.AddComplianceModule();
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
        });

    /// <summary>
    /// Ana at Mérida and Bruno at Cancún in tenant A, Carla in tenant B; for each, a template assigned to them alone, a work mode with an agreement of
    /// remote work and a change of shift with a reason; Ana and Carla hybrid, with their own calendar, Bruno remote; and an active legal hold on Ana's
    /// record of the workday.
    /// </summary>
    private static async Task<(Guid Ana, Guid Bruno)> WorldAsync(TestDatabase database)
    {
        var (ana, bruno, carla) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantB, carla, Guid.CreateVersion7());
        await SchedulesAsync(database, TestDatabase.TenantA, ana, hybrid: true);
        await SchedulesAsync(database, TestDatabase.TenantA, bruno, hybrid: false);
        await SchedulesAsync(database, TestDatabase.TenantB, carla, hybrid: true);
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{ana}'")), LegalHoldQueriesTests.CategoryOf(hold, "TimeRecord"));
        return (ana, bruno);
    }

    // A template of the tenant assigned to the worker, and their work mode with an agreement of remote work and a change of shift with a reason; hybrid,
    // with their own calendar.
    private static async Task SchedulesAsync(TestDatabase database, TenantId tenant, Guid worker, bool hybrid)
    {
        var (template, pattern) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var code = "T-" + Guid.CreateVersion7().ToString("N")[..12];
        List<string> statements =
        [
            $"INSERT INTO sched.WorkSchedule (Id, TenantId, Code, Name, Kind, Status) VALUES ('{template}', @tenant, '{code}', N'Plantilla', 'Fixed', 'Active');",
            "INSERT INTO sched.ScheduleAssignment (Id, TenantId, TargetType, TargetId, WorkScheduleId, ValidFrom) "
            + $"VALUES ('{Guid.CreateVersion7()}', @tenant, 'Employee', '{worker}', '{template}', '2026-01-01');",
            "INSERT INTO sched.ShiftOverride (Id, TenantId, EmployeeId, WorkdayDate, DefinitionJson, IsHolidayWorkDesignation, Reason) "
            + $"VALUES ('{Guid.CreateVersion7()}', @tenant, '{worker}', '2026-09-16', N'\"Rest\"', 0, N'Cita médica');",
        ];
        if (hybrid)
        {
            statements.Add("INSERT INTO sched.HybridPattern (Id, TenantId, OwnerType, OwnerId, WeekPatternJson, ValidFrom) "
                + $"VALUES ('{pattern}', @tenant, 'Employee', '{worker}', N'{{\"Mon\":\"Remote\"}}', '2026-01-01');");
        }

        statements.Add("INSERT INTO sched.WorkModeAssignment (Id, TenantId, EmployeeId, WorkMode, HybridPatternId, TeleworkAgreementRef, ValidFrom) "
            + $"VALUES ('{Guid.CreateVersion7()}', @tenant, '{worker}', '{(hybrid ? "Hybrid" : "Remote")}', {(hybrid ? $"'{pattern}'" : "NULL")}, 'TT-2026-001', '2026-01-01');");
        await LegalHoldQueriesTests.ExecuteAsync(database, tenant, [.. statements]);
    }

    // A cancellation of the record of the workday of the worker, answered "not admissible: block" (08 §4.10), with its resolution in canonical form (JCS)
    // and its SHA-256.
    private static async Task<(Guid Request, byte[] Sha)> AnsweredRequestAsync(TestDatabase database, Guid subject)
    {
        var (request, user) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var json = $$"""{"controller":"Employer","decidedAt":"2027-07-15T17:00:00.000Z","decidedBy":"{{user}}","decisions":[{"admissibility":"NotAdmissible","category":"TimeRecord","grounds":["LegalObligation"],"measure":"Block"}],"folio":"A-0001","requestId":"{{request}}","right":"Cancellation","v":1}""";
        var sha = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json));
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantA,
            $"""
            INSERT INTO compl.ArcoRequest (Id, TenantId, FolioNumber, Folio, Kind, Controller, Intake, Channel, SubjectEmployeeId, RequesterIsSubject,
                ReceivedAtUtc, ReceivedDate, Status, PreventiveAlertDate, ResponseDueDate, AnsweredAtUtc, OutcomeCode, EffectDueDate, CreatedByUserId)
            VALUES ('{request}', @tenant, 1, 'A-0001', 'Cancellation', 'Employer', 'HumanResources', 'Email', '{subject}', 1, '2027-07-01T15:00:00', '2027-07-01',
                'Answered', '2027-07-22', '2027-07-29', '2027-07-15T17:00:00', 'Denied', '2027-08-05', '{user}');
            """,
            $"""
            INSERT INTO compl.ArcoResolution (TenantId, ArcoRequestId, CanonicalVersion, DecidedByUserId, DecidedAtUtc, OutcomeCode, CanonicalJson, ResolutionSha256)
            VALUES (@tenant, '{request}', 1, '{user}', '2027-07-15T17:00:00', 'Denied', N'{json}', 0x{Convert.ToHexString(sha)});
            """);
        return (request, sha);
    }

    // The run of tenant A of December 14, 2026, open and with nothing counted yet.
    private static async Task<Guid> RunningRunAsync(TestDatabase database)
    {
        var run = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantA,
            "INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson) "
            + $"VALUES ('{run}', @tenant, '2026-12-14', '2026-12-14T09:00:00', NULL, 'Running', N'{{}}');");
        return run;
    }

    // Every row of the four tables in each tenant, under its row-level security, with every column (its version included, which any change moves).
    private static async Task<List<string>> SnapshotAsync(TestDatabase database)
    {
        var rows = new List<string>();
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            foreach (var table in Tables)
            {
                var read = await RowsAsync(database, $"SELECT * FROM {table} ORDER BY Id;", tenant);
                read.Count.ShouldBeGreaterThan(0, $"{tenant} {table}: every table holds rows to keep");
                rows.AddRange(read.Select(row => $"{tenant.Value}|{table}|{row}"));
            }
        }

        return rows;
    }

    // Each row of the tenant given (A by default), under its row-level security, as its columns joined by '|': null, lower-case hex for binary,
    // invariant text for the rest.
    private static async Task<List<string>> RowsAsync(TestDatabase database, string query, TenantId? tenant = null)
    {
        await using var connection = await database.OpenAsync(tenant ?? TestDatabase.TenantA);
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
}
