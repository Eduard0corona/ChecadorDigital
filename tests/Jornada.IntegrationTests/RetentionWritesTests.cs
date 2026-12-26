using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Auditing;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Compliance.Retention;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The writes of the pipeline of personal data through the signed procedures of <c>retention</c> (06 §8, writes of the pipeline, <c>PA-021-19</c>;
/// ADR-IMP-015; BLK-F1-033 part 33g-1c): the purge log of a run or of an ARCO request, the summary of the run and the execution of an ARCO measure, each
/// procedure in the transaction of the operation, with the lock of the legal holds of the tenant, and each writing only the rows of that operation. Every
/// case runs with the permissions the migrator gives: as a member of <c>jornada_retention_role</c> impersonated in its own transaction, or as a real
/// login of the role behind the composition of the retention host. The audit log of the pipeline ((k) on it) is in <see cref="RetentionAuditTests"/> (part 33g-1d).
/// </summary>
[Trait("TST", "TST-119")]
public sealed class RetentionWritesTests(SqlServerFixture sql)
{
    private const string RetentionUser = "test_retention";

    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000004f3"));

    private static readonly string Digest = new('a', 64);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SEC_004_the_role_writes_the_purge_log_the_summary_and_the_execution_only_through_the_signed_procedures_of_the_operation()
    {
        await using var database = await DatabaseAsync();
        var (ana, _) = await PeopleAsync(database);
        var (request, sha) = await RequestAsync(database, ana, 1, "Cancellation", ("Location", "Suppress"));
        var run = await PersonalDataPipelineTests.RunningRunAsync(database);

        // TST-119 (j): the role inserts nothing directly, with or without the lock, and does not touch the summary of a run.
        foreach (var statement in new[]
        {
            $"""
            INSERT INTO compl.ArcoCommandRun (Id, TenantId, ArcoRequestId, ResolutionSha256, Measure, DataCategory, IsDryRun, OperatorUserId, StartedAtUtc,
                CompletedAtUtc, ItemCount, HeldCount, OutputSha256)
            VALUES (NEWID(), @tenant, '{request}', 0x{Convert.ToHexString(sha)}, 'Suppress', 'Location', 0, '{Hr}', '2027-07-16T10:00:00', '2027-07-16T10:00:01',
                0, 0, 0x{Digest});
            """,
            $"""
            INSERT INTO compl.PurgeLogEntry (TenantId, RetentionRunId, ArcoRequestId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256, RecordedAtUtc)
            VALUES (@tenant, '{run}', NULL, 'Location', 'Sql', 'Deleted', NULL, 1, 0x{Digest}, '2026-12-14T09:01:00');
            """,
            $"UPDATE compl.RetentionRun SET SummaryJson = N'{{}}' WHERE Id = '{run}';",
        })
        {
            (await OperationAsync(database, (connection, transaction) => ExecuteAsync(connection, transaction, statement))).ShouldBe(229, statement);
        }

        // Another identity of the application cannot run the procedures.
        await using (var connection = await database.OpenAsync())
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        }

        foreach (var (procedure, parameters) in new[] { RunLog(run, "Delete", Line("Deleted")), ArcoRun(request, sha, "Suppress", "Location", dryRun: true) })
        {
            (await OperationAsync(database, (connection, transaction) => CallAsync(connection, transaction, procedure, parameters), user: "test_api"))
                .ShouldBe(229, procedure);
        }

        (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.ArcoCommandRun), (SELECT COUNT(*) FROM compl.PurgeLogEntry), (SELECT SummaryJson FROM compl.RetentionRun);"))
            .ShouldBe(["0|0|{}"]);
    }

    [Fact]
    public async Task D56_the_ARCO_writes_need_the_lock_the_authorized_resolution_and_its_measure_and_record_a_real_execution_only_once()
    {
        await using var database = await DatabaseAsync();
        var (ana, bruno) = await PeopleAsync(database);
        var (request, sha) = await RequestAsync(database, ana, 1, "Cancellation", ("Location", "Suppress"));
        var (access, accessSha) = await RequestAsync(database, bruno, 2, "Access", ("Location", "Deliver"));
        var (twice, twiceSha) = await RequestAsync(database, bruno, 3, "Cancellation", ("Location", "Suppress"), ("Location", "Suppress"));
        var (closed, closedSha) = await RequestAsync(database, ana, 4, "Cancellation", ("Location", "Suppress"));
        await CloseAsync(database, closed);
        var other = sha.ToArray();
        other[0] ^= 0xff;

        // Outside the operation: each case fails before writing.
        var refused = new (string Why, int Number, bool Context, bool Locked, (string, (string, object?)[]) Call)[]
        {
            ("no lock of the legal holds", 52002, true, false, ArcoRun(request, sha, "Suppress", "Location", dryRun: false)),
            ("no lock, purge log", 52002, true, false, ArcoLog(request, sha, "Suppress", "Location", Line("Deleted"))),
            ("another resolution", 52002, true, true, ArcoRun(request, other, "Suppress", "Location", dryRun: true)),
            ("another resolution, purge log", 52002, true, true, ArcoLog(request, other, "Suppress", "Location", Line("Deleted"))),
            ("the resolution of another request", 52002, true, true, ArcoRun(request, accessSha, "Suppress", "Location", dryRun: true)),
            ("a measure it does not order", 52002, true, true, ArcoRun(request, sha, "Deliver", "Location", dryRun: true)),
            ("a category it does not resolve", 52002, true, true, ArcoRun(request, sha, "Suppress", "Selfie", dryRun: true)),
            ("two decisions of one category", 52002, true, true, ArcoRun(twice, twiceSha, "Suppress", "Location", dryRun: true)),
            ("a real delivery", 52002, true, true, ArcoRun(access, accessSha, "Deliver", "Location", dryRun: false)),
            ("a delivery leaves no purge log", 52002, true, true, ArcoLog(access, accessSha, "Deliver", "Location", Line("Deleted"))),
            ("a request no longer answered", 52002, true, true, ArcoRun(closed, closedSha, "Suppress", "Location", dryRun: true)),
            ("a request no longer answered, purge log", 52002, true, true, ArcoLog(closed, closedSha, "Suppress", "Location", Line("Deleted"))),
            ("an unknown request", 52002, true, true, ArcoRun(Guid.CreateVersion7(), sha, "Suppress", "Location", dryRun: true)),
            ("an action the measure does not order", 52002, true, true, ArcoLog(request, sha, "Suppress", "Location", Line("Blocked"))),
            ("a delivery in the purge log", 52002, true, true, ArcoLog(request, sha, "Suppress", "Location", Line("Delivered"))),
            ("no lines", 52001, true, true, ArcoLog(request, sha, "Suppress", "Location", "[]")),
            ("a measure in lowercase (the comparison is binary)", 52002, true, true, ArcoRun(request, sha, "suppress", "Location", dryRun: true)),
            ("a category in lowercase, purge log", 52002, true, true, ArcoLog(request, sha, "Suppress", "location", Line("Deleted"))),
            ("an action in lowercase", 52002, true, true, ArcoLog(request, sha, "Suppress", "Location", Line("deleted"))),
            ("the tenant of B with the context of A", 52000, true, true, ArcoRun(request, sha, "Suppress", "Location", dryRun: true, TestDatabase.TenantB)),
            ("no context of tenant", 52000, false, false, ArcoRun(request, sha, "Suppress", "Location", dryRun: true)),
            ("no tenant", 52001, true, true, ArcoLog(request, sha, "Suppress", "Location", Line("Deleted"), noTenant: true)),
        };
        foreach (var (why, number, context, locked, (procedure, parameters)) in refused)
        {
            (await OperationAsync(database, (connection, transaction) => CallAsync(connection, transaction, procedure, parameters), context, locked)).ShouldBe(number, why);
        }

        (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.ArcoCommandRun), (SELECT COUNT(*) FROM compl.PurgeLogEntry);")).ShouldBe(["0|0"]);

        // A rolled-back operation leaves nothing (TST-119 (j)).
        (await OperationAsync(database, Both(ArcoLog(request, sha, "Suppress", "Location", Line("Deleted")), ArcoRun(request, sha, "Suppress", "Location", dryRun: false)), commit: false))
            .ShouldBeNull();
        (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.ArcoCommandRun), (SELECT COUNT(*) FROM compl.PurgeLogEntry);")).ShouldBe(["0|0"]);

        // A dry run, then the real execution with its purge log: the procedure puts the request, the category and the instant.
        (await OperationAsync(database, Both(ArcoRun(request, sha, "Suppress", "Location", dryRun: true)))).ShouldBeNull();
        var lines = $$"""[{"store":"Sql","action":"Deleted","subjectRef":"{{ana}}","itemCount":3,"itemsSha256":"{{Digest}}"},{"store":"Blob","action":"Dissociated","subjectRef":null,"itemCount":1,"itemsSha256":"{{new string('b', 64)}}"},{"store":"Sql","action":"HeldSkipped","subjectRef":"{{bruno}}","itemCount":2,"itemsSha256":"{{new string('c', 64)}}"}]""";
        (await OperationAsync(database, Both(ArcoLog(request, sha, "Suppress", "Location", lines), ArcoRun(request, sha, "Suppress", "Location", dryRun: false)))).ShouldBeNull();
        (await RowsAsync(database, "SELECT RetentionRunId, ArcoRequestId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256, RecordedAtUtc FROM compl.PurgeLogEntry;"))
            .ShouldBe(
                [
                    $"null|{request}|Location|Sql|Deleted|{ana}|3|{Digest}|2027-07-16 10:00:02", $"null|{request}|Location|Blob|Dissociated|null|1|{new string('b', 64)}|2027-07-16 10:00:02",
                    $"null|{request}|Location|Sql|HeldSkipped|{bruno}|2|{new string('c', 64)}|2027-07-16 10:00:02",
                ],
                ignoreOrder: true);
        (await RowsAsync(database, "SELECT ArcoRequestId, Measure, DataCategory, IsDryRun, ItemCount, HeldCount, OutputSha256 FROM compl.ArcoCommandRun ORDER BY IsDryRun DESC;"))
            .ShouldBe([$"{request}|Suppress|Location|True|3|1|{Digest}", $"{request}|Suppress|Location|False|3|1|{Digest}"]);

        // Executed: neither its record nor its purge log are written again; a dry run still is.
        (await OperationAsync(database, Both(ArcoRun(request, sha, "Suppress", "Location", dryRun: false)))).ShouldBe(52003);
        (await OperationAsync(database, Both(ArcoLog(request, sha, "Suppress", "Location", Line("Deleted"))))).ShouldBe(52003);
        (await OperationAsync(database, Both(ArcoRun(request, sha, "Suppress", "Location", dryRun: true)))).ShouldBeNull();
        (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.ArcoCommandRun WHERE IsDryRun = 0), (SELECT COUNT(*) FROM compl.ArcoCommandRun), (SELECT COUNT(*) FROM compl.PurgeLogEntry);"))
            .ShouldBe(["1|3|3"]);

        // A dry run of a delivery is recorded: the access is simulated here and delivered only with its package.
        (await OperationAsync(database, Both(ArcoRun(access, accessSha, "Deliver", "Location", dryRun: true)))).ShouldBeNull();
    }

    [Fact]
    public async Task D28_the_writes_of_a_run_need_the_lock_and_the_open_run_and_add_only_their_measure_to_its_summary_once()
    {
        await using var database = await DatabaseAsync();
        await PeopleAsync(database);
        var run = await PersonalDataPipelineTests.RunningRunAsync(database);
        var completed = Guid.CreateVersion7();
        await ExecuteAsync(database, "INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson) "
            + $"VALUES ('{completed}', @tenant, '2026-12-13', '2026-12-13T09:00:00', '2026-12-13T09:10:00', 'Completed', N'{{}}');");

        var refused = new (string Why, int Number, bool Context, bool Locked, (string, (string, object?)[]) Call)[]
        {
            ("no lock of the legal holds", 52002, true, false, RunLog(run, "Delete", Line("Deleted"))),
            ("no lock, summary", 52002, true, false, RunSummary(run, "Delete")),
            ("a completed run", 52002, true, true, RunLog(completed, "Delete", Line("Deleted"))),
            ("a completed run, summary", 52002, true, true, RunSummary(completed, "Delete")),
            ("an unknown run", 52002, true, true, RunSummary(Guid.CreateVersion7(), "Delete")),
            ("a measure of no run", 52002, true, true, RunLog(run, "Suppress", Line("Deleted"))),
            ("a measure of no run, summary", 52002, true, true, RunSummary(run, "Suppress")),
            ("a category of no run", 52002, true, true, RunSummary(run, "Delete", category: "Location\".\"x")),
            ("an action the measure does not order", 52002, true, true, RunLog(run, "Delete", Line("Dissociated"))),
            ("a truncation", 52002, true, true, RunLog(run, "Delete", Line("Truncated"))),
            ("a measure in lowercase (the comparison is binary)", 52002, true, true, RunLog(run, "delete", Line("Deleted"))),
            ("a category in lowercase, summary", 52002, true, true, RunSummary(run, "Delete", category: "location")),
            ("an action in lowercase", 52002, true, true, RunLog(run, "Delete", Line("deleted"))),
            ("an entry that is no object", 52001, true, true, RunSummary(run, "Delete", entry: "[1]")),
            ("lines that are no array", 52001, true, true, RunLog(run, "Delete", "{}")),
            ("the tenant of B with the context of A", 52000, true, true, RunSummary(run, "Delete", tenant: TestDatabase.TenantB)),
            ("no context of tenant", 52000, false, false, RunLog(run, "Delete", Line("Deleted"))),
        };
        foreach (var (why, number, context, locked, (procedure, parameters)) in refused)
        {
            (await OperationAsync(database, (connection, transaction) => CallAsync(connection, transaction, procedure, parameters), context, locked)).ShouldBe(number, why);
        }

        (await OperationAsync(database, Both(RunLog(run, "Delete", Line("Deleted")), RunSummary(run, "Delete")), commit: false)).ShouldBeNull();
        (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.PurgeLogEntry), (SELECT SummaryJson FROM compl.RetentionRun WHERE Id = @run);", run))
            .ShouldBe(["0|{}"], "a rolled-back operation leaves nothing");

        // The measure: its purge log, then its entry; the run, the category and the instant are those of the procedure.
        var lines = $$"""[{"store":"Sql","action":"Deleted","subjectRef":null,"itemCount":3,"itemsSha256":"{{Digest}}"},{"store":"Sql","action":"HeldSkipped","subjectRef":"{{Hr}}","itemCount":2,"itemsSha256":"{{new string('c', 64)}}"}]""";
        (await OperationAsync(database, Both(RunLog(run, "Delete", lines), RunSummary(run, "Delete")))).ShouldBeNull();
        (await RowsAsync(database, "SELECT RetentionRunId, ArcoRequestId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256, RecordedAtUtc FROM compl.PurgeLogEntry;"))
            .ShouldBe(
                [$"{run}|null|Location|Sql|Deleted|null|3|{Digest}|2026-12-14 09:01:00", $"{run}|null|Location|Sql|HeldSkipped|{Hr}|2|{new string('c', 64)}|2026-12-14 09:01:00"],
                ignoreOrder: true);

        // Recorded: neither the purge log nor the entry of the measure are written again; another measure of the category and another category are added
        // next to it, and nothing else of the summary changes.
        (await OperationAsync(database, Both(RunLog(run, "Delete", Line("Deleted"))))).ShouldBe(52003);
        (await OperationAsync(database, Both(RunSummary(run, "Delete")))).ShouldBe(52003);
        (await OperationAsync(database, Both(RunSummary(run, "Dissociate"), RunSummary(run, "Block", category: "Selfie")))).ShouldBeNull();
        JsonNode.DeepEquals(
                JsonNode.Parse((await RowsAsync(database, "SELECT SummaryJson FROM compl.RetentionRun WHERE Id = @run;", run)).Single()),
                JsonNode.Parse($$$"""{"Location":{"Delete":{{{Entry}}},"Dissociate":{{{Entry}}}},"Selfie":{"Block":{{{Entry}}}}}"""))
            .ShouldBeTrue();
        (await RowsAsync(database, "SELECT SummaryJson FROM compl.RetentionRun WHERE Id = @run;", completed)).ShouldBe(["{}"], "the other run");

        // A summary the pipeline could not read is not composed on.
        await ExecuteAsync(database, $"UPDATE compl.RetentionRun SET SummaryJson = N'{{\"Network\":1}}' WHERE Id = '{run}';");
        (await OperationAsync(database, Both(RunSummary(run, "Delete", category: "Network")))).ShouldBe(52002);
        (await RowsAsync(database, "SELECT SummaryJson FROM compl.RetentionRun WHERE Id = @run;", run)).ShouldBe(["{\"Network\":1}"]);
    }

    [Fact]
    public async Task D56_each_procedure_logs_exactly_the_actions_the_pipeline_allows_for_its_operation()
    {
        await using var database = await DatabaseAsync();
        var (ana, bruno) = await PeopleAsync(database);
        var run = await PersonalDataPipelineTests.RunningRunAsync(database);
        var (suppress, suppressSha) = await RequestAsync(database, ana, 1, "Cancellation", ("Location", "Suppress"));
        var (block, blockSha) = await RequestAsync(database, bruno, 2, "Opposition", ("TimeRecord", "Block"));

        var operations = new (string Name, IReadOnlySet<PersonalDataAction> Allowed, Func<PersonalDataAction, (string, (string, object?)[])> Call)[]
        {
            ("Expire Delete", PersonalDataOperations.Allowed(PersonalDataOperation.Expire, RetentionMeasure.Delete), action => RunLog(run, "Delete", Line($"{action}"))),
            ("Expire Dissociate", PersonalDataOperations.Allowed(PersonalDataOperation.Expire, RetentionMeasure.Dissociate), action => RunLog(run, "Dissociate", Line($"{action}"))),
            ("Expire Block", PersonalDataOperations.Allowed(PersonalDataOperation.Expire, RetentionMeasure.Block), action => RunLog(run, "Block", Line($"{action}"))),
            ("Suppress", PersonalDataOperations.Allowed(PersonalDataOperation.Suppress, null), action => ArcoLog(suppress, suppressSha, "Suppress", "Location", Line($"{action}"))),
            ("Block", PersonalDataOperations.Allowed(PersonalDataOperation.Block, null), action => ArcoLog(block, blockSha, "Block", "TimeRecord", Line($"{action}"))),
        };
        foreach (var (name, allowed, call) in operations)
        {
            foreach (var action in Enum.GetValues<PersonalDataAction>())
            {
                var (procedure, parameters) = call(action);
                (await OperationAsync(database, (connection, transaction) => CallAsync(connection, transaction, procedure, parameters), commit: false))
                    .ShouldBe(allowed.Contains(action) ? null : 52002, $"{name}: {action}");
            }
        }

        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);
    }

    [Fact]
    public async Task D56_in_the_retention_host_the_pipeline_runs_whole_with_the_real_role_only_through_the_signed_procedures_and_rolls_back_whole()
    {
        await using var database = await DatabaseAsync();
        var store = new PersonalDataPipelineTests.LocationStore();
        var (ana, bruno, stranger) = await PersonalDataPipelineTests.WorldAsync(database, store);
        var (request, sha) = await PersonalDataPipelineTests.AnsweredRequestAsync(database, ana);
        var run = await PersonalDataPipelineTests.RunningRunAsync(database);
        void Handler(IServiceCollection services) => services.AddScoped<IPersonalDataHandler>(_ => new PersonalDataPipelineTests.LocationHandler(store));

        // The composition of the retention host over the connection of the owner: the pipeline writes the same rows as through the context of the module.
        await using (var signed = RetentionReadsTests.RetentionHost(database.ConnectionString, signed: true, Handler))
        {
            var suppressed = (await SendAsync(signed, new ExecuteArcoMeasureCommand(
                TestDatabase.TenantA, request, sha, DataCategory.Location, PersonalDataOperation.Suppress, Hr, DryRun: false))).Value;
            var expired = (await SendAsync(signed, Expire(run, RetentionMeasure.Delete))).Value;
            (suppressed.ItemCount, expired.ItemCount, expired.HeldCount).ShouldBe((3, 0, 3));
            (await RowsAsync(database, "SELECT RetentionRunId, ArcoRequestId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256 FROM compl.PurgeLogEntry;"))
                .ShouldBe(
                    [
                        $"null|{request}|Location|Sql|Deleted|{ana}|3|{Hex(1, 2, 3)}", $"{run}|null|Location|Sql|HeldSkipped|{bruno}|2|{Hex(4, 5)}",
                        $"{run}|null|Location|Sql|HeldSkipped|{stranger}|1|{Hex(6)}",
                    ],
                    ignoreOrder: true);
            (await RowsAsync(database, "SELECT Measure, DataCategory, IsDryRun, ItemCount, HeldCount, OutputSha256, OperatorUserId FROM compl.ArcoCommandRun;"))
                .ShouldBe([$"Suppress|Location|False|3|0|{Convert.ToHexStringLower(suppressed.OutputSha256.Span)}|{Hr}"]);
            JsonNode.DeepEquals(
                    JsonNode.Parse((await RowsAsync(database, "SELECT SummaryJson FROM compl.RetentionRun WHERE Id = @run;", run)).Single()),
                    JsonNode.Parse(
                        "{\"Location\":{\"Delete\":{\"items\":0,\"held\":3,\"outputSha256\":\"" + Convert.ToHexStringLower(expired.OutputSha256.Span)
                        + "\",\"stores\":{\"Sql:time.PunchLocation\":{\"Deleted\":0,\"HeldSkipped\":3}}}}}"))
                .ShouldBeTrue();
            (await RowsAsync(database, "SELECT Action FROM compl.AuditEntry ORDER BY Seq;")).ShouldBe([PersonalDataPipeline.Processed, PersonalDataPipeline.Processed]);
            (await SendAsync(signed, Expire(run, RetentionMeasure.Delete))).Value.AlreadyDone.ShouldBeTrue("the summary written by the procedure is read back");
        }

        // With a real login of the role the whole operation runs (part 33g-1d): its reads, its writes and its audit log (the head, the entry and its
        // network) go only through the signed procedures. An operation that fails after its audit entry rolls back whole (TST-119 (k)): its purge log, its
        // summary, its entry and the head; the next one goes on from where the audit log was.
        var other = Guid.CreateVersion7();
        await ExecuteAsync(database, "INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson) "
            + $"VALUES ('{other}', @tenant, '2026-12-15', '2026-12-15T09:00:00', NULL, 'Running', N'{{}}');");
        var audited = new List<string>();
        var failAfterAudit = false;
        await using (var retention = RetentionReadsTests.RetentionHost(await RetentionReadsTests.LoginAsync(database), signed: true, services =>
        {
            Handler(services);
            services.Replace(ServiceDescriptor.Scoped<IAuditTrail>(
                scope => new ReachedAudit(ActivatorUtilities.CreateInstance<AuditTrail>(scope), audited, () => failAfterAudit)));
        }))
        {
            var dissociated = (await SendAsync(retention, Expire(run, RetentionMeasure.Dissociate))).Value;
            var simulated = (await SendAsync(retention, new ExecuteArcoMeasureCommand(
                TestDatabase.TenantA, request, sha, DataCategory.Location, PersonalDataOperation.Suppress, Hr, DryRun: true))).Value;
            (dissociated.AlreadyDone, dissociated.HeldCount, simulated.AlreadyDone).ShouldBe((false, 3, false));

            failAfterAudit = true;
            await Should.ThrowAsync<InvalidOperationException>(() => SendAsync(retention, Expire(other, RetentionMeasure.Delete)));
            failAfterAudit = false;
            (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.PurgeLogEntry WHERE RetentionRunId = @run), (SELECT SummaryJson FROM compl.RetentionRun WHERE Id = @run), (SELECT COUNT(*) FROM compl.AuditEntry);", other))
                .ShouldBe(["0|{}|4"], "the failed operation left nothing, its audit entry included");
            (await SendAsync(retention, Expire(other, RetentionMeasure.Delete))).Value.AlreadyDone.ShouldBeFalse();
        }

        audited.ShouldBe([PersonalDataPipeline.Processed, PersonalDataPipeline.Simulated, PersonalDataPipeline.Processed, PersonalDataPipeline.Processed]);
        (await RowsAsync(database, "SELECT (SELECT COUNT(*) FROM compl.PurgeLogEntry), (SELECT COUNT(*) FROM compl.ArcoCommandRun), (SELECT COUNT(*) FROM compl.AuditEntry);"))
            .ShouldBe(["7|2|5"]);
        JsonNode.Parse((await RowsAsync(database, "SELECT SummaryJson FROM compl.RetentionRun WHERE Id = @run;", run)).Single())!["Location"]!.AsObject()
            .Select(static pair => pair.Key).ShouldBe(["Delete", "Dissociate"], ignoreOrder: true);
        var entries = await AuditLogRows.ReadEntriesAsync(database, TestDatabase.TenantA);
        entries.Select(static entry => entry.Seq).ShouldBe([1L, 2L, 3L, 4L, 5L], "the seq of the rolled-back entry was given again");
        var verification = AuditChainVerifier.Verify(
            TestDatabase.TenantA.Value, entries.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());

        // Outside the transaction of a command the signed writes refuse to run.
        await using var services = RetentionReadsTests.RetentionHost(database.ConnectionString, signed: true);
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IRetentionWrites>().RecordArcoExecutionAsync(
            new ArcoExecutionWrite(new ArcoCommandRun { TenantId = TestDatabase.TenantA, Measure = "Suppress", DataCategory = "Location" }, [], DateTime.UnixEpoch), Token));
    }

    [Fact]
    public async Task SEC_002_with_the_tenant_and_the_context_of_A_no_write_reaches_the_run_or_the_request_of_B_even_without_row_level_security()
    {
        // Review of #519 (thread 5041384277): the run and the request of B exist, open and answered, and each procedure is called with their ids, the
        // tenant of A and the context of A. Row-level security already hides them; with the policy off, the filter of each procedure by @TenantId still
        // does (defense in depth), so no row of A points to B and nothing of B changes.
        await using var database = await DatabaseAsync();
        await PeopleAsync(database);
        var (bAna, bBruno) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantB, bAna, bBruno);
        var (request, sha) = await RequestAsync(database, TestDatabase.TenantB, bAna, 1, "Cancellation", ("Location", "Suppress"));
        var run = Guid.CreateVersion7();
        await ExecuteAsync(database, TestDatabase.TenantB, "INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson) "
            + $"VALUES ('{run}', @tenant, '2026-12-14', '2026-12-14T09:00:00', NULL, 'Running', N'{{}}');");
        var calls = new[]
        {
            RunLog(run, "Delete", Line("Deleted")), RunSummary(run, "Delete"), ArcoLog(request, sha, "Suppress", "Location", Line("Deleted")),
            ArcoRun(request, sha, "Suppress", "Location", dryRun: false),
        };

        foreach (var rowLevelSecurity in new[] { true, false })
        {
            await PolicyAsync(database, rowLevelSecurity);
            try
            {
                foreach (var (procedure, parameters) in calls)
                {
                    (await OperationAsync(database, (connection, transaction) => CallAsync(connection, transaction, procedure, parameters)))
                        .ShouldBe(52002, $"{procedure}, row-level security {(rowLevelSecurity ? "on" : "off")}");
                }
            }
            finally
            {
                await PolicyAsync(database, on: true);
            }
        }

        const string Counts = "SELECT (SELECT COUNT(*) FROM compl.PurgeLogEntry), (SELECT COUNT(*) FROM compl.ArcoCommandRun), (SELECT COUNT(*) FROM compl.RetentionRun WHERE SummaryJson <> N'{}');";
        (await RowsAsync(database, Counts, tenant: TestDatabase.TenantB)).ShouldBe(["0|0|0"], "nothing of B changed");
        (await RowsAsync(database, Counts)).ShouldBe(["0|0|0"], "and A got nothing");
    }

    // The entry every summary case records.
    private const string Entry = """{"items":3,"held":2,"outputSha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","stores":{"Sql:time.PunchLocation":{"Deleted":3,"HeldSkipped":2}}}""";

    private static ExpirePersonalDataCommand Expire(Guid run, RetentionMeasure measure) => new(
        TestDatabase.TenantA, run, DataCategory.Location, measure, new RetentionSelection.RecordedBefore(Instant.FromUtc(2026, 6, 1, 0, 0)), DryRun: false);

    private static string Hex(params long[] ids) => Convert.ToHexStringLower(PersonalDataItems.Sha256(ids));

    // One line of the purge log with the action given.
    private static string Line(string action) => $$"""[{"store":"Sql","action":"{{action}}","subjectRef":null,"itemCount":1,"itemsSha256":"{{Digest}}"}]""";

    private static (string, (string, object?)[]) RunLog(Guid run, string measure, string lines, string category = "Location") =>
        ("retention.usp_RecordRunPurgeLog",
        [
            ("@TenantId", TestDatabase.TenantA.Value), ("@RetentionRunId", run), ("@DataCategory", category), ("@Measure", measure),
            ("@RecordedAtUtc", new DateTime(2026, 12, 14, 9, 1, 0, DateTimeKind.Utc)), ("@Entries", lines),
        ]);

    private static (string, (string, object?)[]) RunSummary(Guid run, string measure, string category = "Location", string entry = Entry, TenantId? tenant = null) =>
        ("retention.usp_RecordRunSummary",
        [("@TenantId", (tenant ?? TestDatabase.TenantA).Value), ("@RetentionRunId", run), ("@DataCategory", category), ("@Measure", measure), ("@Entry", entry)]);

    private static (string, (string, object?)[]) ArcoLog(Guid request, byte[] sha, string measure, string category, string lines, bool noTenant = false) =>
        ("retention.usp_RecordArcoPurgeLog",
        [
            ("@TenantId", noTenant ? null : TestDatabase.TenantA.Value),
            ("@ArcoRequestId", request), ("@ResolutionSha256", sha), ("@Measure", measure), ("@DataCategory", category),
            ("@RecordedAtUtc", new DateTime(2027, 7, 16, 10, 0, 2, DateTimeKind.Utc)), ("@Entries", lines),
        ]);

    private static (string, (string, object?)[]) ArcoRun(Guid request, byte[] sha, string measure, string category, bool dryRun, TenantId? tenant = null) =>
        ("retention.usp_RecordArcoCommandRun",
        [
            ("@TenantId", (tenant ?? TestDatabase.TenantA).Value), ("@Id", Guid.CreateVersion7()), ("@ArcoRequestId", request), ("@ResolutionSha256", sha),
            ("@Measure", measure), ("@DataCategory", category), ("@IsDryRun", dryRun), ("@OperatorUserId", Hr.Value),
            ("@StartedAtUtc", new DateTime(2027, 7, 16, 10, 0, 0, DateTimeKind.Utc)), ("@CompletedAtUtc", new DateTime(2027, 7, 16, 10, 0, 1, DateTimeKind.Utc)),
            ("@ItemCount", 3), ("@HeldCount", 1), ("@OutputSha256", Convert.FromHexString(Digest)),
        ]);

    // Row-level security of the database on or off (only this test database; dbo).
    internal static async Task PolicyAsync(TestDatabase database, bool on)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"ALTER SECURITY POLICY Security.TenantIsolation WITH (STATE = {(on ? "ON" : "OFF")});";
        await command.ExecuteNonQueryAsync(Token);
    }

    // The procedures given, one after the other, in one operation.
    private static Func<SqlConnection, SqlTransaction, Task> Both(params (string Procedure, (string, object?)[] Parameters)[] calls) => async (connection, transaction) =>
    {
        foreach (var (procedure, parameters) in calls)
        {
            await CallAsync(connection, transaction, procedure, parameters);
        }
    };

    /// <summary>
    /// An operation as the pipeline makes it, on a connection of its own (no pool: the impersonation ends with it): in the context of tenant A (or none), a
    /// transaction, the member of the role impersonated, the lock of the legal holds of tenant A taken by the transaction (when <paramref name="locked"/>),
    /// the calls of <paramref name="body"/>, and the commit or the rollback. Null when it succeeded, else the number of the error of SQL.
    /// </summary>
    private static async Task<int?> OperationAsync(
        TestDatabase database, Func<SqlConnection, SqlTransaction, Task> body, bool context = true, bool locked = true, bool commit = true, string user = RetentionUser)
    {
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(database.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(Token);
        if (context)
        {
            await using var set = connection.CreateCommand();
            set.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";
            set.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
            await set.ExecuteNonQueryAsync(Token);
        }

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Token);
        try
        {
            await ExecuteAsync(connection, transaction, $"EXECUTE AS USER = N'{user}';");
            if (locked)
            {
                await ExecuteAsync(connection, transaction, $"""
                    DECLARE @granted int;
                    EXEC @granted = sp_getapplock @Resource = N'compl.LegalHold/{TestDatabase.TenantA.Value:N}', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;
                    IF @granted < 0 THROW 50001, N'lock', 1;
                    """);
            }

            await body(connection, transaction);
            await ExecuteAsync(connection, transaction, "REVERT;");
            if (commit)
            {
                await transaction.CommitAsync(Token);
            }
            else
            {
                await transaction.RollbackAsync(Token);
            }

            return null;
        }
        catch (SqlException exception)
        {
            return exception.Number;
        }
    }

    private static async Task CallAsync(SqlConnection connection, SqlTransaction transaction, string procedure, (string Name, object? Value)[] parameters)
    {
        await using var command = new SqlCommand(procedure, connection, transaction) { CommandType = System.Data.CommandType.StoredProcedure };
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task ExecuteAsync(SqlConnection connection, SqlTransaction transaction, string statement)
    {
        await using var command = new SqlCommand(statement, connection, transaction);
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<Result<PersonalDataReport>> SendAsync(ServiceProvider services, ICommand<PersonalDataReport> command)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, Token);
    }

    // The audit log of the module, noting each record it is asked for before writing it, and failing the command after it when asked.
    internal sealed class ReachedAudit(IAuditTrail inner, List<string> reached, Func<bool>? failAfter = null) : IAuditTrail
    {
        public async Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken)
        {
            reached.Add(record.Action);
            var seq = await inner.RecordAsync(record, cancellationToken);
            return failAfter?.Invoke() == true ? throw new InvalidOperationException("The command fails after its audit entry.") : seq;
        }
    }

    // Platform, Organization, the identity, Compliance and Integrity, signed by the migrator; and a member of the role without login, to impersonate.
    private async Task<TestDatabase> DatabaseAsync()
    {
        var database = await TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true);
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, RetentionUser, "jornada_retention_role");
        return database;
    }

    private static async Task<(Guid Ana, Guid Bruno)> PeopleAsync(TestDatabase database)
    {
        var (ana, bruno) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        return (ana, bruno);
    }

    // An answered request of the worker, with its authorized resolution in canonical form (JCS) ordering the decisions given, and its SHA-256.
    private static Task<(Guid Request, byte[] Sha)> RequestAsync(TestDatabase database, Guid subject, int folio, string kind, params (string Category, string Measure)[] decisions) =>
        RequestAsync(database, TestDatabase.TenantA, subject, folio, kind, decisions);

    internal static async Task<(Guid Request, byte[] Sha)> RequestAsync(
        TestDatabase database, TenantId tenant, Guid subject, int folio, string kind, params (string Category, string Measure)[] decisions)
    {
        var request = Guid.CreateVersion7();
        var ordered = string.Join(',', decisions.Select(static decision => $$"""{"admissibility":"Admissible","category":"{{decision.Category}}","grounds":[],"measure":"{{decision.Measure}}"}"""));
        var json = $$"""{"controller":"Employer","decidedAt":"2027-07-15T17:00:00.000Z","decidedBy":"{{Hr}}","decisions":[{{ordered}}],"folio":"A-{{folio:D4}}","requestId":"{{request}}","right":"{{kind}}","v":1}""";
        var sha = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        await ExecuteAsync(database, tenant, $"""
            INSERT INTO compl.ArcoRequest (Id, TenantId, FolioNumber, Folio, Kind, Controller, Intake, Channel, SubjectEmployeeId, RequesterIsSubject,
                ReceivedAtUtc, ReceivedDate, Status, PreventiveAlertDate, ResponseDueDate, AnsweredAtUtc, OutcomeCode, EffectDueDate, CreatedByUserId)
            VALUES ('{request}', @tenant, {folio}, 'A-{folio:D4}', '{kind}', 'Employer', 'HumanResources', 'Email', '{subject}', 1, '2027-07-01T15:00:00', '2027-07-01',
                'Answered', '2027-07-22', '2027-07-29', '2027-07-15T17:00:00', 'Granted', '2027-08-05', '{Hr}');
            INSERT INTO compl.ArcoResolution (TenantId, ArcoRequestId, CanonicalVersion, DecidedByUserId, DecidedAtUtc, OutcomeCode, CanonicalJson, ResolutionSha256)
            VALUES (@tenant, '{request}', 1, '{Hr}', '2027-07-15T17:00:00', 'Granted', N'{json}', 0x{Convert.ToHexString(sha)});
            """);
        return (request, sha);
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

    private static Task ExecuteAsync(TestDatabase database, string statement) => ExecuteAsync(database, TestDatabase.TenantA, statement);

    private static async Task ExecuteAsync(TestDatabase database, TenantId tenant, string statement)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBeGreaterThan(0, statement);
    }

    // Each row of the tenant (A by default) as its columns joined by '|': null, lower-case hex for binary, invariant text for the rest (@run is the run
    // given).
    private static async Task<List<string>> RowsAsync(TestDatabase database, string query, Guid? run = null, TenantId? tenant = null)
    {
        await using var connection = await database.OpenAsync(tenant ?? TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@run", run ?? Guid.Empty);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => reader.IsDBNull(column) ? "null"
                : reader.GetValue(column) switch
                {
                    byte[] bytes => Convert.ToHexStringLower(bytes),
                    DateTime instant => instant.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    var value => Convert.ToString(value, CultureInfo.InvariantCulture),
                })));
        }

        return rows;
    }
}
