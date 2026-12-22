using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Jornada.Verifier;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of the weekly summary of a worker (BLK-F1-028 part 28c; D56; 08 §4.10: the record of the workday, "resúmenes semanales y objeciones",
/// "Procede"): <c>att.Timesheet</c>, <c>att.TimesheetAcknowledgement</c> and <c>att.TimesheetObjectionCase</c> of <c>TimeRecord</c> in the package
/// <c>jornada-arco-access/v1</c>, each with the records of its titular and nothing else: each version with the canonical text it showed, which hashes to the
/// hash she answered; her answers without her user; her case without who of HR took it; nothing of her colleague or of tenant B; nothing personal in a log.
/// Under a legal hold the access still delivers, and nothing of the three stores is suppressed, blocked or erased by term, nor is a hold asked.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private static readonly string[] TimesheetStores = ["Sql:att.Timesheet", "Sql:att.TimesheetAcknowledgement", "Sql:att.TimesheetObjectionCase"];

    [Fact]
    public async Task PRV_018_the_access_delivers_the_weekly_summaries_of_the_worker_with_what_each_showed_her_answers_and_her_case_and_nothing_of_another()
    {
        var org = new OrganizationWorld();
        var sheets = new TimesheetWorld(org);
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedTimesheetsAsync(database, org, sheets);
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeRecordResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), null, 20), "the 14 records of org and the 6 of the summary");
        var bytes = world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json");
        var text = Encoding.UTF8.GetString(bytes);
        var timeRecord = Category(JsonNode.Parse(bytes)!.AsObject(), "TimeRecord")["stores"]!.AsArray();

        // The three stores delivered, in ordinal order, each with the digest of the ids of its records (by id, whatever order the handler read them in).
        timeRecord.Select(static store => (string?)store!["store"]).Where(static name => TimesheetStores.Contains(name)).ShouldBe(TimesheetStores);
        TimesheetStores.Select(name => $"{name}|{(string?)Store(timeRecord, name)["status"]}|{(int?)Store(timeRecord, name)["items"]}")
            .ShouldBe(["Sql:att.Timesheet|Delivered|3", "Sql:att.TimesheetAcknowledgement|Delivered|2", "Sql:att.TimesheetObjectionCase|Delivered|1"]);
        var versions = Store(timeRecord, "Sql:att.Timesheet");
        ((string?)versions["itemsSha256"]).ShouldBe(Digest($"{sheets.AnaFirst:D}", $"{sheets.AnaSecond:D}", $"{sheets.AnaNextWeek:D}"));
        Ids(versions).ShouldBe(
            [.. new[] { sheets.AnaFirst, sheets.AnaSecond, sheets.AnaNextWeek }.Select(static id => id.ToString("D")).Order(StringComparer.Ordinal)],
            "by id, in ordinal order, as the package writes every store");
        var answers = Store(timeRecord, "Sql:att.TimesheetAcknowledgement");
        ((string?)answers["itemsSha256"]).ShouldBe(Digest($"{sheets.AnaObjection:D}", $"{sheets.AnaNoResponse:D}"));
        Ids(answers).ShouldBe([.. new[] { sheets.AnaObjection, sheets.AnaNoResponse }.Select(static id => id.ToString("D")).Order(StringComparer.Ordinal)]);
        var cases = Store(timeRecord, "Sql:att.TimesheetObjectionCase");
        ((string?)cases["itemsSha256"]).ShouldBe(Digest($"{sheets.AnaCase:D}"));

        // A version: what it showed, whole, as the canonical text she can hash again; its hash is the one she answered, and the chain heads as stored.
        var second = Record(versions, sheets.AnaSecond);
        second.Select(static field => field.Key).ShouldBe(
        [
            "chainHeads", "content", "contentSha256", "createdAt", "deliveredAt", "generatedAt", "responseDueAt", "status", "supersededById", "updatedAt",
            "version", "weekStart",
        ]);
        var shown = (string)second["content"]!;
        shown.ShouldBe(Encoding.UTF8.GetString(sheets.Shown(sheets.AnaSecond)), "the canonical text shown, whole");
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(shown))).ShouldBe((string?)second["contentSha256"], "she hashes it again");
        ((string?)second["contentSha256"]).ShouldBe((string?)Record(answers, sheets.AnaObjection)["contentSha256"], "the hash she objected to");
        ((string?)second["weekStart"], (long?)second["version"], (string?)second["status"], (string?)second["supersededById"], (string?)second["chainHeads"])
            .ShouldBe(("2026-09-14", 2L, "Objected", null, $$"""{"seq":42,"entryHash":"{{Base64Url.EncodeToString(TimesheetWorld.EntryHash(42))}}"}"""));
        (JsonNode.Parse(shown)!["employeeId"]!.GetValue<string>(), JsonNode.Parse(shown)!["version"]!.GetValue<int>()).ShouldBe((org.Ana.ToString("D"), 2));
        shown.ShouldContain(sheets.AnaPunch.ToString("D"), Case.Sensitive, "her own punch, by id");
        var first = Record(versions, sheets.AnaFirst);
        ((string?)first["status"], (string?)first["supersededById"], (long?)first["version"]).ShouldBe(("Superseded", sheets.AnaSecond.ToString("D"), 1L));

        // Her answers: the objection with its dates, its note by id and the evidence of her act; the term that ended, by the system. Never her user.
        var objection = Record(answers, sheets.AnaObjection);
        objection.Select(static field => field.Key).ShouldBe(
            ["actorKind", "contentSha256", "deviceId", "ipCommitment", "ledgerSeq", "noteId", "objectedDates", "recordedAt", "response", "timesheetId"]);
        ((string?)objection["timesheetId"], (string?)objection["response"], (string?)objection["objectedDates"], (string?)objection["noteId"], (string?)objection["actorKind"])
            .ShouldBe((sheets.AnaSecond.ToString("D"), "Objected", """["2026-09-15"]""", sheets.AnaNote.ToString("D"), "User"));
        ((string?)objection["deviceId"], (string?)objection["ipCommitment"], (long?)objection["ledgerSeq"], (string?)objection["recordedAt"])
            .ShouldBe((sheets.AnaDevice.ToString("D"), Convert.ToHexStringLower(sheets.AnaIpCommitment), 43L, "2026-09-23T15:04:05.006Z"));
        var noResponse = Record(answers, sheets.AnaNoResponse);
        ((string?)noResponse["response"], (string?)noResponse["actorKind"], (string?)noResponse["deviceId"], (long?)noResponse["ledgerSeq"])
            .ShouldBe(("NoResponse", "System", null, 44L));
        foreach (var answer in new[] { objection, noResponse })
        {
            answer.ToJsonString().ShouldNotContain(org.AnaUser.ToString("D"), Case.Insensitive, "the user of the act is not delivered: actorKind says who acted");
        }

        // Her case: the dates and status, and that someone of HR took it, never who.
        var objected = Record(cases, sheets.AnaCase);
        objected.Select(static field => field.Key).ShouldBe(
            ["assigneeWithheld", "createdAt", "objectedDates", "resolutionCode", "resolvedAt", "status", "timesheetId", "updatedAt", "weekStart"]);
        ((string?)objected["timesheetId"], (string?)objected["weekStart"], (string?)objected["objectedDates"], (string?)objected["status"], (bool?)objected["assigneeWithheld"])
            .ShouldBe((sheets.AnaSecond.ToString("D"), "2026-09-14", """["2026-09-15"]""", "InProgress", true));

        // Nothing of Bruno, of tenant B (a summary of Ana's id there), of who took her case or wrote a row.
        foreach (var other in new[]
        {
            sheets.BrunoVersion, sheets.BrunoAnswer, sheets.BrunoCase, sheets.BrunoPunch, sheets.VersionInB, sheets.AnswerInB, sheets.CaseInB, sheets.PunchInB, org.Hr,
        })
        {
            text.ShouldNotContain(other.ToString("D"), Case.Insensitive);
        }

        text.ShouldContain(sheets.AnaPunch.ToString("D"), Case.Insensitive);
        (await RowsAsync(database, "SELECT DataCategory, IsDryRun, ItemCount FROM compl.ArcoCommandRun;")).ShouldBe(["TimeRecord|False|20"]);

        // Nothing of Ana reaches a log: not her id, her versions, their content, her answers or her case.
        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[]
        {
            org.Ana.ToString("D"), org.AnaUser.ToString("D"), sheets.AnaPunch.ToString("D"), sheets.AnaSecond.ToString("D"), sheets.AnaObjection.ToString("D"),
            sheets.AnaCase.ToString("D"), "\"employeeId\"", Convert.ToHexStringLower(SHA256.HashData(sheets.Shown(sheets.AnaSecond))),
        })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_worker_without_a_weekly_summary_gets_each_of_its_stores_delivered_empty()
    {
        // Carlos, the boss Ana had, is a worker of org with no summary, answer or case: each store says so, with the digest of no item.
        var org = new OrganizationWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedTimesheetsAsync(database, org, new TimesheetWorld(org));
        var (request, sha) = await AnsweredRequestAsync(database, org.Carlos, 1, TimeRecordResolution);

        var job = await AccessExportAsync(database, request, sha);
        job.Status.ShouldBe(nameof(ExportJobStatus.Completed));
        var package = JsonNode.Parse(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"))!.AsObject();
        var written = Category(package, "TimeRecord")["stores"]!.AsArray();
        foreach (var name in TimesheetStores)
        {
            Store(written, name).ToJsonString().ShouldBe($$"""{"items":0,"itemsSha256":"{{Digest()}}","records":[],"status":"Delivered","store":"{{name}}"}""", name);
        }
    }

    [Fact]
    public async Task D28_under_a_legal_hold_the_access_still_delivers_the_summary_and_nothing_of_it_is_suppressed_blocked_or_erased_by_term_nor_a_hold_asked()
    {
        var org = new OrganizationWorld();
        var sheets = new TimesheetWorld(org);
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedTimesheetsAsync(database, org, sheets);
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{org.Ana}'")), LegalHoldQueriesTests.CategoryOf(hold, "TimeRecord"));
        var before = await TimesheetSnapshotAsync(database);

        // Each handler as the pipeline calls it, with the real filter of TimeRecord: the suppression does not apply (the law keeps the record), the block of a
        // resolution records only the resolution, the dissociation of a version and of an answer does not apply (their hash is in the chain) and that of a
        // case keeps its pseudonymous row, the block by term is of BLK-F2-001 and R-LAB never deletes. Nothing is erased, so the filter is never asked, for
        // Ana (held) or Bruno.
        foreach (var store in TimesheetStores.Select(static name => name["Sql:".Length..]))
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
                (dissociated.Result.NotApplicableGround, dissociated.Result.Outcomes.Count, dissociated.Asked)
                    .ShouldBe((store == "att.TimesheetObjectionCase" ? (PersonalDataGround?)null : PersonalDataGround.SecurityAndIntegrity, 0, 0), store);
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
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 20));

        (await TimesheetSnapshotAsync(database)).ShouldBe(before, "nothing of the summary changed, in A or in B");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);
    }

    // Every row of the three tables in each tenant, under its row-level security, with every column (the version of a row included, which any change moves).
    private static async Task<List<string>> TimesheetSnapshotAsync(TestDatabase database)
    {
        var rows = new List<string>();
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            foreach (var table in TimesheetStores.Select(static name => name["Sql:".Length..]))
            {
                var read = await RowsAsync(database, $"SELECT * FROM {table} ORDER BY Id;", tenant);
                read.Count.ShouldBeGreaterThan(0, $"{tenant} {table}: every table holds rows to keep");
                rows.AddRange(read.Select(row => $"{tenant.Value}|{table}|{row}"));
            }
        }

        return rows;
    }

    /// <summary>
    /// Over the world of <see cref="SeedOrganizationAsync"/>, in tenant A: two versions of Ana's week of 14 September 2026 (the first superseded by the
    /// second, which she objected to, with the case HR took) and one of the next week, which she did not answer (the system wrote it); a version of Bruno's
    /// with his answer and his case. In tenant B, a version of Ana's id with its answer and its case, which row-level security keeps out. Each content is the
    /// canonical UTF-8 of a document of part 28a with the punch of its worker, compressed by SQL Server as part 28d-1 will write it, and each version keeps
    /// the head of the chain of its document as an object (<c>{"seq":…,"entryHash":"…"}</c>, never an array: PA-028-8 and PA-028-14).
    /// </summary>
    private static async Task SeedTimesheetsAsync(TestDatabase database, OrganizationWorld org, TimesheetWorld sheets)
    {
        await ExecuteAsync(database, $"""
            {TimesheetInsert}
            VALUES {sheets.Version(sheets.AnaFirst, "Superseded", sheets.AnaSecond, org.Hr)},
                   {sheets.Version(sheets.AnaSecond, "Objected", null, org.Hr)},
                   {sheets.Version(sheets.AnaNextWeek, "NoResponse", null, null)},
                   {sheets.Version(sheets.BrunoVersion, "Objected", null, org.Hr)};
            {AnswerInsert}
            VALUES ('{sheets.AnaObjection}', @tenant, '{sheets.AnaSecond}', '{org.Ana}', 'Objected', {sheets.Hash(sheets.AnaSecond)}, N'["2026-09-15"]', '{sheets.AnaNote}',
                    '{sheets.AnaDevice}', 0x{Convert.ToHexString(sheets.AnaIpCommitment)}, 43, '2026-09-23T15:04:05.006', '{org.AnaUser}', 'User', NULL),
                   ('{sheets.AnaNoResponse}', @tenant, '{sheets.AnaNextWeek}', '{org.Ana}', 'NoResponse', {sheets.Hash(sheets.AnaNextWeek)}, NULL, NULL, NULL, NULL, 44,
                    '2026-10-05T06:00:00', NULL, 'System', NULL),
                   ('{sheets.BrunoAnswer}', @tenant, '{sheets.BrunoVersion}', '{org.Bruno}', 'Objected', {sheets.Hash(sheets.BrunoVersion)}, N'["2026-09-16"]', NULL,
                    NULL, NULL, 8, '2026-09-23T16:00:00', '{org.BrunoUser}', 'User', NULL);
            {CaseInsert}
            VALUES ('{sheets.AnaCase}', @tenant, '{sheets.AnaSecond}', '{org.Ana}', '2026-09-14', N'["2026-09-15"]', 'InProgress', '{org.Hr}', NULL, NULL,
                    '2026-09-23T15:04:05.006', '{org.AnaUser}', '2026-09-24T09:00:00', '{org.Hr}'),
                   ('{sheets.BrunoCase}', @tenant, '{sheets.BrunoVersion}', '{org.Bruno}', '2026-09-14', N'["2026-09-16"]', 'Open', NULL, NULL, NULL,
                    '2026-09-23T16:00:00', '{org.BrunoUser}', NULL, NULL);
            """);
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantB,
            $"{TimesheetInsert} VALUES {sheets.Version(sheets.VersionInB, "Objected", null, null)};",
            $"{AnswerInsert} VALUES ('{sheets.AnswerInB}', @tenant, '{sheets.VersionInB}', '{org.Ana}', 'Objected', {sheets.Hash(sheets.VersionInB)}, "
            + $"N'[\"2026-09-14\"]', NULL, NULL, NULL, 4, '2026-09-23T15:00:00', '{org.AnaUser}', 'User', NULL);",
            $"{CaseInsert} VALUES ('{sheets.CaseInB}', @tenant, '{sheets.VersionInB}', '{org.Ana}', '2026-09-14', N'[\"2026-09-14\"]', 'Open', NULL, NULL, NULL, "
            + $"'2026-09-23T15:00:00', NULL, NULL, NULL);");
    }

    private const string TimesheetInsert = """
        INSERT INTO att.Timesheet (Id, TenantId, EmployeeId, WeekStart, Version, ContentJson, ContentSha256, ChainHeadsJson, Status, GeneratedAtUtc, DeliveredAtUtc,
            ResponseDueAtUtc, SupersededById, CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId)
        """;

    private const string AnswerInsert = """
        INSERT INTO att.TimesheetAcknowledgement (Id, TenantId, TimesheetId, EmployeeId, Response, ContentSha256, ObjectedDatesJson, NoteId, DeviceId, IpCommitment,
            LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind, OnBehalfOfUserId)
        """;

    private const string CaseInsert = """
        INSERT INTO att.TimesheetObjectionCase (Id, TenantId, TimesheetId, EmployeeId, WeekStart, ObjectedDatesJson, Status, AssignedToUserId, ResolvedAtUtc,
            ResolutionCode, CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId)
        """;

    /// <summary>The rows of <see cref="SeedTimesheetsAsync"/>, and what each version showed.</summary>
    private sealed class TimesheetWorld(OrganizationWorld org)
    {
        public Guid AnaFirst { get; } = Guid.CreateVersion7();

        public Guid AnaSecond { get; } = Guid.CreateVersion7();

        public Guid AnaNextWeek { get; } = Guid.CreateVersion7();

        public Guid AnaObjection { get; } = Guid.CreateVersion7();

        public Guid AnaNoResponse { get; } = Guid.CreateVersion7();

        public Guid AnaCase { get; } = Guid.CreateVersion7();

        public Guid AnaNote { get; } = Guid.CreateVersion7();

        public Guid AnaDevice { get; } = Guid.CreateVersion7();

        public Guid AnaPunch { get; } = Guid.CreateVersion7();

        public byte[] AnaIpCommitment { get; } = RandomNumberGenerator.GetBytes(32);

        public Guid BrunoVersion { get; } = Guid.CreateVersion7();

        public Guid BrunoAnswer { get; } = Guid.CreateVersion7();

        public Guid BrunoCase { get; } = Guid.CreateVersion7();

        public Guid BrunoPunch { get; } = Guid.CreateVersion7();

        public Guid VersionInB { get; } = Guid.CreateVersion7();

        public Guid AnswerInB { get; } = Guid.CreateVersion7();

        public Guid CaseInB { get; } = Guid.CreateVersion7();

        public Guid PunchInB { get; } = Guid.CreateVersion7();

        /// <summary>The hash of the entry at the head of the chain, <paramref name="seq"/> in each of its 32 bytes.</summary>
        public static byte[] EntryHash(long seq) => Enumerable.Repeat((byte)seq, 32).ToArray();

        /// <summary>The canonical UTF-8 (JCS) of the document of part 28a that <paramref name="version"/> showed: its worker, week, number and punch.</summary>
        public byte[] Shown(Guid version)
        {
            var (worker, monday, number, punch, seq) = Of(version);
            var week = TimesheetWeek.Starting(monday, IsoDayOfWeek.Monday);
            var start = Instant.FromUtc(monday.Year, monday.Month, monday.Day, 15, 0);
            var workday = new TimesheetWorkday(1, "Workday", false, [new TimesheetPunch(punch, "ClockIn", start, "Valid", false)], 480, 480, 0, 0, [], []);
            var content = new TimesheetContent(
                EmployeeId.From(worker),
                week,
                week.Dates.Select(date => date == monday ? new TimesheetDay(date, [workday], []) : new TimesheetDay(date, [], [])));
            return Jcs.Canonicalize(TimesheetCanonical.Document(content, number, new ChainCut(seq, EntryHash(seq))));
        }

        /// <summary>The SHA-256 of what <paramref name="version"/> showed, as a literal of T-SQL.</summary>
        public string Hash(Guid version) => $"0x{Convert.ToHexString(SHA256.HashData(Shown(version)))}";

        /// <summary>The values of the version given, generated on the Monday after its week, delivered the Tuesday and due the next Monday.</summary>
        public string Version(Guid id, string status, Guid? supersededBy, Guid? updatedBy)
        {
            var (worker, monday, number, _, seq) = Of(id);
            var generated = monday.PlusDays(7);
            return $"('{id}', @tenant, '{worker}', '{IsoDay(monday)}', {number}, COMPRESS(0x{Convert.ToHexString(Shown(id))}), {Hash(id)}, "
                + $"N'{{\"seq\":{seq},\"entryHash\":\"{Base64Url.EncodeToString(EntryHash(seq))}\"}}', '{status}', '{IsoDay(generated)}T06:00:00', "
                + $"'{IsoDay(generated.PlusDays(1))}T06:00:00', '{IsoDay(generated.PlusDays(7))}T05:59:59.999', "
                + $"{(supersededBy is { } next ? $"'{next}'" : "NULL")}, '{IsoDay(generated)}T06:00:00', NULL, "
                + $"{(updatedBy is null ? "NULL, NULL" : $"'{IsoDay(generated.PlusDays(2))}T06:00:00', '{updatedBy}'")})";
        }

        private static string IsoDay(LocalDate day) => day.ToString("uuuu-MM-dd", CultureInfo.InvariantCulture);

        // Whose version it is, of which week, its number, the punch it shows and the seq of the head of the chain when it was generated.
        private (Guid Worker, LocalDate Monday, int Number, Guid Punch, long Seq) Of(Guid version)
        {
            var week = new LocalDate(2026, 9, 14);
            return version == AnaFirst ? (org.Ana, week, 1, AnaPunch, 41)
                : version == AnaSecond ? (org.Ana, week, 2, AnaPunch, 42)
                : version == AnaNextWeek ? (org.Ana, week.PlusDays(7), 1, AnaPunch, 43)
                : version == BrunoVersion ? (org.Bruno, week, 1, BrunoPunch, 7)
                : version == VersionInB ? (org.Ana, week, 1, PunchInB, 3)
                : throw new ArgumentOutOfRangeException(nameof(version));
        }
    }
}
