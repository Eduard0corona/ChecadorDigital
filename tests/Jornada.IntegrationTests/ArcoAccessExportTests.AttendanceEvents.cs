using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of the events of the cases of objection of a worker and of their notes (BLK-F1-028 part 28f-1b-1; D56, PA-028-19; 08 §4.10: the record of
/// the workday, "resúmenes semanales y objeciones", "Procede"): <c>att.AttendanceEvent</c> and <c>att.AttendanceNote</c> of <c>TimeRecord</c> in the package
/// <c>jornada-arco-access/v1</c>, each with the records of its titular and nothing else: her case taken and closed as <c>NoChangeNeeded</c> without who of
/// HR did it; the explanation addressed to her with its commitment, never its salt nor who wrote it; nothing of her colleague or of tenant B; nothing
/// personal in a log. Under a legal hold the access still delivers, and nothing of the two stores is suppressed, blocked or erased by term, nor is a hold
/// asked: the text of a note waits for the privileged path (part 33g-1) and fails closed.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private static readonly string[] AttendanceEventStores = ["Sql:att.AttendanceEvent", "Sql:att.AttendanceNote"];

    private const string Explanation = "Los marcajes del martes coinciden con el registro.";

    [Fact]
    public async Task PRV_018_the_access_delivers_the_transitions_of_the_cases_of_the_worker_and_the_explanation_addressed_to_her_and_nothing_of_another()
    {
        var org = new OrganizationWorld();
        var sheets = new TimesheetWorld(org);
        var events = new CaseEventWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedTimesheetsAsync(database, org, sheets);
        await SeedCaseEventsAsync(database, org, sheets, events);
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeRecordResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), null, 23), "the 20 records of org and the summary, and 3 of her case");
        var text = Encoding.UTF8.GetString(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"));
        var timeRecord = Category(JsonNode.Parse(text)!.AsObject(), "TimeRecord")["stores"]!.AsArray();

        AttendanceEventStores.Select(name => $"{name}|{(string?)Store(timeRecord, name)["status"]}|{(int?)Store(timeRecord, name)["items"]}")
            .ShouldBe(["Sql:att.AttendanceEvent|Delivered|2", "Sql:att.AttendanceNote|Delivered|1"]);
        var transitions = Store(timeRecord, "Sql:att.AttendanceEvent");
        ((string?)transitions["itemsSha256"]).ShouldBe(Digest($"{events.AnaAssigned:D}", $"{events.AnaClosed:D}"));
        var notes = Store(timeRecord, "Sql:att.AttendanceNote");
        ((string?)notes["itemsSha256"]).ShouldBe(Digest($"{events.AnaNote:D}"));

        // Her case taken and closed: each transition with its statuses, the close with its note by id, and that someone of HR acted, never who.
        var assigned = Record(transitions, events.AnaAssigned);
        assigned.Select(static field => field.Key).ShouldBe(
            ["actorKind", "actorWithheld", "eventType", "fromStatus", "noteId", "recordedAt", "subjectId", "subjectType", "toStatus"]);
        ((string?)assigned["subjectType"], (string?)assigned["subjectId"], (string?)assigned["eventType"], (string?)assigned["fromStatus"], (string?)assigned["toStatus"])
            .ShouldBe(("TimesheetObjectionCase", sheets.AnaCase.ToString("D"), "Assigned", "Open", "InProgress"));
        ((string?)assigned["noteId"], (string?)assigned["actorKind"], (bool?)assigned["actorWithheld"], (string?)assigned["recordedAt"])
            .ShouldBe((null, "User", true, "2026-09-24T09:00:00.000Z"));
        var closed = Record(transitions, events.AnaClosed);
        ((string?)closed["eventType"], (string?)closed["fromStatus"], (string?)closed["toStatus"], (string?)closed["noteId"])
            .ShouldBe(("NoChangeNeeded", "InProgress", "Resolved", events.AnaNote.ToString("D")));

        // The explanation: its text, addressed to her, and its commitment; never its salt nor who wrote it.
        var note = Record(notes, events.AnaNote);
        note.Select(static field => field.Key).ShouldBe(["commitment", "createdAt", "kind", "retainUntil", "subjectId", "suppressedAt", "text", "textWithheld"]);
        ((string?)note["kind"], (string?)note["subjectId"], (string?)note["text"], (bool?)note["textWithheld"], (string?)note["commitment"])
            .ShouldBe(("CaseResolution", sheets.AnaCase.ToString("D"), Explanation, false, Convert.ToHexStringLower(events.Commitment)));
        text.ShouldNotContain(Convert.ToHexStringLower(events.Salt), Case.Insensitive, "the salt is the secret of the commitment");

        // Nothing of Bruno, of tenant B (an event and a note of Ana's id there), nor of who of HR acted and wrote.
        foreach (var other in new[] { events.BrunoAssigned, events.EventInB, events.NoteInB, org.Hr })
        {
            text.ShouldNotContain(other.ToString("D"), Case.Insensitive);
        }

        text.ShouldNotContain("Otra explicación", Case.Insensitive, "the note of tenant B");
        (await RowsAsync(database, "SELECT DataCategory, IsDryRun, ItemCount FROM compl.ArcoCommandRun;")).ShouldBe(["TimeRecord|False|23"]);

        // Nothing of Ana reaches a log: not her id, her case, its events or the explanation.
        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[]
        {
            org.Ana.ToString("D"), sheets.AnaCase.ToString("D"), events.AnaAssigned.ToString("D"), events.AnaClosed.ToString("D"), events.AnaNote.ToString("D"),
            Explanation,
        })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task D28_under_a_legal_hold_the_access_still_delivers_the_transitions_and_nothing_of_them_is_suppressed_blocked_or_erased_by_term_nor_a_hold_asked()
    {
        var org = new OrganizationWorld();
        var sheets = new TimesheetWorld(org);
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedTimesheetsAsync(database, org, sheets);
        await SeedCaseEventsAsync(database, org, sheets, new CaseEventWorld());
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{org.Ana}'")), LegalHoldQueriesTests.CategoryOf(hold, "TimeRecord"));
        var before = await CaseEventSnapshotAsync(database);

        // Each handler as the pipeline calls it, with the real filter of TimeRecord: the suppression does not apply (the law keeps the record, and the note is
        // part of the act it explains), the block of a resolution records only the resolution, the dissociation keeps the pseudonymous event and fails closed
        // for the text of a note until the privileged path (part 33g-1, which asks IsHeld() first, D28), the block by term is of BLK-F2-001 and R-LAB never
        // deletes. Nothing is erased, so the filter is never asked, for Ana (held) or Bruno.
        foreach (var store in AttendanceEventStores.Select(static name => name["Sql:".Length..]))
        {
            foreach (var worker in new[] { org.Ana, org.Bruno })
            {
                var subject = PersonalDataSubject.Of(EmployeeId.From(worker));
                var suppressed = await HandlerAsync(database, store, (handler, holds) => handler.SuppressAsync(Personal(subject, holds), Token));
                (suppressed.Result.Applies, suppressed.Result.NotApplicableGround, suppressed.Asked).ShouldBe((false, PersonalDataGround.LegalObligation, 0), store);
                var blocked = await HandlerAsync(database, store, (handler, holds) => handler.BlockAsync(Personal(subject, holds), Token));
                (blocked.Result.Applies, blocked.Result.Outcomes.Count, blocked.Asked).ShouldBe((true, 0, 0), store);
                Task<(PersonalDataResult Result, int Asked)> Expire(RetentionMeasure measure) => HandlerAsync(
                    database, store, (handler, holds) => handler.ExpireAsync(Term(measure, new RetentionSelection.OfSubjects(subject), holds), Token));
                if (store == "att.AttendanceNote")
                {
                    (await Should.ThrowAsync<InvalidOperationException>(() => Expire(RetentionMeasure.Dissociate))).Message.ShouldContain("33g-1", Case.Sensitive);
                }
                else
                {
                    var dissociated = await Expire(RetentionMeasure.Dissociate);
                    (dissociated.Result.Applies, dissociated.Result.Outcomes.Count, dissociated.Asked).ShouldBe((true, 0, 0), store);
                }

                foreach (var (measure, pending) in new[] { (RetentionMeasure.Block, "BLK-F2-001"), (RetentionMeasure.Delete, "never deletes") })
                {
                    (await Should.ThrowAsync<InvalidOperationException>(() => Expire(measure))).Message.ShouldContain(pending, Case.Sensitive, $"{store} {measure}");
                }
            }
        }

        // The access is no erasure: it delivers what the hold keeps.
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeRecordResolution);
        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 23));

        (await CaseEventSnapshotAsync(database)).ShouldBe(before, "nothing of the events nor of the notes changed, in A or in B");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);
    }

    // Every row of the two tables in each tenant, under its row-level security, with every column.
    private static async Task<List<string>> CaseEventSnapshotAsync(TestDatabase database)
    {
        var rows = new List<string>();
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            foreach (var table in AttendanceEventStores.Select(static name => name["Sql:".Length..]))
            {
                var read = await RowsAsync(database, $"SELECT * FROM {table} ORDER BY Id;", tenant);
                read.Count.ShouldBeGreaterThan(0, $"{tenant} {table}: every table holds rows to keep");
                rows.AddRange(read.Select(row => $"{tenant.Value}|{table}|{row}"));
            }
        }

        return rows;
    }

    /// <summary>
    /// Over the world of <see cref="SeedTimesheetsAsync"/>: in tenant A, HR takes Ana's case on 24 September 2026 and closes it on the 25th as
    /// <c>NoChangeNeeded</c> with its explanation, and takes Bruno's case. In tenant B, HR takes the case of Ana's id there and writes a note about it, which
    /// row-level security keeps out. The cases themselves stay as seeded: nothing ties an event to the row of its subject (SUPUESTO of the note, §9).
    /// </summary>
    private static async Task SeedCaseEventsAsync(TestDatabase database, OrganizationWorld org, TimesheetWorld sheets, CaseEventWorld events)
    {
        await ExecuteAsync(database, $"""
            {CaseNoteInsert}
            VALUES ('{events.AnaNote}', @tenant, '{org.Ana}', 'CaseResolution', '{sheets.AnaCase}', N'{Explanation}', 0x{Convert.ToHexString(events.Salt)},
                    0x{Convert.ToHexString(events.Commitment)}, '{org.Hr}', '2026-09-25T10:00:00', NULL, NULL);
            {CaseEventInsert}
            VALUES ('{events.AnaAssigned}', @tenant, 'TimesheetObjectionCase', '{sheets.AnaCase}', '{org.Ana}', 'Assigned', 'Open', 'InProgress', NULL,
                    '2026-09-24T09:00:00', '{org.Hr}', 'User', NULL),
                   ('{events.AnaClosed}', @tenant, 'TimesheetObjectionCase', '{sheets.AnaCase}', '{org.Ana}', 'NoChangeNeeded', 'InProgress', 'Resolved',
                    '{events.AnaNote}', '2026-09-25T10:00:00', '{org.Hr}', 'User', NULL),
                   ('{events.BrunoAssigned}', @tenant, 'TimesheetObjectionCase', '{sheets.BrunoCase}', '{org.Bruno}', 'Assigned', 'Open', 'InProgress', NULL,
                    '2026-09-24T09:30:00', '{org.Hr}', 'User', NULL);
            """);
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantB,
            $"{CaseNoteInsert} VALUES ('{events.NoteInB}', @tenant, '{org.Ana}', 'CaseResolution', '{sheets.CaseInB}', N'Otra explicación', CRYPT_GEN_RANDOM(32), "
            + "CRYPT_GEN_RANDOM(32), NEWID(), '2026-09-25T10:00:00', NULL, NULL);",
            $"{CaseEventInsert} VALUES ('{events.EventInB}', @tenant, 'TimesheetObjectionCase', '{sheets.CaseInB}', '{org.Ana}', 'Assigned', 'Open', 'InProgress', NULL, "
            + "'2026-09-24T09:00:00', NEWID(), 'User', NULL);");
    }

    private const string CaseNoteInsert = """
        INSERT INTO att.AttendanceNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc, RetainUntilUtc,
            SuppressedAtUtc)
        """;

    private const string CaseEventInsert = """
        INSERT INTO att.AttendanceEvent (Id, TenantId, SubjectType, SubjectId, EmployeeId, EventType, FromStatus, ToStatus, NoteId, RecordedAtUtc, ActorUserId,
            ActorKind, OnBehalfOfUserId)
        """;

    /// <summary>The rows of <see cref="SeedCaseEventsAsync"/>.</summary>
    private sealed class CaseEventWorld
    {
        public Guid AnaAssigned { get; } = Guid.CreateVersion7();

        public Guid AnaClosed { get; } = Guid.CreateVersion7();

        public Guid AnaNote { get; } = Guid.CreateVersion7();

        public Guid BrunoAssigned { get; } = Guid.CreateVersion7();

        public Guid EventInB { get; } = Guid.CreateVersion7();

        public Guid NoteInB { get; } = Guid.CreateVersion7();

        public byte[] Salt { get; } = Enumerable.Repeat((byte)0x5a, 32).ToArray();

        public byte[] Commitment { get; } = Enumerable.Repeat((byte)0xc3, 32).ToArray();
    }
}
