using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of the operations and the links of the cases of objection of a worker (BLK-F1-028 part 28f-2a-2; D56; PA-028-47): <c>att.TimesheetObjectionCaseOperation</c>
/// and <c>att.TimesheetObjectionCaseLink</c> of <c>TimeRecord</c> in the package <c>jornada-arco-access/v1</c>, each with the records of its titular and
/// nothing else, and the reason of each operation with its text in <c>att.AttendanceNote</c>, also of a rejected operation; never the stored proposal, the hashes of the
/// idempotency, who of HR asked or linked, anything of her colleague or of tenant B, nor anything personal in a log.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private static readonly string[] OperationStores = ["Sql:att.TimesheetObjectionCaseOperation", "Sql:att.TimesheetObjectionCaseLink", "Sql:att.AttendanceNote"];

    private const string RejectedReason = "La entrada del martes fue a las 9:00.";

    private const string ConfirmedReason = "La salida del martes fue a las 18:00.";

    private const string RejectedRequest = """{"type":"ChangeTime","reasonCode":"WrongTime","sentinel":"SENTINEL-28f2a2"}""";

    private const string ConfirmedRequest = """{"type":"Invalidate","reasonCode":"WrongPunch"}""";

    private const string EmptyRequest = "{}";

    [Fact]
    public async Task PA_028_47_the_access_delivers_the_operations_and_links_of_the_cases_of_the_worker_with_the_text_of_each_reason_and_nothing_of_another()
    {
        var org = new OrganizationWorld();
        var sheets = new TimesheetWorld(org);
        var ops = new CaseOperationWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedTimesheetsAsync(database, org, sheets);
        await SeedCaseOperationsAsync(database, org, sheets, ops);
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeRecordResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), null, 25), "the 20 records of org and the summary, two operations, a link, two reasons");
        var text = Encoding.UTF8.GetString(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"));
        var timeRecord = Category(JsonNode.Parse(text)!.AsObject(), "TimeRecord")["stores"]!.AsArray();

        OperationStores.Select(name => $"{name}|{(string?)Store(timeRecord, name)["status"]}|{(int?)Store(timeRecord, name)["items"]}").ShouldBe(
            ["Sql:att.TimesheetObjectionCaseOperation|Delivered|2", "Sql:att.TimesheetObjectionCaseLink|Delivered|1", "Sql:att.AttendanceNote|Delivered|2"]);
        var operations = Store(timeRecord, "Sql:att.TimesheetObjectionCaseOperation");
        ((string?)operations["itemsSha256"]).ShouldBe(Digest($"{ops.AnaRejected:D}", $"{ops.AnaConfirmed:D}"));
        var links = Store(timeRecord, "Sql:att.TimesheetObjectionCaseLink");
        ((string?)links["itemsSha256"]).ShouldBe(Digest($"{ops.AnaOrigin:D}"));
        var notes = Store(timeRecord, "Sql:att.AttendanceNote");
        ((string?)notes["itemsSha256"]).ShouldBe(Digest($"{ops.AnaRejectedNote:D}", $"{ops.AnaConfirmedNote:D}"));

        // The rejected operation: its reason by id, its status and the code of the port; never its stored proposal nor the hashes of its key and body.
        var rejected = Record(operations, ops.AnaRejected);
        rejected.Select(static field => field.Key).ShouldBe(
            ["caseId", "completedAt", "correctionId", "createdAt", "outcomeCode", "reasonNoteId", "status", "updatedAt", "workdayDate"]);
        ((string?)rejected["caseId"], (string?)rejected["reasonNoteId"], (string?)rejected["status"], (string?)rejected["outcomeCode"], (string?)rejected["correctionId"])
            .ShouldBe((sheets.AnaCase.ToString("D"), ops.AnaRejectedNote.ToString("D"), "Rejected", "CorrectionAlreadyOpen", null));
        ((string?)rejected["workdayDate"], (string?)rejected["completedAt"]).ShouldBe(("2026-09-15", "2026-09-24T10:00:01.000Z"));
        foreach (var stored in new[] { "SENTINEL-28f2a2", "WrongTime", "WrongPunch" })
        {
            text.ShouldNotContain(stored, Case.Sensitive, "review 8200161085: the stored proposal is not delivered, only its semantic projection");
        }

        ((string?)Record(operations, ops.AnaConfirmed)["correctionId"]).ShouldBe(ops.Correction.ToString("D"));
        text.ShouldNotContain(new string('a', 64), Case.Insensitive, "the hash of the key of idempotency");
        text.ShouldNotContain(new string('b', 64), Case.Insensitive, "the hash of the body");

        // The origin of the confirmed correction, by the system in a reconciliation.
        var origin = Record(links, ops.AnaOrigin);
        ((string?)origin["caseId"], (string?)origin["linkKind"], (string?)origin["role"], (string?)origin["correctionId"], (string?)origin["operationId"])
            .ShouldBe((sheets.AnaCase.ToString("D"), "Correction", "Origin", ops.Correction.ToString("D"), ops.AnaConfirmed.ToString("D")));
        ((string?)origin["workdayDate"], (string?)origin["actorKind"], (string?)origin["recordedAt"]).ShouldBe(("2026-09-15", "System", "2026-09-24T10:05:00.000Z"));

        // PA-028-47: the text of each reason, also of the rejected operation; the status alone never withholds it.
        foreach (var (note, reason) in new[] { (ops.AnaRejectedNote, RejectedReason), (ops.AnaConfirmedNote, ConfirmedReason) })
        {
            var delivered = Record(notes, note);
            ((string?)delivered["kind"], (string?)delivered["text"], (bool?)delivered["textWithheld"]).ShouldBe(("OperationReason", reason, false));
        }

        // Nothing of Bruno, of tenant B (an operation of Ana's id there), nor of who of HR asked.
        foreach (var other in new[] { ops.BrunoOperation, ops.BrunoNote, ops.OperationInB, ops.NoteInB, org.Hr })
        {
            text.ShouldNotContain(other.ToString("D"), Case.Insensitive);
        }

        text.ShouldNotContain("Otro motivo", Case.Insensitive, "the reasons of Bruno and of tenant B");
        (await RowsAsync(database, "SELECT DataCategory, IsDryRun, ItemCount FROM compl.ArcoCommandRun;")).ShouldBe(["TimeRecord|False|25"]);

        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { ops.AnaRejected.ToString("D"), ops.AnaOrigin.ToString("D"), ops.AnaRejectedNote.ToString("D"), RejectedReason, ConfirmedReason })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    /// <summary>
    /// Over the world of <see cref="SeedTimesheetsAsync"/>: in tenant A, HR asks two corrections in Ana's case, each with its reason; the port rejects the
    /// first and confirms the second, whose origin the system records in a reconciliation; HR asks one in Bruno's case. In tenant B, an operation in the case
    /// of Ana's id there, which row-level security keeps out.
    /// </summary>
    private static async Task SeedCaseOperationsAsync(TestDatabase database, OrganizationWorld org, TimesheetWorld sheets, CaseOperationWorld ops)
    {
        await ExecuteAsync(database, $"""
            {CaseNoteInsert}
            VALUES ('{ops.AnaRejectedNote}', @tenant, '{org.Ana}', 'OperationReason', '{ops.AnaRejected}', N'{RejectedReason}', CRYPT_GEN_RANDOM(32),
                    CRYPT_GEN_RANDOM(32), '{org.Hr}', '2026-09-24T10:00:00', NULL, NULL),
                   ('{ops.AnaConfirmedNote}', @tenant, '{org.Ana}', 'OperationReason', '{ops.AnaConfirmed}', N'{ConfirmedReason}', CRYPT_GEN_RANDOM(32),
                    CRYPT_GEN_RANDOM(32), '{org.Hr}', '2026-09-24T10:01:00', NULL, NULL),
                   ('{ops.BrunoNote}', @tenant, '{org.Bruno}', 'OperationReason', '{ops.BrunoOperation}', N'Otro motivo', CRYPT_GEN_RANDOM(32),
                    CRYPT_GEN_RANDOM(32), '{org.Hr}', '2026-09-24T10:02:00', NULL, NULL);
            {OperationInsert}
            VALUES ('{ops.AnaRejected}', @tenant, '{sheets.AnaCase}', '{org.Ana}', 0x{new string('a', 64)}, 0x{new string('b', 64)},
                    N'{RejectedRequest}', '{ops.AnaRejectedNote}', '2026-09-15', 'Rejected', NULL, 'CorrectionAlreadyOpen',
                    '2026-09-24T10:00:01', '2026-09-24T10:00:00', '{org.Hr}'),
                   ('{ops.AnaConfirmed}', @tenant, '{sheets.AnaCase}', '{org.Ana}', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32),
                    N'{ConfirmedRequest}', '{ops.AnaConfirmedNote}', '2026-09-15', 'Confirmed', '{ops.Correction}', NULL,
                    '2026-09-24T10:05:00', '2026-09-24T10:01:00', '{org.Hr}'),
                   ('{ops.BrunoOperation}', @tenant, '{sheets.BrunoCase}', '{org.Bruno}', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), N'{EmptyRequest}', '{ops.BrunoNote}',
                    '2026-09-16', 'Pending', NULL, NULL, NULL, '2026-09-24T10:02:00', '{org.Hr}');
            INSERT INTO att.TimesheetObjectionCaseLink (Id, TenantId, CaseId, EmployeeId, LinkKind, CorrectionId, Role, WorkdayDate, OperationId, RecordedAtUtc,
                ActorUserId, ActorKind)
            VALUES ('{ops.AnaOrigin}', @tenant, '{sheets.AnaCase}', '{org.Ana}', 'Correction', '{ops.Correction}', 'Origin', '2026-09-15', '{ops.AnaConfirmed}',
                    '2026-09-24T10:05:00', NULL, 'System');
            """);
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantB,
            $"{CaseNoteInsert} VALUES ('{ops.NoteInB}', @tenant, '{org.Ana}', 'OperationReason', '{ops.OperationInB}', N'Otro motivo', CRYPT_GEN_RANDOM(32), "
            + "CRYPT_GEN_RANDOM(32), NEWID(), '2026-09-24T10:00:00', NULL, NULL);",
            $"{OperationInsert} VALUES ('{ops.OperationInB}', @tenant, '{sheets.CaseInB}', '{org.Ana}', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), N'{{}}', "
            + $"'{ops.NoteInB}', '2026-09-14', 'Pending', NULL, NULL, NULL, '2026-09-24T10:00:00', NULL);");
    }

    private const string OperationInsert = """
        INSERT INTO att.TimesheetObjectionCaseOperation (Id, TenantId, CaseId, EmployeeId, IdempotencyKeySha256, RequestSha256, RequestJson, ReasonNoteId,
            WorkdayDate, Status, CorrectionId, OutcomeCode, CompletedAtUtc, CreatedAtUtc, CreatedByUserId)
        """;

    /// <summary>The rows of <see cref="SeedCaseOperationsAsync"/>.</summary>
    private sealed class CaseOperationWorld
    {
        public Guid AnaRejected { get; } = Guid.CreateVersion7();

        public Guid AnaRejectedNote { get; } = Guid.CreateVersion7();

        public Guid AnaConfirmed { get; } = Guid.CreateVersion7();

        public Guid AnaConfirmedNote { get; } = Guid.CreateVersion7();

        public Guid AnaOrigin { get; } = Guid.CreateVersion7();

        public Guid Correction { get; } = Guid.CreateVersion7();

        public Guid BrunoOperation { get; } = Guid.CreateVersion7();

        public Guid BrunoNote { get; } = Guid.CreateVersion7();

        public Guid OperationInB { get; } = Guid.CreateVersion7();

        public Guid NoteInB { get; } = Guid.CreateVersion7();
    }
}
