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
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The measures of the handlers of <c>org</c> (BLK-F1-033 part 33i-1c-1; D28, D56; 06 §8) over SQL Server, as the pipeline of Compliance calls them: the
/// invitations of a worker are deleted by term and by resolution with the same code, which asks the real filter of legal holds (over <c>compl.LegalHold</c>)
/// once per worker before erasing and leaves what a hold covers; under the row-level security of <c>org</c>. What needs the privileged path (part 33g-1)
/// or the job of BLK-F2-001 fails closed through the pipeline and keeps every row; the block of an ARCO resolution records only the resolution.
/// </summary>
public sealed class OrganizationRetentionTests(SqlServerFixture sql)
{
    private const string Invitations = "org.Invitation";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task D28_a_legal_hold_keeps_the_invitations_of_its_worker_and_the_deletion_by_term_or_by_resolution_takes_only_the_free_ones()
    {
        await using var database = await DatabaseAsync();
        var (ana, bruno, carla) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantB, carla, Guid.CreateVersion7());
        var anaInvitations = new[] { await InvitationAsync(database, TestDatabase.TenantA, ana, "Expired"), await InvitationAsync(database, TestDatabase.TenantA, ana, "Sent") };
        var brunoInvitation = await InvitationAsync(database, TestDatabase.TenantA, bruno, "Sent");
        var carlaInvitation = await InvitationAsync(database, TestDatabase.TenantB, carla, "Sent");
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{ana}'")), LegalHoldQueriesTests.CategoryOf(hold, "Account"));

        // By resolution: Ana is held, so nothing of hers is suppressed, and it says so.
        var suppressed = await RunAsync(database, (handler, holds) => handler.SuppressAsync(Personal(ana, dryRun: false, holds), Token));
        suppressed.Result.Outcomes.ShouldBe([PersonalDataOutcome.Of(PersonalDataAction.HeldSkipped, ana, anaInvitations)]);
        suppressed.Asked.ShouldBe(1);
        (await IdsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(3);

        // By term, of the people the job selects: the dry run counts; the run deletes Bruno's, keeps Ana's and never reaches Carla in tenant B.
        var dry = await RunAsync(database, (handler, holds) => handler.ExpireAsync(Term(dryRun: true, holds, ana, bruno, carla), Token));
        dry.Result.Outcomes.ShouldBe(
            [PersonalDataOutcome.Of(PersonalDataAction.Deleted, null, [brunoInvitation]), PersonalDataOutcome.Of(PersonalDataAction.HeldSkipped, null, anaInvitations)]);
        (await IdsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(3, "a dry run touches nothing");
        var expired = await RunAsync(database, (handler, holds) => handler.ExpireAsync(Term(dryRun: false, holds, ana, bruno, carla), Token));
        expired.Result.Outcomes.ShouldBe(dry.Result.Outcomes);
        (expired.Asked, expired.Held).ShouldBe((2, 1), "once per worker with invitations, before erasing");
        (await IdsAsync(database, TestDatabase.TenantA)).ShouldBe(anaInvitations, ignoreOrder: true);
        (await IdsAsync(database, TestDatabase.TenantB)).ShouldBe([carlaInvitation], "row-level security: a run of A never reaches B");

        // A worker without a hold and without invitations: nothing to ask, nothing to delete.
        var none = await RunAsync(database, (handler, holds) => handler.SuppressAsync(Personal(bruno, dryRun: false, holds), Token));
        (none.Result.Outcomes.Count, none.Asked).ShouldBe((0, 0));
    }

    [Fact]
    public async Task What_needs_the_privileged_path_or_the_job_of_BLK_F2_001_fails_closed_through_the_pipeline_and_the_block_of_a_resolution_records_only_it()
    {
        await using var database = await DatabaseAsync();
        var (ana, bruno) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        var invitation = await InvitationAsync(database, TestDatabase.TenantA, ana, "Sent");
        var run = await RunningRunAsync(database);
        var selection = new RetentionSelection.OfSubjects([PersonalDataSubject.Of(EmployeeId.From(ana))]);

        // Account by term (R-CTA): the contact of org.Employee is erased only with the dissociation (part 33g-1), so the whole category fails closed and
        // the invitation stays; TimeRecord by term: the dissociation (part 33g-1) and the block (BLK-F2-001) fail closed too.
        foreach (var (category, measure, pending) in new[]
        {
            (DataCategory.Account, RetentionMeasure.Delete, "33g-1"), (DataCategory.TimeRecord, RetentionMeasure.Dissociate, "33g-1"),
            (DataCategory.TimeRecord, RetentionMeasure.Block, "BLK-F2-001"),
        })
        {
            var refused = await Should.ThrowAsync<InvalidOperationException>(
                () => SendAsync(database, new ExpirePersonalDataCommand(TestDatabase.TenantA, run, category, measure, selection, DryRun: false)));
            refused.Message.ShouldContain(pending, Case.Sensitive, $"{category} {measure}");
        }

        (await IdsAsync(database, TestDatabase.TenantA)).ShouldBe([invitation]);
        (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.PurgeLogEntry), (SELECT COUNT(*) FROM compl.AuditEntry), (SELECT SummaryJson FROM compl.RetentionRun);"))
            .ShouldBe(["0|0|{}"]);

        // The block of an ARCO resolution of TimeRecord (cancellation not admissible: block, 08 §4.10) records only the resolution (§4, SUPUESTO 11).
        var (request, sha) = await AnsweredRequestAsync(database, ana);
        var blocked = (await SendAsync(database, new ExecuteArcoMeasureCommand(
            TestDatabase.TenantA, request, sha, DataCategory.TimeRecord, PersonalDataOperation.Block, UserId.From(Guid.CreateVersion7()), DryRun: false))).Value;
        (blocked.AlreadyDone, blocked.ItemCount, blocked.HeldCount).ShouldBe((false, 0, 0));
        (await RowsAsync(database, "SELECT Measure, DataCategory, IsDryRun, ItemCount FROM compl.ArcoCommandRun;")).ShouldBe(["Block|TimeRecord|False|0"]);
        (await RowsAsync(database, $"SELECT DataLifecycleState, BlockedAtUtc FROM org.Employee WHERE Id = '{ana}';")).ShouldBe(["Active|null"]);
    }

    private static PersonalDataContext Personal(Guid worker, bool dryRun, ILegalHoldFilter holds) =>
        new(TestDatabase.TenantA, Guid.CreateVersion7(), PersonalDataSubject.Of(EmployeeId.From(worker)), dryRun, holds);

    private static RetentionContext Term(bool dryRun, ILegalHoldFilter holds, params Guid[] workers) => new(
        TestDatabase.TenantA, Guid.CreateVersion7(), RetentionMeasure.Delete,
        new RetentionSelection.OfSubjects([.. workers.Select(static worker => PersonalDataSubject.Of(EmployeeId.From(worker)))]), dryRun, holds);

    /// <summary>
    /// One call of the handler of the invitations as the pipeline makes it: in the tenant of A, in the transaction of the unit of work of its scope, with the
    /// real filter of the legal holds of <c>Account</c>; what it answered and how many times it asked.
    /// </summary>
    private static async Task<(PersonalDataResult Result, int Asked, int Held)> RunAsync(
        TestDatabase database, Func<IPersonalDataHandler, ILegalHoldFilter, Task<PersonalDataResult>> call)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IPersonalDataHandler>()
            .Single(static handler => handler.Category == DataCategory.Account && handler.Store.Name == Invitations);
        var filter = new LegalHoldFilter(scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>(), TestDatabase.TenantA, DataCategory.Account, NullLogger.Instance);
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(
            async _ => await call(handler, filter),
            Token);
        return (result.Value, filter.Asked, filter.Held);
    }

