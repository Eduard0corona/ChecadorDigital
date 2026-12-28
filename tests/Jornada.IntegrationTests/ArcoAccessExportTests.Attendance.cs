using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of what derives from the record of the workday of a worker (BLK-F1-033 part 33i-1d-1; D56; 08 §4.10: the record "Procede" and the aggregates
/// of the reports "como parte del acceso"): <c>att.WorkdayRecord</c>, <c>att.MissingPunch</c> and <c>rep.DailyEmployeeFact</c> of <c>TimeRecord</c> in the
/// package <c>jornada-arco-access/v1</c>, each with the records of its titular and nothing else: not the workdays, missing punches or facts of a colleague,
/// not the facts of the worker she manages (which name her as their manager), not who wrote a missing punch, and nothing of tenant B; nothing personal in a
/// log. Under a legal hold the access still delivers, and nothing of the three stores is suppressed, blocked or erased by term, nor is a hold asked.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private const string AnaSegmentsJson =
        """{"segments":[{"start":{"punchId":"PUNCH","type":"ClockIn","at":"2026-09-16T14:00:00.000Z","status":"Valid","corrected":false,"disputed":false},"end":null,"breaks":[]}],"deductedBreaks":[],"alerts":[],"anomalies":[],"punches":["PUNCH"],"invalidated":[],"nightMinutes":0}""";

    private static readonly string[] DerivedStores = ["Sql:att.MissingPunch", "Sql:att.WorkdayRecord", "Sql:rep.DailyEmployeeFact"];

    [Fact]
    public async Task PRV_018_the_access_delivers_what_att_and_rep_derive_of_the_worker_and_nothing_of_her_colleague_the_worker_she_manages_or_tenant_B()
    {
        var org = new OrganizationWorld();
        var att = new AttendanceWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedAttendanceAsync(database, org, att);
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeRecordResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), null, 21), "the 14 records of org and the 7 of att and rep");
        var bytes = world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json");
        var text = Encoding.UTF8.GetString(bytes);
        var timeRecord = Category(JsonNode.Parse(bytes)!.AsObject(), "TimeRecord")["stores"]!.AsArray();

        // The three stores delivered, in ordinal order, each with the digest of the keys of its records: a workday by its date and its place (a double
        // shift on the 16th), a missing punch by its id, a fact by its date.
        timeRecord.Select(static store => (string?)store!["store"]).Where(static name => DerivedStores.Contains(name)).ShouldBe(DerivedStores);
        DerivedStores.Select(name => $"{name}|{(string?)Store(timeRecord, name)["status"]}|{(int?)Store(timeRecord, name)["items"]}")
            .ShouldBe(["Sql:att.MissingPunch|Delivered|2", "Sql:att.WorkdayRecord|Delivered|3", "Sql:rep.DailyEmployeeFact|Delivered|2"]);
        ((string?)Store(timeRecord, "Sql:att.WorkdayRecord")["itemsSha256"]).ShouldBe(Digest("2026-09-16/1", "2026-09-16/2", "2026-09-17/1"));
        ((string?)Store(timeRecord, "Sql:att.MissingPunch")["itemsSha256"]).ShouldBe(Digest($"{att.AnaOpen:D}", $"{att.AnaResolved:D}"));
        ((string?)Store(timeRecord, "Sql:rep.DailyEmployeeFact")["itemsSha256"]).ShouldBe(Digest("2026-09-16", "2026-09-17"));

        // A workday: every column as stored, its JSON as text with her own punch; the structure by id; never the tenant, the titular or the version.
        var workdays = Store(timeRecord, "Sql:att.WorkdayRecord");
        Ids(workdays).ShouldBe(["2026-09-16/1", "2026-09-16/2", "2026-09-17/1"]);
        var second = Fields(workdays, "2026-09-16/2");
        second.Count.ShouldBe(60);
        (second["unclassifiedBreakMinutesAsStored"], (bool?)second["isUnclassifiedBreakPendingAsStored"])
            .ShouldBe(((JsonNode?)null, false), "a row written without them (RN-026, BLK-F1-016 part 16b): the columns as stored");
        (second["unclassifiedBreakMinutesInForce"], second["isUnclassifiedBreakPendingInForce"])
            .ShouldBe(((JsonNode?)null, (JsonNode?)null), "in force by its version: unknown");
        ((string?)second["workdayDate"], (long?)second["ordinal"], (string?)second["employerId"], (string?)second["workSiteId"], (string?)second["departmentId"])
            .ShouldBe(("2026-09-16", 2L, att.Employer.ToString(), att.Site.ToString(), null));
        ((string?)second["firstClockIn"], (string?)second["lastClockOut"], (long?)second["grossMinutes"], (long?)second["effectiveMinutes"])
            .ShouldBe(("2026-09-16T22:00:00.000Z", "2026-09-17T02:00:00.000Z", 240L, 240L));
        ((string?)second["segments"], (string?)second["ruleSetVersion"], (long?)second["revision"], (string?)second["calculatedAt"])
            .ShouldBe((Segments(att.AnaPunch), "ana", 2L, "2026-09-17T06:00:00.000Z"));
        var open = Fields(workdays, "2026-09-17/1");
        ((bool?)open["isOpen"], (string?)open["lastClockOut"]).ShouldBe((true, null));

        // A missing punch: its date, type, status and escalation, never who wrote it.
        var missing = Record(Store(timeRecord, "Sql:att.MissingPunch"), att.AnaOpen);
        missing.Select(static field => field.Key).ShouldBe(["createdAt", "detectedAt", "escalatedAt", "missingType", "occurrenceId", "status", "updatedAt", "workdayDate"]);
        ((string?)missing["workdayDate"], (string?)missing["missingType"], (string?)missing["status"], (string?)missing["escalatedAt"], (string?)missing["occurrenceId"])
            .ShouldBe(("2026-09-17", "ClockOut", "Open", "2026-09-19T06:00:00.000Z", att.AnaOccurrence.ToString()));

        // A fact: her day, with her manager of the date by id only.
        var fact = Fields(Store(timeRecord, "Sql:rep.DailyEmployeeFact"), "2026-09-16");
        fact.Count.ShouldBe(47);
        ((long?)fact["workdayCount"], (long?)fact["effectiveMinutes"], (long?)fact["missingPunchOpenCount"], (string?)fact["managerEmployeeId"], (string?)fact["ruleSetVersion"])
            .ShouldBe((2L, 720L, 0L, org.Diana.ToString(), "ana"));

        // Nothing of Bruno, of Eva (whose facts name Ana as their manager), of who wrote a missing punch, or of tenant B.
        foreach (var other in new[] { att.BrunoPunch, att.BrunoMissing, att.PunchInB, att.MissingInB, org.Hr })
        {
            text.ShouldNotContain(other.ToString(), Case.Insensitive);
        }

        foreach (var marker in new[] { "bruno", "eva", "tenantb" })
        {
            text.ShouldNotContain($"\"{marker}\"", Case.Sensitive);
        }

        text.ShouldContain(att.AnaPunch.ToString(), Case.Insensitive);
        (await RowsAsync(database, "SELECT DataCategory, IsDryRun, ItemCount FROM compl.ArcoCommandRun;")).ShouldBe(["TimeRecord|False|21"]);

        // Nothing of Ana reaches a log: not her id, her punch, her missing punch nor her segments.
        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { org.Ana.ToString(), org.AnaUser.ToString(), att.AnaPunch.ToString(), att.AnaOpen.ToString(), "\"segments\"", "2026-09-16/2" })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_worker_without_anything_in_att_or_rep_gets_each_of_their_stores_delivered_empty()
    {
        // Carlos, the boss Ana had, is a worker of org with no workday, missing punch or fact: each store says so, with the digest of no item.
        var org = new OrganizationWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedAttendanceAsync(database, org, new AttendanceWorld());
        var (request, sha) = await AnsweredRequestAsync(database, org.Carlos, 1, TimeRecordResolution);

        var job = await AccessExportAsync(database, request, sha);
        job.Status.ShouldBe(nameof(ExportJobStatus.Completed));
        var package = JsonNode.Parse(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"))!.AsObject();
        var written = Category(package, "TimeRecord")["stores"]!.AsArray();
        foreach (var name in DerivedStores)
        {
            Store(written, name).ToJsonString().ShouldBe($$"""{"items":0,"itemsSha256":"{{Digest()}}","records":[],"status":"Delivered","store":"{{name}}"}""", name);
        }
    }

    [Fact]
    public async Task D28_under_a_legal_hold_the_access_still_delivers_and_nothing_of_att_or_rep_is_suppressed_blocked_or_erased_by_term_nor_a_hold_asked()
    {
        var org = new OrganizationWorld();
        var att = new AttendanceWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedAttendanceAsync(database, org, att);
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{org.Ana}'")), LegalHoldQueriesTests.CategoryOf(hold, "TimeRecord"));
        var before = await DerivedSnapshotAsync(database);

        // Each handler as the pipeline calls it, with the real filter of TimeRecord: the suppression does not apply (the law keeps the record and what derives
        // from it), the block of a resolution records only the resolution, the dissociation keeps the pseudonymous rows, the block by term is of BLK-F2-001
        // and R-LAB never deletes. Nothing is erased, so the filter is never asked, for Ana (held) or Bruno.
        foreach (var store in DerivedStores.Select(static name => name["Sql:".Length..]))
        {
            foreach (var worker in new[] { org.Ana, org.Bruno })
            {
                var subject = PersonalDataSubject.Of(EmployeeId.From(worker));
                var suppressed = await HandlerAsync(database, store, (handler, holds) => handler.SuppressAsync(Personal(subject, holds), Token));
                (suppressed.Result.Applies, suppressed.Result.NotApplicableGround, suppressed.Asked).ShouldBe((false, PersonalDataGround.LegalObligation, 0), store);
                var blocked = await HandlerAsync(database, store, (handler, holds) => handler.BlockAsync(Personal(subject, holds), Token));
                (blocked.Result.Applies, blocked.Result.Outcomes.Count, blocked.Asked).ShouldBe((true, 0, 0), store);
                var dissociated = await HandlerAsync(
                    database, store, (handler, holds) => handler.ExpireAsync(Term(RetentionMeasure.Dissociate, new RetentionSelection.OfSubjects(subject), holds), Token));
                (dissociated.Result.Applies, dissociated.Result.Outcomes.Count, dissociated.Asked).ShouldBe((true, 0, 0), store);
                foreach (var (measure, pending) in new[] { (RetentionMeasure.Block, "BLK-F2-001"), (RetentionMeasure.Delete, "never deletes") })
                {
                    (await Should.ThrowAsync<InvalidOperationException>(() => HandlerAsync(
                        database, store, (handler, holds) => handler.ExpireAsync(Term(measure, new RetentionSelection.OfSubjects(subject), holds), Token))))
                        .Message.ShouldContain(pending, Case.Sensitive, $"{store} {measure}");
                }
            }
        }

        // The access is no erasure: it delivers what the hold keeps.
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeRecordResolution);
        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 21));

        (await DerivedSnapshotAsync(database)).ShouldBe(before, "nothing of att or rep changed, in A or in B");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);
    }

    private static PersonalDataContext Personal(PersonalDataSubject subject, ILegalHoldFilter holds) => new(TestDatabase.TenantA, Guid.CreateVersion7(), subject, false, holds);

    private static RetentionContext Term(RetentionMeasure measure, RetentionSelection selection, ILegalHoldFilter holds) =>
        new(TestDatabase.TenantA, Guid.CreateVersion7(), measure, selection, false, holds);

    // The segments of a workday with one punch, as the calculation writes them (BLK-F1-016).
    private static string Segments(Guid punch) => AnaSegmentsJson.Replace("PUNCH", punch.ToString(), StringComparison.Ordinal);

    // The fields of the record of a store with the key given.
    private static JsonObject Fields(JsonObject store, string id) => store["records"]!.AsArray().Single(record => (string?)record!["id"] == id)!["fields"]!.AsObject();

    /// <summary>
    /// One call of the handler of <paramref name="store"/> as the pipeline makes it: in the tenant of A, in the transaction of the unit of work of its scope,
    /// with the real filter of the legal holds of its category (<c>TimeRecord</c> unless given); what it answered and how many times it asked.
    /// </summary>
    private static async Task<(PersonalDataResult Result, int Asked)> HandlerAsync(
        TestDatabase database, string store, Func<IPersonalDataHandler, ILegalHoldFilter, Task<PersonalDataResult>> call, DataCategory category = DataCategory.TimeRecord)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IPersonalDataHandler>().Single(handler => handler.Category == category && handler.Store.Name == store);
        var filter = new LegalHoldFilter(scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>(), TestDatabase.TenantA, category, NullLogger.Instance);
        var result = await scope.ServiceProvider.GetRequiredService<Jornada.Application.IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(
            async _ => await call(handler, filter),
            Token);
        return (result.Value, filter.Asked);
    }

    // The access of the request, generated end to end as the worker runs it.
    private static async Task<Jornada.Modules.Reporting.Persistence.ExportJob> AccessExportAsync(TestDatabase database, Guid request, byte[] sha)
    {
        var exportId = (await RequestAsync(database, request, sha, UserId.From(Guid.CreateVersion7()))).Value.ExportId;
        await DispatchAsync(database);
        await GenerateAsync(database, exportId);
        await DispatchAsync(database);
        return await ExportAsync(database, exportId);
    }

    // Every row of the three tables in each tenant, under its row-level security, with every column (the version of a row included, which any change moves).
    private static async Task<List<string>> DerivedSnapshotAsync(TestDatabase database)
    {
        var rows = new List<string>();
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            foreach (var (table, order) in new[] { ("att.WorkdayRecord", "EmployeeId, WorkdayDate, Ordinal"), ("att.MissingPunch", "Id"), ("rep.DailyEmployeeFact", "EmployeeId, WorkdayDate") })
            {
                var read = await RowsAsync(database, $"SELECT * FROM {table} ORDER BY {order};", tenant);
                read.Count.ShouldBeGreaterThan(0, $"{tenant} {table}: every table holds rows to keep");
                rows.AddRange(read.Select(row => $"{tenant.Value}|{table}|{row}"));
            }
        }

        return rows;
    }

    /// <summary>
    /// Over the world of <see cref="SeedOrganizationAsync"/>, in tenant A: Ana's three workdays (two on the 16th, a double shift, and an open one on the
    /// 17th), her two missing punches (one resolved, one open and escalated, written by HR) and her two facts (with Diana as her manager); a workday, a
    /// missing punch and a fact of Bruno, and a fact of Eva that names Ana as her manager. In tenant B, a row of each table for Ana's id, which row-level
    /// security keeps out. The rule set of each row says whose it is (<c>ana</c>, <c>bruno</c>, <c>eva</c>, <c>tenantb</c>).
    /// </summary>
    private static async Task SeedAttendanceAsync(TestDatabase database, OrganizationWorld org, AttendanceWorld att)
    {
        await ExecuteAsync(database, $"""
            {WorkdayInsert}
            VALUES {Workday(att, org.Ana, "2026-09-16", 1, "14:00", "2026-09-16T22:00:00", 480, att.AnaPunch, "ana")},
                   {Workday(att, org.Ana, "2026-09-16", 2, "22:00", "2026-09-17T02:00:00", 240, att.AnaPunch, "ana")},
                   {Workday(att, org.Ana, "2026-09-17", 1, "14:00", null, 0, att.AnaPunch, "ana")},
                   {Workday(att, org.Bruno, "2026-09-16", 1, "14:00", "2026-09-16T22:00:00", 480, att.BrunoPunch, "bruno")};
            INSERT INTO att.MissingPunch (Id, TenantId, EmployeeId, WorkdayDate, MissingType, DetectedAtUtc, Status, EscalatedAtUtc, OccurrenceId, CreatedAtUtc,
                CreatedByUserId, UpdatedAtUtc, UpdatedByUserId)
            VALUES ('{att.AnaResolved}', @tenant, '{org.Ana}', '2026-09-16', 'ClockOut', '2026-09-17T04:00:00', 'ResolvedByPunch', NULL, '{Guid.CreateVersion7()}',
                    '2026-09-17T04:00:00', NULL, '2026-09-17T05:00:00', NULL),
                   ('{att.AnaOpen}', @tenant, '{org.Ana}', '2026-09-17', 'ClockOut', '2026-09-18T04:00:00', 'Open', '2026-09-19T06:00:00', '{att.AnaOccurrence}',
                    '2026-09-18T04:00:00', '{org.Hr}', '2026-09-19T06:00:00', '{org.Hr}'),
                   ('{att.BrunoMissing}', @tenant, '{org.Bruno}', '2026-09-16', 'ClockIn', '2026-09-17T04:00:00', 'Open', NULL, NULL, '2026-09-17T04:00:00', NULL, NULL, NULL);
            {FactInsert}
            VALUES {Fact(att, org.Ana, "2026-09-16", 2, 720, org.Diana, "ana")},
                   {Fact(att, org.Ana, "2026-09-17", 1, 0, org.Diana, "ana")},
                   {Fact(att, org.Bruno, "2026-09-16", 1, 480, org.Diana, "bruno")},
                   {Fact(att, org.Eva, "2026-09-16", 1, 480, org.Ana, "eva")};
            """);
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantB,
            $"{WorkdayInsert} VALUES {Workday(att, org.Ana, "2026-09-16", 1, "14:00", "2026-09-16T22:00:00", 480, att.PunchInB, "tenantb")};",
            "INSERT INTO att.MissingPunch (Id, TenantId, EmployeeId, WorkdayDate, MissingType, DetectedAtUtc, Status) "
            + $"VALUES ('{att.MissingInB}', @tenant, '{org.Ana}', '2026-09-16', 'ClockIn', '2026-09-17T04:00:00', 'Open');",
            $"{FactInsert} VALUES {Fact(att, org.Ana, "2026-09-16", 1, 480, null, "tenantb")};");
    }

    private const string WorkdayInsert = """
        INSERT INTO att.WorkdayRecord (TenantId, EmployeeId, WorkdayDate, Ordinal, EmployerId, WorkSiteId, ReferenceTimeZone, WorkMode, DayKind, IsHoliday,
            IsDesignatedToWork, WorkdayType, ActualWorkdayType, FirstClockInUtc, LastClockOutUtc, ScheduledMinutes, GrossMinutes, ComputableBreakMinutes,
            NonComputableBreakMinutes, EarlyArrivalExcludedMinutes, EffectiveMinutes, ProvisionalMinutes, DisputedMinutes, IsSundayWork, IsOpen, IsIncomplete,
            IsProvisional, IsCorrected, IsDisputed, IsPostClose, HasNoAgreement, IsExempt, SegmentsJson, CalendarSplitJson, PolicyVersionsJson,
            CalculationVersion, RuleSetVersion, Revision, LastRecalcReason, CalculatedAtUtc)
        """;

    private const string FactInsert = """
        INSERT INTO rep.DailyEmployeeFact (TenantId, EmployeeId, WorkdayDate, FactVersion, CalculationVersion, RuleSetVersion, UpdatedAtUtc, EmployerId, WorkSiteId,
            ManagerEmployeeId, DayKind, IsHoliday, DesignatedToWork, WorkdayType, ActualWorkdayType, ReferenceTimeZone, EffectiveWorkMode, ScheduledMinutes,
            GrossMinutes, ComputableBreakMinutes, NonComputableBreakMinutes, EarlyArrivalExcludedMinutes, EffectiveMinutes, ProvisionalMinutes, DisputedMinutes,
            IsOpen, IsIncomplete, IsProvisional, IsCorrected, IsDisputed, IsPostClose, WorkdayCount, MissingPunchOpenCount)
        """;

    // A workday of the worker from the UTC hour given on its date, closed at the instant given (open without one), with its minutes and one punch.
    private static string Workday(AttendanceWorld att, Guid worker, string date, int ordinal, string from, string? closedAt, int minutes, Guid punch, string ruleSet) =>
        $"(@tenant, '{worker}', '{date}', {ordinal}, '{att.Employer}', '{att.Site}', 'America/Merida', 'OnSite', 'Workday', 0, 0, 'Day', 'Day', '{date}T{from}:00', "
        + $"{(closedAt is null ? "NULL" : $"'{closedAt}'")}, 480, {minutes}, 0, 0, 0, {minutes}, 0, 0, 0, {(closedAt is null ? 1 : 0)}, 0, 0, 0, 0, 0, 0, 0, "
        + $"N'{Segments(punch)}', N'[]', N'{{}}', 3, '{ruleSet}', 2, 'PunchRecorded', '2026-09-17T06:00:00')";

    // The fact of the worker on the date, with its workdays and minutes, its manager and the rule set that says whose it is.
    private static string Fact(AttendanceWorld att, Guid worker, string date, int workdays, int minutes, Guid? manager, string ruleSet) =>
        $"(@tenant, '{worker}', '{date}', 1, 3, '{ruleSet}', '2026-09-17T06:00:00', '{att.Employer}', '{att.Site}', {(manager is { } boss ? $"'{boss}'" : "NULL")}, "
        + $"'Workday', 0, 0, 'Day', 'Day', 'America/Merida', 'OnSite', 480, {minutes}, 0, 0, 0, {minutes}, 0, 0, {(minutes == 0 ? 1 : 0)}, 0, 0, 0, 0, 0, {workdays}, 0)";

    /// <summary>The rows of <see cref="SeedAttendanceAsync"/>.</summary>
    private sealed class AttendanceWorld
    {
        public Guid Employer { get; } = Guid.CreateVersion7();

        public Guid Site { get; } = Guid.CreateVersion7();

        public Guid AnaPunch { get; } = Guid.CreateVersion7();

        public Guid AnaResolved { get; } = Guid.CreateVersion7();

        public Guid AnaOpen { get; } = Guid.CreateVersion7();

        public Guid AnaOccurrence { get; } = Guid.CreateVersion7();

        public Guid BrunoPunch { get; } = Guid.CreateVersion7();

        public Guid BrunoMissing { get; } = Guid.CreateVersion7();

        public Guid PunchInB { get; } = Guid.CreateVersion7();

        public Guid MissingInB { get; } = Guid.CreateVersion7();
    }
}
