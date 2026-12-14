using System.Security.Cryptography;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Pair = (string Column, string Value);

namespace Jornada.IntegrationTests;

/// <summary>
/// The legal holds with their categories, the retention runs and the purge log of the schema <c>compl</c> as the migrator leaves them (06 ENT-LegalHold,
/// ENT-RetentionRun, ENT-PurgeLogEntry; BLK-F1-033 part 33b-1; D28, D56, PRV-025, PRV-026): a hold names its subject, its case file, its reason and each of
/// its categories, and only its release changes; a run is one per tenant and day and only its status, its end and its summary change; the categories and the
/// purge log are append-only (TST-046), and only the retention role deletes the purge log after its term. All of them isolated by tenant (TST-049).
/// Nothing reads or writes them yet beyond these tests (parts 33c and 33d).
/// </summary>
public sealed class RetentionSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Employee = Guid.Parse("0199c000-0000-7000-8000-0000000000f1");
    private static readonly Guid Hr = Guid.Parse("0199c000-0000-7000-8000-0000000000f2");
    private static readonly Guid Admin = Guid.Parse("0199c000-0000-7000-8000-0000000000f3");
    private static readonly DateTime PlacedAt = new(2027, 7, 1, 16, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ReleasedAt = new(2027, 9, 1, 16, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime RunStart = new(2027, 7, 15, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>The columns of a hold released on September 1, 2027, two months after it was placed.</summary>
    private static readonly Pair[] Released =
    [
        ("Status", "'Released'"), ("ReleasedByUserId", $"'{Admin}'"), ("ReleasedAtUtc", "'2027-09-01T16:00:00'"), ("ReleaseReason", "N'Sentencia firme'"),
    ];

    private static readonly string[] Tables = ["compl.LegalHold", "compl.LegalHoldCategory", "compl.RetentionRun", "compl.PurgeLogEntry"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_columns_of_the_retention_tables_are_those_of_06_with_their_check_constraints_and_the_trigger_of_their_class()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync();

        (await ColumnsAsync(connection, "compl.LegalHold")).ShouldBe(
        [
            "Id uniqueidentifier", "TenantId uniqueidentifier", "ScopeType varchar(16) BIN2", "ScopeId uniqueidentifier", "PeriodFrom date NULL",
            "PeriodTo date NULL", "CaseReference nvarchar(120)", "Reason nvarchar(400)", "Status varchar(16) BIN2", "PlacedByUserId uniqueidentifier",
            "PlacedAtUtc datetime2(3)", "ReleasedByUserId uniqueidentifier NULL", "ReleasedAtUtc datetime2(3) NULL", "ReleaseReason nvarchar(400) NULL",
            "CreatedAtUtc datetime2(3)", "CreatedByUserId uniqueidentifier NULL", "UpdatedAtUtc datetime2(3) NULL", "UpdatedByUserId uniqueidentifier NULL",
            "RowVersion timestamp",
        ]);
        (await ColumnsAsync(connection, "compl.LegalHoldCategory")).ShouldBe(
            ["TenantId uniqueidentifier", "LegalHoldId uniqueidentifier", "DataCategory varchar(32) BIN2"]);
        (await ColumnsAsync(connection, "compl.RetentionRun")).ShouldBe(
        [
            "Id uniqueidentifier", "TenantId uniqueidentifier", "RunDate date", "StartedAtUtc datetime2(3)", "CompletedAtUtc datetime2(3) NULL",
            "Status varchar(16) BIN2", "SummaryJson nvarchar(max)",
        ]);
        (await ColumnsAsync(connection, "compl.PurgeLogEntry")).ShouldBe(
        [
            "Id bigint IDENTITY", "TenantId uniqueidentifier", "RetentionRunId uniqueidentifier NULL", "ArcoRequestId uniqueidentifier NULL",
            "DataCategory varchar(32) BIN2", "Store varchar(8) BIN2", "Action varchar(16) BIN2", "SubjectRef uniqueidentifier NULL", "ItemCount int",
            "ItemsSha256 binary(32)", "RecordedAtUtc datetime2(3)",
        ]);

        foreach (var (table, checks, trigger) in new (string, string[], string)[]
        {
            ("compl.LegalHold",
                [
                    "CK_LegalHold_ScopeType", "CK_LegalHold_ScopeId", "CK_LegalHold_TenantScope", "CK_LegalHold_Period", "CK_LegalHold_CaseReference",
                    "CK_LegalHold_Reason", "CK_LegalHold_Status", "CK_LegalHold_Release",
                ],
                "TR_LegalHold_ContentImmutable"),
            ("compl.LegalHoldCategory", ["CK_LegalHoldCategory_DataCategory"], "TR_LegalHoldCategory_AppendOnly"),
            ("compl.RetentionRun", ["CK_RetentionRun_Status", "CK_RetentionRun_Completed", "CK_RetentionRun_SummaryJson"], "TR_RetentionRun_ContentImmutable"),
            ("compl.PurgeLogEntry",
                ["CK_PurgeLogEntry_Origin", "CK_PurgeLogEntry_DataCategory", "CK_PurgeLogEntry_Store", "CK_PurgeLogEntry_Action", "CK_PurgeLogEntry_ItemCount"],
                "TR_PurgeLogEntry_AppendOnly"),
        })
        {
            (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(@table);", table))
                .ShouldBe(checks, ignoreOrder: true, table);
            (await NamesAsync(connection, "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(@table);", table))
                .ShouldBe([trigger], $"{table}: the trigger of its class (db/security/table-classes.json), the one its EF configuration declares");
        }
    }

    [Fact]
    public async Task D56_PRV_025_a_legal_hold_names_its_subject_its_case_file_and_its_reason_and_only_a_released_one_says_who_released_it_when_and_why()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        foreach (var scope in RetentionVocabulary.ScopeTypes)
        {
            // A hold of the whole tenant names the tenant; any other names its person, work site or legal entity.
            var subject = scope == nameof(LegalHoldScopeType.Tenant) ? "@tenant" : $"'{Guid.CreateVersion7()}'";
            (await AppendOnlyTests.ExecuteAsync(connection, HoldOf(Guid.CreateVersion7(), ("ScopeType", $"'{scope}'"), ("ScopeId", subject)))).ShouldBe(1, scope);
        }

        foreach (var (overrides, reason) in new (Pair[] Overrides, string Reason)[]
        {
            ([("PeriodFrom", "NULL"), ("PeriodTo", "NULL")], "without a period: every day of the data of its categories"),
            ([("PeriodTo", "NULL")], "a period open at its end"),
            ([("PeriodFrom", "NULL")], "a period open at its start"),
            ([("PeriodFrom", "'2027-03-01'"), ("PeriodTo", "'2027-03-01'")], "a single day"),
            ([("CaseReference", $"N'{new string('x', 120)}'"), ("Reason", $"N'{new string('y', 400)}'")], "the lengths of 06"),
            (Released, "released, with who, when and why"),
            ([.. Released, ("ReleasedAtUtc", "'2027-07-01T16:00:00'"), ("ReleaseReason", $"N'{new string('z', 400)}'")], "released in the instant it was placed"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, HoldOf(Guid.CreateVersion7(), overrides))).ShouldBe(1, reason);
        }

        foreach (var (overrides, constraint, reason) in new (Pair[] Overrides, string Constraint, string Reason)[]
        {
            ([("ScopeType", "'Unit'")], "CK_LegalHold_ScopeType", "the unit of D56 is the work site: 06 offers no department or team"),
            ([("ScopeType", "'employee'")], "CK_LegalHold_ScopeType", "case-sensitive"),
            ([("ScopeType", "''")], "CK_LegalHold_ScopeType", ""),
            ([("ScopeId", $"'{Guid.Empty}'")], "CK_LegalHold_ScopeId", "a hold always names its subject"),
            ([("ScopeType", "'Tenant'"), ("ScopeId", $"'{Guid.CreateVersion7()}'")], "CK_LegalHold_TenantScope", "a hold of the tenant that names something else"),
            ([("ScopeType", "'Tenant'"), ("ScopeId", Literal(TestDatabase.TenantB))], "CK_LegalHold_TenantScope", "a hold of the tenant that names another tenant"),
            ([("PeriodFrom", "'2027-12-31'"), ("PeriodTo", "'2027-01-01'")], "CK_LegalHold_Period", "a period that ends before it starts"),
            ([("CaseReference", "N''")], "CK_LegalHold_CaseReference", "D28: with the reference of its case file"),
            ([("CaseReference", "N'   '")], "CK_LegalHold_CaseReference", "blanks are no reference"),
            ([("Reason", "N''")], "CK_LegalHold_Reason", "D56: with its reason"),
            ([("Status", "'Lifted'")], "CK_LegalHold_Status", ""),
            ([("Status", "'active'")], "CK_LegalHold_Status", "case-sensitive"),
            ([("Status", "'Released'")], "CK_LegalHold_Release", "released without saying who, when or why"),
            ([.. Released, ("ReleasedByUserId", "NULL")], "CK_LegalHold_Release", "released by nobody"),
            ([.. Released, ("ReleasedAtUtc", "NULL")], "CK_LegalHold_Release", "released at no instant"),
            ([.. Released, ("ReleaseReason", "NULL")], "CK_LegalHold_Release", "released without a reason"),
            ([.. Released, ("ReleaseReason", "N''")], "CK_LegalHold_Release", "released with a blank reason"),
            ([.. Released, ("ReleasedAtUtc", "'2027-07-01T15:59:59.999'")], "CK_LegalHold_Release", "released before it was placed"),
            ([("ReleasedByUserId", $"'{Admin}'")], "CK_LegalHold_Release", "an active hold with who released it"),
            ([("ReleasedAtUtc", "'2027-09-01T16:00:00'")], "CK_LegalHold_Release", "an active hold with the instant of its release"),
            ([("ReleaseReason", "N'Sentencia firme'")], "CK_LegalHold_Release", "an active hold with the reason of its release"),
        })
        {
            // SQL Server names the check constraint that refused the row (error 547): the row must break the one it is there for, not just any.
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, HoldOf(Guid.CreateVersion7(), overrides)));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, HoldOf(id))).ShouldBe(1, "control");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, HoldOf(id, ("PlacedAtUtc", "'2027-07-02T16:00:00'"))))).Number
            .ShouldBe(2627, "one row per hold");

        // 06: IX (TenantId, Status, ScopeType, ScopeId), what IsHeld() of part 33c looks up; the clustered index keeps the holds of a tenant in the order they
        // were placed (07 GET /legal-holds), and the key with the tenant is what its categories refer to.
        (await KeyColumnsAsync(connection, "compl.LegalHold", "CIX_LegalHold")).ShouldBe("CLUSTERED,1:TenantId,PlacedAtUtc,Id");
        (await KeyColumnsAsync(connection, "compl.LegalHold", "PK_LegalHold")).ShouldBe("NONCLUSTERED,1:Id");
        (await KeyColumnsAsync(connection, "compl.LegalHold", "UQ_LegalHold_TenantId_Id")).ShouldBe("NONCLUSTERED,1:TenantId,Id");
        (await KeyColumnsAsync(connection, "compl.LegalHold", "IX_LegalHold_TenantId_Status_ScopeType_ScopeId"))
            .ShouldBe("NONCLUSTERED,0:TenantId,Status,ScopeType,ScopeId");
    }

    [Fact]
    public async Task D56_a_hold_names_each_of_its_categories_once_from_the_ten_of_06_and_they_hang_only_from_a_hold_of_their_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var hold = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, HoldOf(hold))).ShouldBe(1, "control");

        foreach (var category in RetentionVocabulary.DataCategories)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, CategoryOf(hold, category))).ShouldBe(1, category);
        }

        (await CountAsync(connection, $"SELECT COUNT(*) FROM compl.LegalHoldCategory WHERE LegalHoldId = '{hold}';"))
            .ShouldBe(10, "every category named explicitly: never \"everything\" by default (D56)");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CategoryOf(hold, nameof(DataCategory.TimeRecord))))).Number
            .ShouldBe(2627, "PK_LegalHoldCategory: each category once per hold");

        foreach (var (category, reason) in new[]
        {
            ("Everything", "D56: a hold never freezes everything by default"), ("timeRecord", "case-sensitive"), ("Punches", "a category outside 06"), ("", ""),
        })
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CategoryOf(hold, category)));
            exception.Number.ShouldBe(547, reason);
            exception.Message.ShouldContain("\"CK_LegalHoldCategory_DataCategory\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var orphan = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CategoryOf(Guid.CreateVersion7(), nameof(DataCategory.Selfie))));
        orphan.Number.ShouldBe(547, "a category of no hold");
        orphan.Message.ShouldContain("\"FK_LegalHoldCategory_LegalHold\"", Case.Sensitive);

        (await KeyColumnsAsync(connection, "compl.LegalHoldCategory", "PK_LegalHoldCategory")).ShouldBe("CLUSTERED,1:TenantId,LegalHoldId,DataCategory");
    }

    [Fact]
    public async Task PRV_023_a_retention_run_is_one_per_tenant_and_day_an_open_run_has_no_end_and_a_closed_one_has_it_never_before_its_start()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var day = new DateOnly(2027, 8, 1);
        string NextDay() => (day = day.AddDays(1)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        foreach (var (overrides, reason) in new (Pair[] Overrides, string Reason)[]
        {
            ([("Status", "'Running'"), ("CompletedAtUtc", "NULL")], "working"),
            ([], "completed"),
            ([("Status", "'Failed'")], "failed: what it did is in its purge log"),
            ([("CompletedAtUtc", "'2027-07-15T09:00:00'")], "ended in the instant it started"),
            ([("SummaryJson", "N'{\"Location\":{\"Deleted\":3,\"HeldSkipped\":1}}'")], "with its counts"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, RunOf(Guid.CreateVersion7(), [("RunDate", $"'{NextDay()}'"), .. overrides]))).ShouldBe(1, reason);
        }

        foreach (var (overrides, constraint, reason) in new (Pair[] Overrides, string Constraint, string Reason)[]
        {
            ([("Status", "'Pending'")], "CK_RetentionRun_Status", ""),
            ([("Status", "'completed'")], "CK_RetentionRun_Status", "case-sensitive"),
            ([("Status", "'Running'")], "CK_RetentionRun_Completed", "a run that works and has ended"),
            ([("CompletedAtUtc", "NULL")], "CK_RetentionRun_Completed", "completed without an end"),
            ([("Status", "'Failed'"), ("CompletedAtUtc", "NULL")], "CK_RetentionRun_Completed", "failed without an end"),
            ([("CompletedAtUtc", "'2027-07-15T08:59:59.999'")], "CK_RetentionRun_Completed", "ended before it started"),
            ([("SummaryJson", "N'[]'")], "CK_RetentionRun_SummaryJson", "an object"),
            ([("SummaryJson", "N''")], "CK_RetentionRun_SummaryJson", ""),
            ([("SummaryJson", "N'no'")], "CK_RetentionRun_SummaryJson", ""),
        })
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                connection, RunOf(Guid.CreateVersion7(), [("RunDate", $"'{NextDay()}'"), .. overrides])));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        (await AppendOnlyTests.ExecuteAsync(connection, RunOf(Guid.CreateVersion7()))).ShouldBe(1, "control: the run of July 15");
        var twice = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RunOf(Guid.CreateVersion7(), ("Status", "'Failed'"))));
        twice.Number.ShouldBe(2601, "06: UQ (TenantId, RunDate), one run per tenant and day");
        twice.Message.ShouldContain("'CIX_RetentionRun'", Case.Sensitive);

        (await KeyColumnsAsync(connection, "compl.RetentionRun", "CIX_RetentionRun")).ShouldBe("CLUSTERED,1:TenantId,RunDate");
        (await KeyColumnsAsync(connection, "compl.RetentionRun", "PK_RetentionRun")).ShouldBe("NONCLUSTERED,1:Id");
        (await KeyColumnsAsync(connection, "compl.RetentionRun", "UQ_RetentionRun_TenantId_Id")).ShouldBe("NONCLUSTERED,1:TenantId,Id");
    }

    [Fact]
    public async Task PRV_026_D28_a_purge_log_entry_says_what_was_done_to_a_category_in_a_store_for_exactly_one_run_or_arco_request_without_personal_data()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var run = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RunOf(run))).ShouldBe(1, "control");
        var arco = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, ArcoSchemaTests.RequestOf(arco, 1))).ShouldBe(1, "control: an ARCO request of the tenant (part 33b-2)");

        foreach (var action in RetentionVocabulary.Actions)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, EntryOf(run, ("Action", $"'{action}'")))).ShouldBe(1, action);
        }

        foreach (var store in RetentionVocabulary.Stores)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, EntryOf(run, ("Store", $"'{store}'")))).ShouldBe(1, store);
        }

        foreach (var category in RetentionVocabulary.DataCategories)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, EntryOf(run, ("DataCategory", $"'{category}'")))).ShouldBe(1, category);
        }

        foreach (var (overrides, reason) in new (Pair[] Overrides, string Reason)[]
        {
            ([("ItemCount", "0")], "a category with nothing to do"),
            ([("Action", "'HeldSkipped'"), ("SubjectRef", $"'{Employee}'"), ("ItemCount", "1")], "what a hold kept of a person, by its pseudonymous id (D28)"),
            ([("RetentionRunId", "NULL"), ("ArcoRequestId", $"'{arco}'"), ("SubjectRef", $"'{Employee}'")], "a deletion of an ARCO request"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, EntryOf(run, overrides))).ShouldBe(1, reason);
        }

        foreach (var (overrides, constraint, reason) in new (Pair[] Overrides, string Constraint, string Reason)[]
        {
            ([("ArcoRequestId", $"'{arco}'")], "CK_PurgeLogEntry_Origin", "for a run and an ARCO request at once"),
            ([("RetentionRunId", "NULL")], "CK_PurgeLogEntry_Origin", "for neither a run nor an ARCO request"),
            ([("DataCategory", "'Everything'")], "CK_PurgeLogEntry_DataCategory", ""),
            ([("DataCategory", "'location'")], "CK_PurgeLogEntry_DataCategory", "case-sensitive"),
            ([("Store", "'Cache'")], "CK_PurgeLogEntry_Store", "05 §9.2 names the cache, 06 does not (a proposed change to 06)"),
            ([("Store", "'Device'")], "CK_PurgeLogEntry_Store", "nor the device"),
            ([("Store", "'sql'")], "CK_PurgeLogEntry_Store", "case-sensitive"),
            ([("Action", "'Purged'")], "CK_PurgeLogEntry_Action", ""),
            ([("Action", "'deleted'")], "CK_PurgeLogEntry_Action", "case-sensitive"),
            ([("ItemCount", "-1")], "CK_PurgeLogEntry_ItemCount", ""),
        })
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EntryOf(run, overrides)));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var orphan = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EntryOf(Guid.CreateVersion7())));
        orphan.Number.ShouldBe(547, "an entry of no run");
        orphan.Message.ShouldContain("\"FK_PurgeLogEntry_RetentionRun\"", Case.Sensitive);
        var noRequest = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, EntryOf(run, ("RetentionRunId", "NULL"), ("ArcoRequestId", $"'{Guid.CreateVersion7()}'"))));
        noRequest.Number.ShouldBe(547, "an entry of no ARCO request (part 33b-2)");
        noRequest.Message.ShouldContain("\"FK_PurgeLogEntry_ArcoRequest\"", Case.Sensitive);

        (await KeyColumnsAsync(connection, "compl.PurgeLogEntry", "CIX_PurgeLogEntry")).ShouldBe("CLUSTERED,1:TenantId,Id");
        (await KeyColumnsAsync(connection, "compl.PurgeLogEntry", "PK_PurgeLogEntry")).ShouldBe("NONCLUSTERED,1:Id");
        (await KeyColumnsAsync(connection, "compl.PurgeLogEntry", "IX_PurgeLogEntry_TenantId_RetentionRunId")).ShouldBe("NONCLUSTERED,0:TenantId,RetentionRunId");
        (await KeyColumnsAsync(connection, "compl.PurgeLogEntry", "IX_PurgeLogEntry_TenantId_ArcoRequestId")).ShouldBe("NONCLUSTERED,0:TenantId,ArcoRequestId");
        (await NamesAsync(connection, "SELECT filter_definition FROM sys.indexes WHERE object_id = OBJECT_ID(@table) AND has_filter = 1;", "compl.PurgeLogEntry"))
            .ShouldBe(["([RetentionRunId] IS NOT NULL)", "([ArcoRequestId] IS NOT NULL)"], ignoreOrder: true);
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_of_a_hold_only_its_release_changes_of_a_run_only_its_status_end_and_summary_and_the_categories_and_the_purge_log_are_append_only()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var round = 0;
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            round++;
            var hold = Guid.CreateVersion7();
            var run = Guid.CreateVersion7();
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, HoldOf(hold))).ShouldBe(1, $"control: {role} places a hold");
                (await AppendOnlyTests.ExecuteAsync(connection, CategoryOf(hold, nameof(DataCategory.TimeRecord)))).ShouldBe(1, $"control: {role} names its category");
                (await AppendOnlyTests.ExecuteAsync(connection, RunOf(run, ("RunDate", $"'2027-07-1{round}'"), ("Status", "'Running'"), ("CompletedAtUtc", "NULL"))))
                    .ShouldBe(1, $"control: {role} starts a run");
                (await AppendOnlyTests.ExecuteAsync(connection, EntryOf(run))).ShouldBe(1, $"control: {role} logs a purge");

                // The release of a hold (07 POST /legal-holds/{id}/release) and the end of a run.
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE compl.LegalHold SET Status = 'Released', ReleasedByUserId = '{Admin}', ReleasedAtUtc = '2027-09-01T16:00:00',
                        ReleaseReason = N'Sentencia firme', UpdatedAtUtc = '2027-09-01T16:00:00', UpdatedByUserId = '{Admin}'
                    WHERE Id = '{hold}';
                    """)).ShouldBe(1, $"control: {role} releases the hold");
                (await AppendOnlyTests.ExecuteAsync(connection, $$"""
                    UPDATE compl.RetentionRun SET Status = 'Completed', CompletedAtUtc = '2027-07-15T09:00:42', SummaryJson = N'{"Location":3}'
                    WHERE Id = '{{run}}';
                    """)).ShouldBe(1, $"control: {role} closes the run");

                foreach (var column in new[]
                {
                    "Id", "TenantId", "ScopeType", "ScopeId", "PeriodFrom", "PeriodTo", "CaseReference", "Reason", "PlacedByUserId", "PlacedAtUtc", "CreatedAtUtc",
                    "CreatedByUserId",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE compl.LegalHold SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: the scope, the case file and the placement of a hold are not columns the application may update: {column}");
                }

                foreach (var column in new[] { "Id", "TenantId", "RunDate", "StartedAtUtc" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE compl.RetentionRun SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: the day and the start of a run: {column}");
                }

                foreach (var (table, column) in new[] { ("compl.LegalHoldCategory", "DataCategory"), ("compl.PurgeLogEntry", "ItemCount") })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE {table} SET {column} = {column};"))).Number
                        .ShouldBe(229, $"{role}: UPDATE of {table} is denied");
                }

                foreach (var table in Tables)
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM {table};"))).Number
                        .ShouldBe(229, $"{role}: DELETE of {table} is denied");
                }
            }
        }

        // The owner of the database has every permission: the triggers keep the content.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.LegalHold SET CaseReference = N'Otro expediente';")))
            .Number.ShouldBe(51001, "the case file of a hold never changes: a different scope is a release and a new hold");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, "UPDATE compl.RetentionRun SET StartedAtUtc = DATEADD(SECOND, -1, StartedAtUtc);"))).Number
            .ShouldBe(51001, "nor the start of a run");
        foreach (var table in new[] { "compl.LegalHoldCategory", "compl.PurgeLogEntry" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE {table} SET TenantId = TenantId;"))).Number
                .ShouldBe(51000, $"the trigger stops even the owner ({table})");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM {table};"))).Number.ShouldBe(51000, table);
        }

        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.LegalHold WHERE Status = 'Released' AND CaseReference = N'JL-123/2027';")).ShouldBe(2);
        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.RetentionRun WHERE Status = 'Completed' AND SummaryJson = N'{\"Location\":3}';")).ShouldBe(2);
        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.LegalHoldCategory;")).ShouldBe(2);
        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(2);

        // 06 §5.1: the purge log is append-only of limited life (R-AUD), so the retention role deletes it through a signed procedure with the Retention mode;
        // the categories of a hold live as long as their hold, so that mode does not reach them.
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await AppendOnlyTests.CreateSignedPurgeProceduresAsync(connection, "compl.PurgeLogEntry", "compl.LegalHoldCategory");
        await AppendOnlyTests.ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'Retention';");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "EXEC retention.usp_PurgeLegalHoldCategory;"))).Number
                .ShouldBe(51000, "the categories of a hold are not of limited life");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM compl.PurgeLogEntry;"))).Number
                .ShouldBe(229, "only through the signed procedure");
            await AppendOnlyTests.ExecuteAsync(connection, "EXEC retention.usp_PurgePurgeLogEntry;");
        }

        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(0, "the retention role purged the log past its term");
        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.LegalHoldCategory;")).ShouldBe(2, "and nothing of the holds");
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_the_holds_the_runs_and_the_purge_log_of_a_tenant_are_invisible_and_closed_to_another_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        var rows = await TestDatabase.AddRetentionRowsAsync(database.ConnectionString, TestDatabase.TenantA);

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            foreach (var table in Tables)
            {
                (await CountAsync(other, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: the filter predicate of TenantIsolation");
            }

            // @tenant is tenant A: the block predicate refuses a row of A written from B, even where its foreign key holds.
            foreach (var (statement, reason) in new[]
            {
                (HoldOf(Guid.CreateVersion7()), "a hold"),
                (CategoryOf(rows.Hold, nameof(DataCategory.Selfie)), "a category of the hold of A"),
                (RunOf(Guid.CreateVersion7(), ("RunDate", "'2027-07-16'")), "a run"),
                (EntryOf(rows.Run), "an entry of the run of A"),
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement))).Number
                    .ShouldBe(33504, $"the block predicate: {reason} of tenant A written from tenant B");
            }

            // A foreign key is checked without row-level security: a row of tenant B cannot hang from a row of tenant A, because the key includes the tenant.
            foreach (var (statement, constraint) in new[]
            {
                (CategoryOf(rows.Hold, nameof(DataCategory.Selfie), ("TenantId", Literal(TestDatabase.TenantB))), "FK_LegalHoldCategory_LegalHold"),
                (EntryOf(rows.Run, ("TenantId", Literal(TestDatabase.TenantB))), "FK_PurgeLogEntry_RetentionRun"),
            })
            {
                var crossed = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement));
                crossed.Number.ShouldBe(547, constraint);
                crossed.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive);
            }

            (await AppendOnlyTests.ExecuteAsync(other, $"""
                UPDATE compl.LegalHold SET Status = 'Released', ReleasedByUserId = '{Admin}', ReleasedAtUtc = '2027-09-01T16:00:00', ReleaseReason = N'Ajena';
                """)).ShouldBe(0, "B releases no hold of A");
            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE compl.RetentionRun SET Status = 'Failed';")).ShouldBe(0, "B closes no run of A");
            (await AppendOnlyTests.ExecuteAsync(other, "DELETE FROM compl.LegalHold;")).ShouldBe(0, "B deletes no hold of A");
            (await AppendOnlyTests.ExecuteAsync(other, "DELETE FROM compl.RetentionRun;")).ShouldBe(0, "B deletes no run of A");
        }

        await using (var none = await database.OpenAsync())
        {
            foreach (var table in Tables)
            {
                (await CountAsync(none, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: without SESSION_CONTEXT nothing is seen");
            }
        }

        await using var owner = await database.OpenAsync(TestDatabase.TenantA);
        (await CountAsync(owner, $"""
            SELECT COUNT(*) FROM compl.LegalHold h JOIN compl.LegalHoldCategory c ON c.TenantId = h.TenantId AND c.LegalHoldId = h.Id
            WHERE h.Id = '{rows.Hold}' AND h.Status = 'Active' AND h.ReleasedAtUtc IS NULL;
            """)).ShouldBe(2, "control: the hold of A and its two categories are still there unchanged");
        (await CountAsync(owner, $"""
            SELECT COUNT(*) FROM compl.RetentionRun r JOIN compl.PurgeLogEntry e ON e.TenantId = r.TenantId AND e.RetentionRunId = r.Id
            WHERE r.Id = '{rows.Run}' AND r.Status = 'Completed';
            """)).ShouldBe(2, "control: the run of A and its two entries");
        (await CountAsync(owner, "SELECT COUNT(*) FROM compl.PurgeLogEntry WHERE ArcoRequestId IS NOT NULL;")).ShouldBe(1, "control: and the entry of its ARCO request");
    }

    [Fact]
    public async Task EF_Core_writes_a_hold_with_its_categories_and_a_run_with_its_purge_log_for_the_tenant_of_the_scope_and_another_tenant_does_not_read_them()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withDataKeys: true, configure: static services => services.AddTenantDbContext<ComplianceDbContext>(ComplianceModule.Schema));
        var hold = new LegalHoldRecord
        {
            Id = Guid.CreateVersion7(),
            ScopeType = nameof(LegalHoldScopeType.Employee),
            ScopeId = Employee,
            PeriodFrom = new DateOnly(2027, 1, 1),
            PeriodTo = new DateOnly(2027, 12, 31),
            CaseReference = "JL-123/2027",
            Reason = "Demanda laboral en curso",
            Status = nameof(LegalHoldStatus.Active),
            PlacedByUserId = UserId.From(Hr),
            PlacedAtUtc = PlacedAt,
            CreatedByUserId = UserId.From(Hr),
        };
        var run = new RetentionRun
        {
            Id = Guid.CreateVersion7(),
            RunDate = new DateOnly(2027, 7, 15),
            StartedAtUtc = RunStart,
            Status = nameof(RetentionRunStatus.Running),
        };

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ComplianceDbContext>();
            context.LegalHolds.Add(hold);
            context.LegalHoldCategories.AddRange(
                new LegalHoldCategory { LegalHoldId = hold.Id, DataCategory = nameof(DataCategory.TimeRecord) },
                new LegalHoldCategory { LegalHoldId = hold.Id, DataCategory = nameof(DataCategory.Location) });
            context.RetentionRuns.Add(run);
            context.PurgeLogEntries.AddRange(
                new PurgeLogEntry
                {
                    RetentionRunId = run.Id,
                    DataCategory = nameof(DataCategory.Location),
                    Store = nameof(PurgeLogStore.Sql),
                    Action = nameof(PurgeLogAction.Deleted),
                    ItemCount = 3,
                    ItemsSha256 = SHA256.HashData("tres marcajes"u8),
                    RecordedAtUtc = RunStart.AddSeconds(40),
                },
                new PurgeLogEntry
                {
                    RetentionRunId = run.Id,
                    DataCategory = nameof(DataCategory.Location),
                    Store = nameof(PurgeLogStore.Sql),
                    Action = nameof(PurgeLogAction.HeldSkipped),
                    SubjectRef = Employee,
                    ItemCount = 1,
                    ItemsSha256 = SHA256.HashData("un marcaje"u8),
                    RecordedAtUtc = RunStart.AddSeconds(41),
                });
            await context.SaveChangesAsync(Token);
        }

        // The release of the hold and the end of the run through EF Core: an UPDATE of their status columns alone, read back past their triggers.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ComplianceDbContext>();
            var placed = await context.LegalHolds.SingleAsync(Token);
            var version = placed.RowVersion;
            placed.Status = nameof(LegalHoldStatus.Released);
            placed.ReleasedByUserId = UserId.From(Admin);
            placed.ReleasedAtUtc = ReleasedAt;
            placed.ReleaseReason = "Sentencia firme";
            placed.UpdatedAtUtc = ReleasedAt;
            placed.UpdatedByUserId = UserId.From(Admin);
            var running = await context.RetentionRuns.SingleAsync(Token);
            running.Status = nameof(RetentionRunStatus.Completed);
            running.CompletedAtUtc = RunStart.AddSeconds(42);
            running.SummaryJson = """{"Location":{"Deleted":3,"HeldSkipped":1}}""";
            await context.SaveChangesAsync(Token);
            placed.RowVersion.ShouldNotBe(version, "the new row version, read back past the trigger");
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ComplianceDbContext>();
            var stored = await context.LegalHolds.AsNoTracking().SingleAsync(Token);
            (stored.TenantId, stored.Status, stored.ReleasedByUserId, stored.ReleasedAtUtc, stored.CaseReference)
                .ShouldBe((TestDatabase.TenantA, "Released", (UserId?)UserId.From(Admin), (DateTime?)ReleasedAt, "JL-123/2027"));
            (await context.LegalHoldCategories.AsNoTracking().Select(static category => category.DataCategory).ToListAsync(Token))
                .ShouldBe(["TimeRecord", "Location"], ignoreOrder: true, "the tenant of the scope, stamped on each category");
            var closed = await context.RetentionRuns.AsNoTracking().SingleAsync(Token);
            (closed.TenantId, closed.Status, closed.CompletedAtUtc).ShouldBe((TestDatabase.TenantA, "Completed", (DateTime?)RunStart.AddSeconds(42)));
            var entries = await context.PurgeLogEntries.AsNoTracking().ToListAsync(Token);
            entries.Select(static entry => $"{entry.Action}:{entry.ItemCount}").ShouldBe(["Deleted:3", "HeldSkipped:1"], ignoreOrder: true);
            entries.ShouldAllBe(entry => entry.TenantId == TestDatabase.TenantA && entry.RetentionRunId == run.Id && entry.Id > 0 && entry.ItemsSha256.Length == 32);
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ComplianceDbContext>();
            (await context.LegalHolds.CountAsync(Token)).ShouldBe(0, "the global filter and row-level security");
            (await context.RetentionRuns.CountAsync(Token)).ShouldBe(0, "the global filter and row-level security");
            (await context.LegalHoldCategories.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(Token))
                .ShouldBe(0, "without the global filter, row-level security alone");
            (await context.PurgeLogEntries.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(Token))
                .ShouldBe(0, "without the global filter, row-level security alone");
        }
    }

    // An active hold of tenant A (@tenant, which AppendOnlyTests.ExecuteAsync binds) on a worker, for 2027, placed by human resources on July 1, 2027 at
    // 16:00 UTC. Each override replaces the value of a column.
    private static string HoldOf(Guid id, params Pair[] overrides) => Insert(
        "LegalHold",
        [
            ("Id", $"'{id}'"), ("TenantId", "@tenant"), ("ScopeType", "'Employee'"), ("ScopeId", $"'{Employee}'"), ("PeriodFrom", "'2027-01-01'"),
            ("PeriodTo", "'2027-12-31'"), ("CaseReference", "N'JL-123/2027'"), ("Reason", "N'Demanda laboral en curso'"), ("Status", "'Active'"),
            ("PlacedByUserId", $"'{Hr}'"), ("PlacedAtUtc", "'2027-07-01T16:00:00'"), ("ReleasedByUserId", "NULL"), ("ReleasedAtUtc", "NULL"),
            ("ReleaseReason", "NULL"),
        ],
        overrides);

    private static string CategoryOf(Guid hold, string category, params Pair[] overrides) => Insert(
        "LegalHoldCategory", [("TenantId", "@tenant"), ("LegalHoldId", $"'{hold}'"), ("DataCategory", $"'{category}'")], overrides);

    // The run of July 15, 2027, completed in 42 s, with nothing counted.
    private static string RunOf(Guid id, params Pair[] overrides) => Insert(
        "RetentionRun",
        [
            ("Id", $"'{id}'"), ("TenantId", "@tenant"), ("RunDate", "'2027-07-15'"), ("StartedAtUtc", "'2027-07-15T09:00:00'"),
            ("CompletedAtUtc", "'2027-07-15T09:00:42'"), ("Status", "'Completed'"), ("SummaryJson", "N'{}'"),
        ],
        overrides);

    // Three punches with location of nobody in particular deleted from the database by the run.
    private static string EntryOf(Guid run, params Pair[] overrides) => Insert(
        "PurgeLogEntry",
        [
            ("TenantId", "@tenant"), ("RetentionRunId", $"'{run}'"), ("ArcoRequestId", "NULL"), ("DataCategory", "'Location'"), ("Store", "'Sql'"),
            ("Action", "'Deleted'"), ("SubjectRef", "NULL"), ("ItemCount", "3"), ("ItemsSha256", "HASHBYTES('SHA2_256', N'tres marcajes')"),
            ("RecordedAtUtc", "'2027-07-15T09:00:40'"),
        ],
        overrides);

    // An INSERT of one row into a table of compl: its defaults, with the overrides replacing or adding columns (also for ArcoSchemaTests).
    internal static string Insert(string table, Pair[] defaults, Pair[] overrides)
    {
        var values = defaults.ToDictionary(static pair => pair.Column, static pair => pair.Value, StringComparer.Ordinal);
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO compl.{table} ({string.Join(", ", values.Keys.Select(static column => $"[{column}]"))}) VALUES ({string.Join(", ", values.Values)});";
    }

    internal static string Literal(TenantId tenant) => $"'{tenant.Value}'";

    // Each column as "name type(length)", with BIN2 for the binary collation of the vocabularies, IDENTITY and NULL where they apply, in the order of the table.
    internal static async Task<List<string>> ColumnsAsync(SqlConnection connection, string table)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.name, TYPE_NAME(c.user_type_id), c.max_length, c.scale, c.is_nullable, c.is_identity, c.collation_name
            FROM sys.columns c
            WHERE c.object_id = OBJECT_ID(@table)
            ORDER BY c.column_id;
            """;
        command.Parameters.AddWithValue("@table", table);
        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            var type = reader.GetString(1);
            var length = reader.GetInt16(2);
            var size = type switch
            {
                "varchar" or "binary" or "varbinary" => length == -1 ? "(max)" : $"({length})",
                "nvarchar" => length == -1 ? "(max)" : $"({length / 2})",
                "datetime2" => $"({reader.GetByte(3)})",
                _ => string.Empty,
            };
            var collation = !reader.IsDBNull(6) && reader.GetString(6) is "Latin1_General_100_BIN2" ? " BIN2" : string.Empty;
            var identity = reader.GetBoolean(5) ? " IDENTITY" : string.Empty;
            var nullable = reader.GetBoolean(4) ? " NULL" : string.Empty;
            columns.Add($"{reader.GetString(0)} {type}{size}{collation}{identity}{nullable}");
        }

        return columns;
    }

    internal static async Task<List<string>> NamesAsync(SqlConnection connection, string query, string table)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@table", table);
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    // The type of the index, whether it is unique (1) or not (0) and its key columns in order, with DESC on the descending ones.
    internal static async Task<string> KeyColumnsAsync(SqlConnection connection, string table, string index)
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

    internal static async Task<int> CountAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
