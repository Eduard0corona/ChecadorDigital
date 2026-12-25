using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The tables of the imports as the migrator leaves them (06 ENT-ImportJob, RF-ADM-007; D57, BLK-F1-009 part 9f-2a): every value of their enumerations
/// and nothing else, counts never negative, the blob under the prefix of its tenant, a completed reservation with its job, one live job per file, one
/// receipt per file, and the isolation of every table of a tenant (06 §4.1).
/// </summary>
public sealed class ImportSchemaTests(SqlServerFixture sql)
{
    private static readonly string Prefix = TestDatabase.TenantA.Value.ToString("D");

    [Fact]
    public async Task RF_ADM_007_a_job_keeps_its_kind_its_state_its_counts_and_its_file_under_its_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        // Every value passes: the CHECKs are built from the vocabulary, and a value missing from one would fail a save in production. Failed and Expired
        // do not hold the file, so the same hash fits them all.
        foreach (var kind in (string[])["Employees", "VacationBalances", "ScheduleAssignments"])
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Job(kind: kind, status: "Failed"))).ShouldBe(1, kind);
        }

        foreach (var status in (string[])["Uploaded", "Validating", "Validated", "Committing", "Committed", "Failed", "Expired"])
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Job(status: status, sha: Sha()))).ShouldBe(1, status);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, Job(status: "Failed", commitMode: "'ValidOnly'"))).ShouldBe(1, "ValidOnly");
        (await AppendOnlyTests.ExecuteAsync(connection, Job(status: "Failed", commitMode: "'AllOrNothing'"))).ShouldBe(1, "AllOrNothing");

        foreach (var (statement, constraint) in (IEnumerable<(string, string)>)[
            (Job(kind: "employees"), "CK_ImportJob_Kind, case-sensitive"),
            (Job(kind: "Payroll"), "CK_ImportJob_Kind"),
            (Job(status: "Done"), "CK_ImportJob_Status"),
            (Job(status: "uploaded"), "CK_ImportJob_Status, case-sensitive"),
            (Job(commitMode: "'Partial'"), "CK_ImportJob_CommitMode"),
            (Job(counts: "-1, 0, 0, 0"), "CK_ImportJob_Counts"),
            (Job(counts: "0, 0, 0, -1"), "CK_ImportJob_Counts"),
            (Job(path: $"'{Guid.NewGuid():D}/{Guid.NewGuid():D}'"), "CK_ImportJob_BlobPath: under another tenant"),
            (Job(path: $"'{Prefix.ToUpperInvariant()}/{Guid.NewGuid():D}'"), "CK_ImportJob_BlobPath: the prefix in lower case"),
            (Job(path: $"'{Prefix}/{Guid.NewGuid():D}/x'"), "CK_ImportJob_BlobPath: one segment after the prefix"),
            (Job(path: $"'{Prefix}/{Guid.NewGuid():D} '"), "CK_ImportJob_BlobPath: no trailing blank"),
            (Job(path: $"'{Prefix}/nombre-del-archivo.csv'"), "CK_ImportJob_BlobPath: a random UUID, never the name of the file"),
        ])
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(547, constraint);
        }
    }

    [Fact]
    public async Task RF_ADM_007_a_file_has_one_live_job_and_one_receipt_in_its_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var sha = Sha();

        (await AppendOnlyTests.ExecuteAsync(connection, Job(status: "Uploaded", sha: sha))).ShouldBe(1, "control");
        foreach (var live in (string[])["Uploaded", "Validating", "Validated", "Committing", "Committed"])
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Job(status: live, sha: sha)))).Number
                .ShouldBe(2601, $"UQ_ImportJob_TenantId_Kind_FileSha256_Live: {live}");
        }

        (await AppendOnlyTests.ExecuteAsync(connection, Job(status: "Failed", sha: sha))).ShouldBe(1, "Failed does not hold the file");
        (await AppendOnlyTests.ExecuteAsync(connection, Job(status: "Expired", sha: sha))).ShouldBe(1, "Expired does not hold the file");
        (await AppendOnlyTests.ExecuteAsync(connection, Job(kind: "VacationBalances", status: "Uploaded", sha: sha))).ShouldBe(1, "another kind");

        (await AppendOnlyTests.ExecuteAsync(connection, Receipt(sha))).ShouldBe(1, "control");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Receipt(sha)))).Number
            .ShouldBe(2601, "UQ_ImportReceipt_TenantId_Kind_FileSha256");

        (await AppendOnlyTests.ExecuteAsync(connection, Job(status: "Committing", sha: Sha(), admission: "7"))).ShouldBe(1, "control");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Job(status: "Committing", sha: Sha(), admission: "7")))).Number
            .ShouldBe(2601, "UQ_ImportJob_TenantId_AdmissionSequence");
    }

    [Fact]
    public async Task RF_ADM_007_a_reservation_is_completed_with_its_job_and_a_row_belongs_to_a_job()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var job = Guid.NewGuid();
        (await AppendOnlyTests.ExecuteAsync(connection, Job(id: job))).ShouldBe(1, "control");

        (await AppendOnlyTests.ExecuteAsync(connection, Upload("Streaming", "NULL"))).ShouldBe(1, "Streaming");
        (await AppendOnlyTests.ExecuteAsync(connection, Upload("Aborted", "NULL"))).ShouldBe(1, "Aborted");
        (await AppendOnlyTests.ExecuteAsync(connection, Upload("Completed", $"'{job}'"))).ShouldBe(1, "Completed");
        (await AppendOnlyTests.ExecuteAsync(connection, JobRow(job, 1, "Valid", "'{}'"))).ShouldBe(1, "Valid");
        (await AppendOnlyTests.ExecuteAsync(connection, JobRow(job, 2, "Error", "'[]'"))).ShouldBe(1, "Error");
        (await AppendOnlyTests.ExecuteAsync(connection, JobRow(job, 3, "Applied", "NULL"))).ShouldBe(1, "Applied");
        (await AppendOnlyTests.ExecuteAsync(connection, JobRow(job, 4, "Isolated", "NULL"))).ShouldBe(1, "Isolated");

        foreach (var (statement, constraint) in (IEnumerable<(string, string)>)[
            (Upload("Completed", "NULL"), "CK_ImportUpload_ImportJobId: completed without its job"),
            (Upload("Streaming", $"'{job}'"), "CK_ImportUpload_ImportJobId: a job before completing"),
            (Upload("Done", "NULL"), "CK_ImportUpload_Status"),
            (Upload("Streaming", "NULL", lease: "'2026-12-20T09:59:00'"), "CK_ImportUpload_Lease"),
            (Upload("Streaming", "NULL", path: $"'{Guid.NewGuid():D}/{Guid.NewGuid():D}'"), "CK_ImportUpload_BlobPath"),
            (Upload("Completed", $"'{Guid.NewGuid()}'"), "FK_ImportUpload_ImportJob"),
            (JobRow(job, 5, "valid", "NULL"), "CK_ImportJobRow_Status, case-sensitive"),
            (JobRow(job, 0, "Valid", "NULL"), "CK_ImportJobRow_RowNumber"),
            (JobRow(job, 6, "Error", "'no es json'"), "CK_ImportJobRow_ErrorsJson"),
            (JobRow(Guid.NewGuid(), 1, "Valid", "NULL"), "FK_ImportJobRow_ImportJob"),
            ("INSERT INTO org.ImportAdmissionCounter (TenantId, LastAdmissionSequence) VALUES (@tenant, -1);", "CK_ImportAdmissionCounter_Last"),
        ])
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(547, constraint);
        }
    }

    [Fact]
    public async Task SEC_002_the_imports_of_a_tenant_are_invisible_and_closed_to_another()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var job = Guid.NewGuid();
        var sha = Sha();
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Job(id: job, sha: sha))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, JobRow(job, 1, "Valid", "NULL"))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, Upload("Completed", $"'{job}'"))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, Receipt(sha))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, "INSERT INTO org.ImportAdmissionCounter (TenantId, LastAdmissionSequence) VALUES (@tenant, 1);"))
                .ShouldBe(1, "control");
        }

        await using var other = await database.OpenAsync(TestDatabase.TenantB);
        foreach (var table in (string[])["ImportJob", "ImportJobRow", "ImportUpload", "ImportReceipt", "ImportAdmissionCounter"])
        {
            await using var count = other.CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM org.{table};";
            ((int)(await count.ExecuteScalarAsync(TestContext.Current.CancellationToken))!).ShouldBe(0, $"the filter predicate of TenantIsolation: {table}");
        }

        // AppendOnlyTests.ExecuteAsync binds @tenant to tenant A: a row of A written from B.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, Job()))).Number.ShouldBe(33504, "the block predicate: ImportJob");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, Upload("Streaming", "NULL")))).Number
            .ShouldBe(33504, "the block predicate: ImportUpload");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, Receipt(Sha())))).Number.ShouldBe(33504, "the block predicate: ImportReceipt");
    }

    private static string Sha() => "0x" + Convert.ToHexString(Guid.NewGuid().ToByteArray()) + Convert.ToHexString(Guid.NewGuid().ToByteArray());

    // @tenant is TestDatabase.TenantA (AppendOnlyTests.ExecuteAsync binds it).
    private static string Job(
        Guid? id = null,
        string kind = "Employees",
        string status = "Uploaded",
        string? sha = null,
        string? path = null,
        string commitMode = "NULL",
        string counts = "0, 0, 0, 0",
        string admission = "NULL") => $"""
        INSERT INTO org.ImportJob (Id, TenantId, Kind, FileSha256, BlobPath, Status, TotalRows, ValidRows, ErrorRows, AppliedRows, CommitMode,
            AdmissionSequence, QueuedAtUtc, RetakeCount, FileCleanupAttempts)
        VALUES ('{id ?? Guid.NewGuid()}', @tenant, '{kind}', {sha ?? Sha()}, {path ?? $"'{Prefix}/{Guid.NewGuid():D}'"}, '{status}', {counts}, {commitMode},
            {admission}, '2026-12-20T10:00:00', 0, 0);
        """;

    private static string Upload(string status, string job, string lease = "'2026-12-20T10:02:00'", string? path = null) => $"""
        INSERT INTO org.ImportUpload (Id, TenantId, UserId, BlobPath, StartedAtUtc, LeaseUntilUtc, Status, ImportJobId, FileCleanupAttempts)
        VALUES (NEWID(), @tenant, NEWID(), {path ?? $"'{Prefix}/{Guid.NewGuid():D}'"}, '2026-12-20T10:00:00', {lease}, '{status}', {job}, 0);
        """;

    private static string JobRow(Guid job, int row, string status, string errors) => $"""
        INSERT INTO org.ImportJobRow (TenantId, ImportJobId, RowNumber, Status, ErrorsJson) VALUES (@tenant, '{job}', {row}, '{status}', {errors});
        """;

    private static string Receipt(string sha) => $"""
        INSERT INTO org.ImportReceipt (ImportJobId, TenantId, Kind, FileSha256, CommitMode, AppliedRows, CommittedAtUtc)
        VALUES (NEWID(), @tenant, 'Employees', {sha}, 'ValidOnly', 3, '2026-12-20T11:00:00');
        """;
}
