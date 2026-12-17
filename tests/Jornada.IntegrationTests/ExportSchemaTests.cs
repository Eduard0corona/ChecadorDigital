using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Domain.Exports;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The exports of the schema <c>rep</c> as the migrator leaves them (06 ENT-ExportJob, ENT-ExportFile; BLK-F1-029 part 29d): an export keeps the values
/// of its domain, an authority export its template, reason and reference (RN-242, RF-AUT-005 CA1) and the sensitive its justification (PRV-035); its
/// statuses say what was written and why it failed (<see cref="ExportJobs"/>); a file hangs from an export of its own tenant, under its prefix (05 §4.5
/// (6)). The request of an export never changes and its files are append-only (db/security); both are isolated by tenant (06 §4.1).
/// </summary>
public sealed class ExportSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Template = Guid.Parse("0199c000-0000-7000-8000-0000000000f2");
    private static readonly Guid Requester = Guid.Parse("0199c000-0000-7000-8000-0000000000f3");
    private static readonly string Hash = "0x" + new string('A', 64);
    private const string Cutoff = "N'{\"chains\":{}}'";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_export_keeps_the_values_of_its_domain_and_its_statuses_say_what_was_written_and_why_it_failed()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withReporting: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        (await AppendOnlyTests.ExecuteAsync(connection, JobOf(Guid.CreateVersion7()))).ShouldBe(1, "an authority export waiting in the queue");
        foreach (var kind in Enum.GetNames<ExportKind>().Where(static kind => kind != nameof(ExportKind.Authority)))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, JobOf(
                Guid.CreateVersion7(),
                ("Kind", $"'{kind}'"),
                ("ReportCode", kind == nameof(ExportKind.Report) ? "'REP-001'" : "NULL"),
                ("TemplateId", "NULL"),
                ("ReasonCode", "NULL"),
                ("Reference", "NULL")))).ShouldBe(1, $"{kind}: without template, reason or reference, which only an authority export needs");
        }

        foreach (var reason in Enum.GetNames<ExportReasonCode>())
        {
            (await AppendOnlyTests.ExecuteAsync(connection, JobOf(Guid.CreateVersion7(), ("ReasonCode", $"'{reason}'")))).ShouldBe(1, reason);
        }

        foreach (var (status, overrides) in Statuses)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, JobOf(Guid.CreateVersion7(), overrides))).ShouldBe(1, status);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, JobOf(Guid.CreateVersion7(), ("IncludeSensitive", "1"), ("SensitiveJustification", "N'Juicio: se disputa el lugar'"))))
            .ShouldBe(1, "the coordinates with their justification (RF-AUT-002 CA2)");

        foreach (var (statement, constraint, reason) in (IEnumerable<(string, string, string)>)[
            (JobOf(Guid.CreateVersion7(), ("Kind", "'authority'")), "CK_ExportJob_Kind", "case-sensitive"),
            (JobOf(Guid.CreateVersion7(), ("Kind", "'Inspection'")), "CK_ExportJob_Kind", ""),
            (JobOf(Guid.CreateVersion7(), [.. Running, ("Status", "'Done'")]), "CK_ExportJob_Status", "started, so that only the status is wrong"),
            (JobOf(Guid.CreateVersion7(), ("ReasonCode", "'Juicio'")), "CK_ExportJob_ReasonCode", "a reason by its name in English"),
            (JobOf(Guid.CreateVersion7(), ("Kind", "'Report'")), "CK_ExportJob_ReportCode", "a report without its code"),
            (JobOf(Guid.CreateVersion7(), ("Kind", "'Report'"), ("ReportCode", "'REP-01'")), "CK_ExportJob_ReportCode", "REP-### of 04"),
            (JobOf(Guid.CreateVersion7(), ("Kind", "'Payroll'"), ("ReportCode", "'REP-001'")), "CK_ExportJob_ReportCode", "a code without a report"),
            (JobOf(Guid.CreateVersion7(), ("TemplateId", "NULL")), "CK_ExportJob_Authority", "an authority export without its template (RN-242)"),
            (JobOf(Guid.CreateVersion7(), ("ReasonCode", "NULL")), "CK_ExportJob_Authority", "without reason (RF-AUT-005 CA1)"),
            (JobOf(Guid.CreateVersion7(), ("Reference", "NULL")), "CK_ExportJob_Authority", "without reference (RF-AUT-005 CA1)"),
            (JobOf(Guid.CreateVersion7(), ("Reference", "N'   '")), "CK_ExportJob_Authority", "a blank reference"),
            (JobOf(Guid.CreateVersion7(), ("IncludeSensitive", "1")), "CK_ExportJob_Sensitive", "the coordinates without justification (PRV-035)"),
            (JobOf(Guid.CreateVersion7(), ("IncludeSensitive", "1"), ("SensitiveJustification", "N' '")), "CK_ExportJob_Sensitive", "a blank justification"),
            (JobOf(Guid.CreateVersion7(), ("SensitiveJustification", "N'Por si acaso'")), "CK_ExportJob_Sensitive", "a justification of nothing (part 29b drops it)"),
            (JobOf(Guid.CreateVersion7(), ("FiltersJson", "N'[]'")), "CK_ExportJob_FiltersJson", "an object"),
            (JobOf(Guid.CreateVersion7(), ("FiltersJson", "N'no'")), "CK_ExportJob_FiltersJson", ""),
            (JobOf(Guid.CreateVersion7(), ("CutoffJson", "N''")), "CK_ExportJob_CutoffJson", "{} while it waits"),
            (JobOf(Guid.CreateVersion7(), ("ExpiresAtUtc", "'2027-07-15T18:00:00'")), "CK_ExportJob_ExpiresAtUtc", ""),
            (JobOf(Guid.CreateVersion7(), ("StartedAtUtc", "'2027-07-15T18:00:05'")), "CK_ExportJob_Started", "started while it waits"),
            (JobOf(Guid.CreateVersion7(), ("Status", "'Cancelled'"), ("StartedAtUtc", "'2027-07-15T18:00:05'")), "CK_ExportJob_Started", "only a waiting one is cancelled"),
            (JobOf(Guid.CreateVersion7(), ("Status", "'Running'")), "CK_ExportJob_Started", "running without having started"),
            (JobOf(Guid.CreateVersion7(), ("Status", "'Running'"), ("StartedAtUtc", "'2027-07-15T17:59:59'")), "CK_ExportJob_Started", "started before it was requested"),
            (JobOf(Guid.CreateVersion7(), [.. Completed, ("CompletedAtUtc", "NULL")]), "CK_ExportJob_Completed", "completed without its files"),
            (JobOf(Guid.CreateVersion7(), [.. Completed, ("RowCount", "NULL")]), "CK_ExportJob_Completed", "completed without its rows"),
            (JobOf(Guid.CreateVersion7(), [.. Completed, ("RowCount", "-1")]), "CK_ExportJob_Completed", ""),
            (JobOf(Guid.CreateVersion7(), [.. Completed, ("CompletedAtUtc", "'2027-07-15T18:00:04'")]), "CK_ExportJob_Completed", "written before it started"),
            (JobOf(Guid.CreateVersion7(), [.. Running, ("RowCount", "1")]), "CK_ExportJob_Completed", "rows while it runs"),
            (JobOf(Guid.CreateVersion7(), [.. Running, ("CompletedAtUtc", "'2027-07-15T18:01:00'")]), "CK_ExportJob_Completed", "files while it runs"),
            (JobOf(Guid.CreateVersion7(), [.. Running, ("Status", "'Failed'")]), "CK_ExportJob_ErrorCode", "failed without saying why"),
            (JobOf(Guid.CreateVersion7(), [.. Running, ("ErrorCode", "'Timeout'")]), "CK_ExportJob_ErrorCode", "an error while it runs"),
        ])
        {
            // SQL Server names the CHECK constraint that rejected the row (error 547): the row must break the one it is there for, not just any.
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, JobOf(id))).ShouldBe(1);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, JobOf(id, ("RequestedAtUtc", "'2027-07-15T18:30:00'"))))).Number
            .ShouldBe(2627, "PK_ExportJob: one row per export");

        // 06: IX (TenantId, RequestedAtUtc DESC), here the clustered index, with the id for a stable order newest first (07 GET /exports).
        (await KeyColumnsAsync(connection, "rep.ExportJob", "CIX_ExportJob")).ShouldBe("CLUSTERED,1:TenantId,RequestedAtUtc DESC,Id DESC");
        (await KeyColumnsAsync(connection, "rep.ExportJob", "PK_ExportJob")).ShouldBe("NONCLUSTERED,1:Id");
        (await KeyColumnsAsync(connection, "rep.ExportFile", "PK_ExportFile")).ShouldBe("CLUSTERED,1:TenantId,ExportJobId,FileName");
    }

    [Fact]
    public async Task A_file_hangs_from_an_export_lives_under_the_prefix_of_its_tenant_and_export_and_has_a_name_safe_in_a_header()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withReporting: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var job = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, JobOf(job, Completed))).ShouldBe(1);

        (await AppendOnlyTests.ExecuteAsync(connection, FileOf(job, "jornadas.csv"))).ShouldBe(1, "a file of the template (part 29a: 1 to 31 letters, digits or hyphens)");
        (await AppendOnlyTests.ExecuteAsync(connection, FileOf(job, "marcajes-2027_1.xlsx", ("ContentType", "'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'"))))
            .ShouldBe(1, "an XLSX");

        var prefix = $"LOWER(CONVERT(char(36), @tenant)) + '/{job}/";
        foreach (var (statement, constraint, reason) in (IEnumerable<(string, string, string)>)[
            (FileOf(job, "a.csv", ("BlobPath", $"'{TestDatabase.TenantB.Value}/{job}/0199c000-0000-7000-8000-0000000000ff'")), "CK_ExportFile_BlobPath", "under another tenant"),
            (FileOf(job, "b.csv", ("BlobPath", $"UPPER(CONVERT(char(36), @tenant)) + '/{job}/0199c000-0000-7000-8000-0000000000ff'")), "CK_ExportFile_BlobPath", "upper case"),
            (FileOf(job, "c.csv", ("BlobPath", $"LOWER(CONVERT(char(36), @tenant)) + '/{Guid.CreateVersion7()}/x'")), "CK_ExportFile_BlobPath", "under another export"),
            (FileOf(job, "d.csv", ("BlobPath", prefix + "'")), "CK_ExportFile_BlobPath", "the prefix and nothing else"),
            (FileOf(job, "e.csv", ("BlobPath", "'exports/x'")), "CK_ExportFile_BlobPath", "without the prefix"),
            (FileOf(job, "f1.csv", ("BlobPath", prefix + "x'")), "CK_ExportFile_BlobPath", "not a UUID"),
            (FileOf(job, "f2.csv", ("BlobPath", prefix + "0199C000-0000-7000-8000-0000000000FF'")), "CK_ExportFile_BlobPath", "a UUID in upper case"),
            (FileOf(job, "f3.csv", ("BlobPath", prefix + "0199c000-0000-7000-8000-0000000000ff '")), "CK_ExportFile_BlobPath", "a trailing blank"),
            (FileOf(job, "f4.csv", ("BlobPath", prefix + "0199c000-0000-7000-8000-0000000000ff/x'")), "CK_ExportFile_BlobPath", "a further segment"),
            (FileOf(job, "f5.csv", ("BlobPath", prefix + $"../../{TestDatabase.TenantB.Value}/{job}/0199c000-0000-7000-8000-0000000000ff'")), "CK_ExportFile_BlobPath",
                "a climb to the prefix of another tenant, which System.Uri would collapse"),
            (FileOf(job, "f6.csv", ("BlobPath", prefix + "0199c000-0000-7000-8000-0000000000f.'")), "CK_ExportFile_BlobPath", "a dot in the UUID"),
            (FileOf(job, "ledger/x.csv"), "CK_ExportFile_FileName", "a path"),
            (FileOf(job, @"..\x.csv"), "CK_ExportFile_FileName", "a path"),
            (FileOf(job, ".csv"), "CK_ExportFile_FileName", "a hidden name"),
            (FileOf(job, "Jornadas.csv"), "CK_ExportFile_FileName", "upper case"),
            (FileOf(job, "jornadas\r\n.csv"), "CK_ExportFile_FileName", "a line break, which would split a header"),
            (FileOf(job, string.Empty), "CK_ExportFile_FileName", ""),
            (FileOf(job, "f.csv", ("SizeBytes", "-1")), "CK_ExportFile_SizeBytes", ""),
            (FileOf(job, "g.csv", ("ContentType", "''")), "CK_ExportFile_ContentType", ""),
        ])
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var unknown = Guid.CreateVersion7();
        var orphan = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, FileOf(unknown, "h.csv")));
        orphan.Number.ShouldBe(547, "a file of no export");
        orphan.Message.ShouldContain("\"FK_ExportFile_ExportJob\"", Case.Sensitive);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, FileOf(job, "jornadas.csv")))).Number
            .ShouldBe(2627, "PK_ExportFile: one row per file name of an export");
    }

    [Fact]
    public async Task SEC_002_the_exports_and_their_files_of_a_tenant_are_invisible_and_closed_to_another()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withReporting: true);
        var job = Guid.CreateVersion7();
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, JobOf(job, Completed))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, FileOf(job, "jornadas.csv"))).ShouldBe(1, "control");
        }

        await using var other = await database.OpenAsync(TestDatabase.TenantB);
        (await ScalarAsync(other, "SELECT COUNT(*) FROM rep.ExportJob;")).ShouldBe(0, "the filter predicate of TenantIsolation");
        (await ScalarAsync(other, "SELECT COUNT(*) FROM rep.ExportFile;")).ShouldBe(0, "the filter predicate of TenantIsolation");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, JobOf(Guid.CreateVersion7())))).Number
            .ShouldBe(33504, "the block predicate: an export of tenant A written from tenant B");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, FileOf(job, "otro.csv")))).Number
            .ShouldBe(33504, "the block predicate: a file of tenant A written from tenant B");

        // A foreign key is checked without row-level security: a file of tenant B cannot hang from the export of tenant A, because the key includes the tenant.
        var crossed = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, FileOf(
            job,
            "ajeno.csv",
            ("TenantId", $"'{TestDatabase.TenantB.Value}'"),
            ("BlobPath", $"'{TestDatabase.TenantB.Value}/{job}/0199c000-0000-7000-8000-0000000000ff'"))));
        crossed.Number.ShouldBe(547, "a file of tenant B on the export of tenant A");
        crossed.Message.ShouldContain("\"FK_ExportFile_ExportJob\"", Case.Sensitive);

        (await AppendOnlyTests.ExecuteAsync(other, "UPDATE rep.ExportJob SET Status = 'Expired';")).ShouldBe(0, "an update from tenant B");
        (await AppendOnlyTests.ExecuteAsync(other, "DELETE FROM rep.ExportJob;")).ShouldBe(0, "a delete from tenant B");

        await using var owner = await database.OpenAsync(TestDatabase.TenantA);
        (await ScalarAsync(owner, "SELECT COUNT(*) FROM rep.ExportJob WHERE Status = 'Completed';")).ShouldBe(1, "control, the export of A is still there unchanged");
    }

    [Fact]
    public async Task SEC_002_the_workers_of_the_file_of_an_exported_report_hang_from_its_export_once_are_closed_to_another_tenant_and_leave_with_its_expiry()
    {
        // rep.ExportEmployee (BLK-F1-032 part 32i-1): the workers a file of a report holds, which its download checks against the scope of who downloads it.
        await using var database = await TestDatabase.CreateAsync(sql, withReporting: true);
        var job = Guid.CreateVersion7();
        var worker = Guid.Parse("0199c000-0000-7000-8000-0000000000f4");
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, JobOf(job, Completed))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, WorkerOf(job, worker))).ShouldBe(1, "control");
            (await KeyColumnsAsync(connection, "rep.ExportEmployee", "PK_ExportEmployee")).ShouldBe("CLUSTERED,1:TenantId,ExportJobId,EmployeeId");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, WorkerOf(job, worker)))).Number
                .ShouldBe(2627, "PK_ExportEmployee: a worker once per export");
            var orphan = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, WorkerOf(Guid.CreateVersion7(), worker)));
            orphan.Number.ShouldBe(547, "a worker of no export");
            orphan.Message.ShouldContain("\"FK_ExportEmployee_ExportJob\"", Case.Sensitive);
        }

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await ScalarAsync(other, "SELECT COUNT(*) FROM rep.ExportEmployee;")).ShouldBe(0, "the filter predicate of TenantIsolation");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, WorkerOf(job, Guid.CreateVersion7())))).Number
                .ShouldBe(33504, "the block predicate: a worker of tenant A written from tenant B");
            (await AppendOnlyTests.ExecuteAsync(other, "DELETE FROM rep.ExportEmployee;")).ShouldBe(0, "a delete from tenant B");
        }

        // The application deletes them when the files of their export expire (mutable in db/security).
        await using var owner = await database.OpenAsync(TestDatabase.TenantA);
        (await AppendOnlyTests.ExecuteAsync(owner, $"DELETE FROM rep.ExportEmployee WHERE ExportJobId = '{job}';")).ShouldBe(1);
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_of_an_export_only_its_status_and_what_its_generation_writes_change_and_its_files_are_append_only()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withReporting: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var round = 0;
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            round++;
            var job = Guid.CreateVersion7();
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, JobOf(job, ("RequestedAtUtc", $"'2027-07-1{round}T18:00:00'")))).ShouldBe(1, $"control: {role} requests");

                // The life of ExportJobs: a worker takes it, writes its files with their cut and expiry, and the cleaning expires them; the cancel of a
                // requester and a failure write the same columns.
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE rep.ExportJob SET Status = 'Running', StartedAtUtc = '2027-07-1{round}T18:00:05' WHERE Id = '{job}';"))
                    .ShouldBe(1, $"control: {role} starts it");
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE rep.ExportJob
                    SET Status = 'Completed', CompletedAtUtc = '2027-07-1{round}T18:01:00', [RowCount] = 120, ExpiresAtUtc = '2027-07-2{round}T18:01:00',
                        CutoffJson = {Cutoff}, ManifestSha256 = {Hash}, ManifestKid = 'export-2027', VerificationCode = 'ABCD-1234',
                        UpdatedAtUtc = '2027-07-1{round}T18:01:00', UpdatedByUserId = NULL
                    WHERE Id = '{job}';
                    """)).ShouldBe(1, $"control: {role} completes it");
                (await AppendOnlyTests.ExecuteAsync(connection, FileOf(job, "jornadas.csv"))).ShouldBe(1, $"control: {role} records its file");
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE rep.ExportJob SET Status = 'Expired' WHERE Id = '{job}';")).ShouldBe(1, $"control: {role} expires it");

                foreach (var column in new[]
                {
                    "Kind", "ReportCode", "FiltersJson", "TemplateId", "LayoutId", "ReasonCode", "Reference", "IncludeSensitive", "SensitiveJustification",
                    "RequestedByUserId", "RequestedAtUtc", "CreatedAtUtc", "CreatedByUserId", "TenantId",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE rep.ExportJob SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: the request of an export is not a column the application may update: {column}");
                }

                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM rep.ExportJob;"))).Number
                    .ShouldBe(229, $"{role}: an export is never deleted, it stays as the log (R-AUD)");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE rep.ExportFile SET SizeBytes = SizeBytes;"))).Number
                    .ShouldBe(229, $"{role}: UPDATE of rep.ExportFile is denied");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM rep.ExportFile;"))).Number
                    .ShouldBe(229, $"{role}: DELETE of rep.ExportFile is denied");
            }
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE rep.ExportJob SET Reference = N'otra';"))).Number
            .ShouldBe(51001, "the trigger stops even the owner: the reference of an export never changes");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE rep.ExportFile SET Sha256 = Sha256;"))).Number
            .ShouldBe(51000, "the trigger stops even the owner (rep.ExportFile)");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM rep.ExportFile;"))).Number.ShouldBe(51000, "rep.ExportFile");

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM rep.ExportJob WHERE Status = 'Expired' AND Reference = N'STPS/IFT/123/2027';")).ShouldBe(2, "nothing changed");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM rep.ExportFile;")).ShouldBe(2);

        // 06 ENT-ExportJob: the row stays as the log for R-AUD; then the retention deletes the files (retentionDelete) and the exports, only through their
        // signed procedures in the Retention mode, never directly. The files go first (FK_ExportFile_ExportJob).
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await AppendOnlyTests.CreateSignedPurgeProceduresAsync(connection, "rep.ExportFile", "rep.ExportJob");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM rep.ExportFile;"))).Number
                .ShouldBe(229, "the retention role has no DELETE of its own");
        }

        await AppendOnlyTests.ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'Retention';");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "EXEC retention.usp_PurgeExportFile;")).ShouldBe(2, "rep.ExportFile takes the Retention mode");
            (await AppendOnlyTests.ExecuteAsync(connection, "EXEC retention.usp_PurgeExportJob;")).ShouldBe(2, "and then its exports go");
        }
    }

    /// <summary>The columns of a running export, started 5 s after its request.</summary>
    private static readonly (string Column, string Value)[] Running = [("Status", "'Running'"), ("StartedAtUtc", "'2027-07-15T18:00:05'")];

    /// <summary>The columns of a completed export: its files, its rows, its cut and their 7 days from when they were written.</summary>
    private static readonly (string Column, string Value)[] Completed =
    [
        ("Status", "'Completed'"), ("StartedAtUtc", "'2027-07-15T18:00:05'"), ("CompletedAtUtc", "'2027-07-15T18:01:00'"), ("RowCount", "120"),
        ("ExpiresAtUtc", "'2027-07-22T18:01:00'"), ("CutoffJson", Cutoff),
    ];

    /// <summary>One valid row for each status of <see cref="ExportJobStatus"/>.</summary>
    private static readonly (string Status, (string Column, string Value)[] Overrides)[] Statuses =
    [
        (nameof(ExportJobStatus.Queued), []),
        (nameof(ExportJobStatus.Running), Running),
        (nameof(ExportJobStatus.Completed), Completed),
        (nameof(ExportJobStatus.Failed), [.. Running, ("Status", "'Failed'"), ("ErrorCode", "'TemplateNotInForce'")]),
        (nameof(ExportJobStatus.Cancelled), [("Status", "'Cancelled'")]),
        (nameof(ExportJobStatus.Expired), [.. Completed, ("Status", "'Expired'")]),
    ];

    // An authority export of tenant A (@tenant, which AppendOnlyTests.ExecuteAsync binds) for an inspection, waiting in the queue since July 15, 2027 at
    // 18:00 UTC. Each override replaces the value of a column.
    private static string JobOf(Guid id, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{id}'",
            ["TenantId"] = "@tenant",
            ["Kind"] = "'Authority'",
            ["ReportCode"] = "NULL",
            ["Status"] = "'Queued'",
            ["FiltersJson"] = "N'{\"employerId\":\"0199c000-0000-7000-8000-0000000000a1\",\"from\":\"2027-01-01\",\"to\":\"2027-06-30\"}'",
            ["TemplateId"] = $"'{Template}'",
            ["ReasonCode"] = "'Inspection'",
            ["Reference"] = "N'STPS/IFT/123/2027'",
            ["IncludeSensitive"] = "0",
            ["SensitiveJustification"] = "NULL",
            ["RequestedByUserId"] = $"'{Requester}'",
            ["RequestedAtUtc"] = "'2027-07-15T18:00:00'",
            ["ExpiresAtUtc"] = "'2027-07-22T18:00:00'",
            ["CutoffJson"] = "N'{}'",
            ["CreatedByUserId"] = $"'{Requester}'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO rep.ExportJob ({string.Join(", ", values.Keys.Select(static column => $"[{column}]"))}) VALUES ({string.Join(", ", values.Values)});";
    }

    // A worker of tenant A in the file of the export.
    private static string WorkerOf(Guid job, Guid employee) =>
        $"INSERT INTO rep.ExportEmployee ([TenantId], [ExportJobId], [EmployeeId]) VALUES (@tenant, '{job}', '{employee}');";

    // A CSV of 1 KiB of the export, under the prefix of tenant A and the export.
    private static string FileOf(Guid job, string fileName, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["TenantId"] = "@tenant",
            ["ExportJobId"] = $"'{job}'",
            ["FileName"] = $"'{fileName.Replace("'", "''", StringComparison.Ordinal)}'",
            ["BlobPath"] = $"LOWER(CONVERT(char(36), @tenant)) + '/{job}/{Guid.CreateVersion7()}'",
            ["Sha256"] = Hash,
            ["SizeBytes"] = "1024",
            ["ContentType"] = "'text/csv'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO rep.ExportFile ({string.Join(", ", values.Keys.Select(static column => $"[{column}]"))}) VALUES ({string.Join(", ", values.Values)});";
    }

    // The type of the index, whether it is unique (1) or not (0) and its key columns in order, with DESC on the descending ones.
    private static async Task<string> KeyColumnsAsync(SqlConnection connection, string table, string index)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.type_desc COLLATE DATABASE_DEFAULT + ',' + CAST(i.is_unique AS varchar(1)) + ':'
                + STRING_AGG(c.name COLLATE DATABASE_DEFAULT + CASE WHEN ic.is_descending_key = 1 THEN ' DESC' ELSE '' END, ',')
                    WITHIN GROUP (ORDER BY ic.key_ordinal)
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(@table) AND i.name = @index
            GROUP BY i.type_desc, i.is_unique;
            """;
        command.Parameters.AddWithValue("@table", table);
        command.Parameters.AddWithValue("@index", index);
        return (string)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