    private static async Task<Result<PersonalDataReport>> SendAsync(TestDatabase database, ICommand<PersonalDataReport> command)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, Token);
    }

    // The host of the Worker: Platform, Organization (its handlers and the placements of the holds), Compliance and the audit log.
    private Task<TestDatabase> DatabaseAsync() =>
        TestDatabase.CreateAsync(sql, withRoles: true, withDataKeys: true, withLedger: true, configure: services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.AddPlatformModule();
            services.AddOrganizationModule();
            services.AddComplianceModule();
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
        });

    // An invitation of the worker by e-mail, with an activation code, as Organization writes it.
    private static async Task<Guid> InvitationAsync(TestDatabase database, TenantId tenant, Guid worker, string status)
    {
        var id = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            tenant,
            "INSERT INTO org.Invitation (Id, TenantId, EmployeeId, Channel, Status, SentAtUtc, ExpiresAtUtc, ActivatedAtUtc, ActivationCodeId, ReminderCount) "
            + $"VALUES ('{id}', @tenant, '{worker}', 'Email', '{status}', '2026-01-03T15:00:00', '2026-01-10T15:00:00', NULL, '{Guid.CreateVersion7()}', 0);");
        return id;
    }

    private static async Task<List<Guid>> IdsAsync(TestDatabase database, TenantId tenant) =>
        [.. (await RowsAsync(database, "SELECT Id FROM org.Invitation;", tenant)).Select(Guid.Parse)];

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

    // Each row of the tenant given (A by default), under its row-level security, as its columns joined by '|'.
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
                : Convert.ToString(reader.GetValue(column), System.Globalization.CultureInfo.InvariantCulture))));
        }

        return rows;
    }
}
