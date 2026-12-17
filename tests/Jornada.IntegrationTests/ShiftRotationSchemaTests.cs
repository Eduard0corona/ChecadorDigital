using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Scheduling;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Pair = (string Column, string Value);

namespace Jornada.IntegrationTests;

/// <summary>
/// The rotations with their crews, the overrides by date and the agreements of weekly distribution of the schema <c>sched</c> as the migrator leaves them
/// (06 ENT-ShiftRotation, ENT-ShiftOverride, ENT-WorkWeekDistribution; BLK-F2-003 part 3d; RN-040, RN-042): a rotation changes its name and status and never
/// its cycle (SUPUESTO 9 and 28 of the block); a crew hangs only from a rotation of its tenant; an override is one per worker and day; a distribution has a
/// period; the assignments of schedule name only a rotation or a distribution of their tenant. All of them isolated by tenant (TST-049). Nothing reads or
/// writes them yet beyond these tests (parts 3e, 3f and 3h).
/// </summary>
public sealed class ShiftRotationSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Version = Guid.Parse("0199d000-0000-7000-8000-0000000000a1");
    private static readonly Guid Employee = Guid.Parse("0199d000-0000-7000-8000-0000000000a2");
    private static readonly Guid Employer = Guid.Parse("0199d000-0000-7000-8000-0000000000a3");
    private static readonly Guid Manager = Guid.Parse("0199d000-0000-7000-8000-0000000000a4");
    private static readonly DateTime ChangedAt = new(2027, 1, 10, 16, 0, 0, DateTimeKind.Utc);

    /// <summary>A cycle of two days: the Monday of the version, then rest (the canonical form of ShiftRotationJson, 3a).</summary>
    private static readonly string Positions = $$"""[{"workScheduleVersionId":"{{Version}}","day":"Mon"},"Rest"]""";

    private static readonly string[] Tables = ["sched.ShiftRotation", "sched.ShiftRotationCrew", "sched.ShiftOverride", "sched.WorkWeekDistribution"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_columns_of_the_rotations_the_overrides_and_the_distributions_are_those_of_06_with_their_check_constraints_and_the_trigger_of_their_class()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withSchedules: true);
        await using var connection = await database.OpenAsync();
        string[] stamps =
        [
            "CreatedAtUtc datetime2(3)", "CreatedByUserId uniqueidentifier NULL", "UpdatedAtUtc datetime2(3) NULL", "UpdatedByUserId uniqueidentifier NULL",
            "RowVersion timestamp",
        ];

        (await RetentionSchemaTests.ColumnsAsync(connection, "sched.ShiftRotation")).ShouldBe(
        [
            "Id uniqueidentifier", "TenantId uniqueidentifier", "Name nvarchar(200)", "CycleLengthDays smallint", "AnchorDate date", "PositionsJson nvarchar(max)",
            "Status varchar(16) BIN2", .. stamps,
        ]);
        (await RetentionSchemaTests.ColumnsAsync(connection, "sched.ShiftRotationCrew")).ShouldBe(
            ["TenantId uniqueidentifier", "ShiftRotationId uniqueidentifier", "CrewCode varchar(16) BIN2", "OffsetDays smallint"]);
        (await RetentionSchemaTests.ColumnsAsync(connection, "sched.ShiftOverride")).ShouldBe(
        [
            "Id uniqueidentifier", "TenantId uniqueidentifier", "EmployeeId uniqueidentifier", "WorkdayDate date", "DefinitionJson nvarchar(max)",
            "IsHolidayWorkDesignation bit", "Reason nvarchar(200) NULL", "ApprovedByUserId uniqueidentifier NULL", .. stamps,
        ]);
        (await RetentionSchemaTests.ColumnsAsync(connection, "sched.WorkWeekDistribution")).ShouldBe(
        [
            "Id uniqueidentifier", "TenantId uniqueidentifier", "EmployerId uniqueidentifier", "Name nvarchar(200)", "DailyMinutesJson nvarchar(max)",
            "DocumentAttachmentId uniqueidentifier NULL", "LegalRiskAcknowledgedByUserId uniqueidentifier NULL", "ValidFrom date", "ValidTo date NULL", .. stamps,
        ]);

        foreach (var (table, checks, triggers, keys) in new (string, string[], string[], string[])[]
        {
            ("sched.ShiftRotation", ["CK_ShiftRotation_CycleLengthDays", "CK_ShiftRotation_PositionsJson", "CK_ShiftRotation_Status"],
                ["TR_ShiftRotation_ContentImmutable"], []),
            ("sched.ShiftRotationCrew", ["CK_ShiftRotationCrew_OffsetDays"], [], ["FK_ShiftRotationCrew_ShiftRotation:NO_ACTION"]),
            ("sched.ShiftOverride", ["CK_ShiftOverride_DefinitionJson"], [], []),
            ("sched.WorkWeekDistribution", ["CK_WorkWeekDistribution_DailyMinutesJson", "CK_WorkWeekDistribution_Validity"], [], []),
            ("sched.ScheduleAssignment",
                ["CK_ScheduleAssignment_Schedule", "CK_ScheduleAssignment_TargetId", "CK_ScheduleAssignment_TargetType", "CK_ScheduleAssignment_Validity"],
                ["TR_ScheduleAssignment_ContentImmutable"],
                [
                    "FK_ScheduleAssignment_WorkSchedule:NO_ACTION", "FK_ScheduleAssignment_ShiftRotation:NO_ACTION",
                    "FK_ScheduleAssignment_WorkWeekDistribution:NO_ACTION",
                ]),
        })
        {
            (await RetentionSchemaTests.NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(@table);", table))
                .ShouldBe(checks, ignoreOrder: true, table);
            (await RetentionSchemaTests.NamesAsync(connection, "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(@table);", table))
                .ShouldBe(triggers, ignoreOrder: false, $"{table}: the trigger of its class (db/security/table-classes.json), the one its EF configuration declares; none if mutable");

            // 06 §1.2: keys inside the schema, NO ACTION; none to the worker, the employer, the users or the attachment, which live in other schemas.
            (await RetentionSchemaTests.NamesAsync(
                connection,
                "SELECT name COLLATE DATABASE_DEFAULT + ':' + delete_referential_action_desc COLLATE DATABASE_DEFAULT FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(@table);",
                table)).ShouldBe(keys, ignoreOrder: true, table);
        }

        foreach (var (table, index, columns) in new[]
        {
            ("sched.ShiftRotation", "PK_ShiftRotation", "CLUSTERED,1:Id"),
            ("sched.ShiftRotation", "UQ_ShiftRotation_TenantId_Id", "NONCLUSTERED,1:TenantId,Id"),
            ("sched.ShiftRotation", "IX_ShiftRotation_TenantId_Name_Id", "NONCLUSTERED,0:TenantId,Name,Id"),
            ("sched.ShiftRotationCrew", "PK_ShiftRotationCrew", "CLUSTERED,1:TenantId,ShiftRotationId,CrewCode"),
            ("sched.ShiftOverride", "PK_ShiftOverride", "CLUSTERED,1:Id"),
            ("sched.ShiftOverride", "UQ_ShiftOverride_TenantId_EmployeeId_WorkdayDate", "NONCLUSTERED,1:TenantId,EmployeeId,WorkdayDate"),
            ("sched.WorkWeekDistribution", "PK_WorkWeekDistribution", "CLUSTERED,1:Id"),
            ("sched.WorkWeekDistribution", "UQ_WorkWeekDistribution_TenantId_Id", "NONCLUSTERED,1:TenantId,Id"),
            ("sched.WorkWeekDistribution", "IX_WorkWeekDistribution_TenantId_Name_Id", "NONCLUSTERED,0:TenantId,Name,Id"),
            ("sched.ScheduleAssignment", "IX_ScheduleAssignment_TenantId_ShiftRotationId", "NONCLUSTERED,0:TenantId,ShiftRotationId"),
            ("sched.ScheduleAssignment", "IX_ScheduleAssignment_TenantId_WorkWeekDistributionId", "NONCLUSTERED,0:TenantId,WorkWeekDistributionId"),
        })
        {
            (await RetentionSchemaTests.KeyColumnsAsync(connection, table, index)).ShouldBe(columns, $"{table}.{index}");
        }
    }

    [Fact]
    public async Task RN_042_a_rotation_has_from_2_to_366_days_its_positions_as_a_json_array_and_a_status_of_its_vocabulary()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withSchedules: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        foreach (var (overrides, reason) in new (Pair[] Overrides, string Reason)[]
        {
            ([], "a cycle of two days"),
            ([("CycleLengthDays", "366")], "a cycle of a year (SUPUESTO 2)"),
            ([("Status", "'Inactive'")], "inactive"),
            ([("Name", $"N'{new string('x', 200)}'")], "the length of 06"),
            ([("PositionsJson", "N'[]'")], "the schema keeps the form, not the length: ShiftRotationJson checks it in part 3e"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, RotationOf(Guid.CreateVersion7(), overrides))).ShouldBe(1, reason);
        }

        foreach (var (overrides, constraint, reason) in new (Pair[] Overrides, string Constraint, string Reason)[]
        {
            ([("CycleLengthDays", "1")], "CK_ShiftRotation_CycleLengthDays", "a cycle of one day is a daily template (SUPUESTO 2)"),
            ([("CycleLengthDays", "0")], "CK_ShiftRotation_CycleLengthDays", ""),
            ([("CycleLengthDays", "-2")], "CK_ShiftRotation_CycleLengthDays", ""),
            ([("CycleLengthDays", "367")], "CK_ShiftRotation_CycleLengthDays", "longer than a year"),
            ([("PositionsJson", "N'{}'")], "CK_ShiftRotation_PositionsJson", "an object: the positions are an array (SUPUESTO 1)"),
            ([("PositionsJson", "N'\"Rest\"'")], "CK_ShiftRotation_PositionsJson", "a single value"),
            ([("PositionsJson", "N'Rest'")], "CK_ShiftRotation_PositionsJson", "not JSON"),
            ([("PositionsJson", "N''")], "CK_ShiftRotation_PositionsJson", ""),
            ([("Status", "'Archived'")], "CK_ShiftRotation_Status", ""),
            ([("Status", "'active'")], "CK_ShiftRotation_Status", "case-sensitive"),
            ([("Status", "''")], "CK_ShiftRotation_Status", ""),
        })
        {
            // SQL Server names the check constraint that refused the row (error 547): the row must break the one it is there for, not just any.
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RotationOf(Guid.CreateVersion7(), overrides)));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RotationOf(id, ("Name", "N'Sin estado'"), ("Status", "DEFAULT")))).ShouldBe(1, "control");
        (await RetentionSchemaTests.CountAsync(connection, $"SELECT COUNT(*) FROM sched.ShiftRotation WHERE Id = '{id}' AND Status = 'Active';"))
            .ShouldBe(1, "a new rotation is active");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RotationOf(id)))).Number.ShouldBe(2627, "one row per rotation");
    }

    [Fact]
    public async Task RN_042_a_crew_is_one_per_code_and_rotation_with_an_offset_from_0_to_365_and_hangs_only_from_a_rotation()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withSchedules: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var rotation = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RotationOf(rotation, ("CycleLengthDays", "366")))).ShouldBe(1, "control");

        foreach (var (code, offset, reason) in new[]
        {
            ("A", "0", "the crew that starts on the anchor"),
            ("B", "365", "the last offset of the longest cycle (SUPUESTO 4: from 0 to N − 1)"),
            ("TURNO-NOCHE-0001", "7", "a code of 16 characters"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, CrewOf(rotation, code, ("OffsetDays", offset)))).ShouldBe(1, reason);
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CrewOf(rotation, "A", ("OffsetDays", "1"))))).Number
            .ShouldBe(2627, "06: PK (TenantId, ShiftRotationId, CrewCode), one offset per crew");

        foreach (var (offset, reason) in new[]
        {
            ("-1", "the offset is never negative"),
            ("366", "nor the length of the longest cycle: part 3e checks it against the N of its rotation (SUPUESTO 4 and 31)"),
        })
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CrewOf(rotation, "C", ("OffsetDays", offset))));
            exception.Number.ShouldBe(547, reason);
            exception.Message.ShouldContain("\"CK_ShiftRotationCrew_OffsetDays\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var orphan = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CrewOf(Guid.CreateVersion7(), "A")));
        orphan.Number.ShouldBe(547, "a crew of no rotation");
        orphan.Message.ShouldContain("\"FK_ShiftRotationCrew_ShiftRotation\"", Case.Sensitive);

        (await RetentionSchemaTests.CountAsync(connection, $"SELECT COUNT(*) FROM sched.ShiftRotationCrew WHERE ShiftRotationId = '{rotation}';")).ShouldBe(3);
    }

    [Fact]
    public async Task RN_040_an_override_is_one_per_worker_and_day_and_schedules_a_json_value_the_day_or_its_rest()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withSchedules: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var day = new DateOnly(2027, 2, 1);
        string NextDay() => (day = day.AddDays(1)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        foreach (var (overrides, reason) in new (Pair[] Overrides, string Reason)[]
        {
            ([], "rest: the JSON string \"Rest\", as a position of a rotation (SUPUESTO 32)"),
            ([("DefinitionJson", "N'{\"segments\":[{\"start\":\"07:00\",\"end\":\"15:00\"}],\"breaks\":[]}'")], "the segments and breaks of the day"),
            ([("IsHolidayWorkDesignation", "1"), ("ApprovedByUserId", $"'{Manager}'")], "a holiday designated to be worked (art. 75), approved"),
            ([("Reason", $"N'{new string('x', 200)}'")], "the length of 06"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, OverrideOf(Guid.CreateVersion7(), [("WorkdayDate", $"'{NextDay()}'"), .. overrides])))
                .ShouldBe(1, reason);
        }

        foreach (var (definition, reason) in new[] { ("N'Rest'", "not JSON: rest is the JSON string \"Rest\""), ("N''", ""), ("N'{'", "") })
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                connection, OverrideOf(Guid.CreateVersion7(), ("WorkdayDate", $"'{NextDay()}'"), ("DefinitionJson", definition))));
            exception.Number.ShouldBe(547, reason);
            exception.Message.ShouldContain("\"CK_ShiftOverride_DefinitionJson\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        (await AppendOnlyTests.ExecuteAsync(connection, OverrideOf(Guid.CreateVersion7()))).ShouldBe(1, "control: the override of January 6");
        (await AppendOnlyTests.ExecuteAsync(connection, OverrideOf(Guid.CreateVersion7(), ("EmployeeId", $"'{Guid.CreateVersion7()}'"))))
            .ShouldBe(1, "another worker on the same day");
        var twice = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, OverrideOf(Guid.CreateVersion7(), ("DefinitionJson", "N'{\"segments\":[]}'"))));
        twice.Number.ShouldBe(2601, "06: UQ (TenantId, EmployeeId, WorkdayDate), one override per worker and day (a second one is 409 in part 3f, PA-F2-003-5)");
        twice.Message.ShouldContain("'UQ_ShiftOverride_TenantId_EmployeeId_WorkdayDate'", Case.Sensitive);
    }

    [Fact]
    public async Task A_distribution_has_its_minutes_as_json_a_period_that_ends_after_it_starts_and_a_document_by_id_only()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withSchedules: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        foreach (var (overrides, reason) in new (Pair[] Overrides, string Reason)[]
        {
            ([], "without an end"),
            ([("ValidTo", "'2027-01-02'")], "a single day: the end is the first day it no longer covers"),
            ([("DailyMinutesJson", "N'[576, 576, 576, 576, 576, 0, 0]'")], "an array: its form is the one of part 3h (SUPUESTO 32)"),
            ([("DocumentAttachmentId", $"'{Guid.CreateVersion7()}'")], "an attachment of compl, by id only: another schema (06 §1.2; PA-F2-003-7, SUPUESTO 34)"),
            ([("LegalRiskAcknowledgedByUserId", $"'{Manager}'")], "the legal risk acknowledged (NRM-021)"),
            ([("Name", $"N'{new string('x', 200)}'")], "the length of 06"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, DistributionOf(Guid.CreateVersion7(), overrides))).ShouldBe(1, reason);
        }

        foreach (var (overrides, constraint, reason) in new (Pair[] Overrides, string Constraint, string Reason)[]
        {
            ([("DailyMinutesJson", "N'576'")], "CK_WorkWeekDistribution_DailyMinutesJson", "a number: the minutes of each day"),
            ([("DailyMinutesJson", "N'no'")], "CK_WorkWeekDistribution_DailyMinutesJson", "not JSON"),
            ([("DailyMinutesJson", "N''")], "CK_WorkWeekDistribution_DailyMinutesJson", ""),
            ([("ValidTo", "'2027-01-01'")], "CK_WorkWeekDistribution_Validity", "it ends the day it starts"),
            ([("ValidTo", "'2026-12-31'")], "CK_WorkWeekDistribution_Validity", "it ends before it starts"),
        })
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, DistributionOf(Guid.CreateVersion7(), overrides)));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }
    }

    [Fact]
    public async Task RN_040_an_assignment_names_only_a_rotation_or_a_distribution_that_exists_in_its_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withSchedules: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var rotation = Guid.CreateVersion7();
        var distribution = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RotationOf(rotation))).ShouldBe(1, "control");
        (await AppendOnlyTests.ExecuteAsync(connection, CrewOf(rotation, "A"))).ShouldBe(1, "control");
        (await AppendOnlyTests.ExecuteAsync(connection, DistributionOf(distribution))).ShouldBe(1, "control");

        (await AppendOnlyTests.ExecuteAsync(connection, AssignmentOf(
            Guid.CreateVersion7(), ("ShiftRotationId", $"'{rotation}'"), ("CrewCode", "'A'"), ("WorkWeekDistributionId", $"'{distribution}'"))))
            .ShouldBe(1, "a rotation with its crew and an agreement of distribution");
        (await AppendOnlyTests.ExecuteAsync(connection, AssignmentOf(Guid.CreateVersion7(), ("ShiftRotationId", $"'{rotation}'"), ("CrewCode", "'Z'"))))
            .ShouldBe(1, "06 gives the crew of an assignment no key: part 3e checks that the rotation has it (SUPUESTO 33)");

        foreach (var (overrides, constraint, reason) in new (Pair[] Overrides, string Constraint, string Reason)[]
        {
            ([("ShiftRotationId", $"'{Guid.CreateVersion7()}'")], "FK_ScheduleAssignment_ShiftRotation", "a rotation that does not exist"),
            ([("ShiftRotationId", $"'{rotation}'"), ("WorkWeekDistributionId", $"'{Guid.CreateVersion7()}'")], "FK_ScheduleAssignment_WorkWeekDistribution",
                "a distribution that does not exist"),
        })
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, AssignmentOf(Guid.CreateVersion7(), overrides)));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM sched.ShiftRotation WHERE Id = '{rotation}';"))).Number
            .ShouldBe(547, "NO ACTION: a rotation with crews and assignments stays");
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_of_a_rotation_only_its_name_and_status_change_and_its_crews_the_overrides_and_the_distributions_are_mutable_configuration()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withSchedules: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            var rotation = Guid.CreateVersion7();
            var change = Guid.CreateVersion7();
            var distribution = Guid.CreateVersion7();
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, RotationOf(rotation))).ShouldBe(1, $"control: {role} saves a rotation");
                (await AppendOnlyTests.ExecuteAsync(connection, CrewOf(rotation, "A"))).ShouldBe(1, $"control: {role} adds its crew");
                (await AppendOnlyTests.ExecuteAsync(connection, OverrideOf(change, ("EmployeeId", $"'{Guid.CreateVersion7()}'")))).ShouldBe(1, $"control: {role}");
                (await AppendOnlyTests.ExecuteAsync(connection, DistributionOf(distribution))).ShouldBe(1, $"control: {role}");

                // The PUT of 07 /shift-rotations (part 3e): the name and the status, with the stamps of who changed them.
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE sched.ShiftRotation SET Name = N'4x4 planta norte', Status = 'Inactive', UpdatedAtUtc = '2027-01-10T16:00:00',
                        UpdatedByUserId = '{Manager}'
                    WHERE Id = '{rotation}';
                    """)).ShouldBe(1, $"control: {role} renames and deactivates the rotation");

                foreach (var column in new[] { "Id", "TenantId", "CycleLengthDays", "AnchorDate", "PositionsJson", "CreatedAtUtc", "CreatedByUserId" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE sched.ShiftRotation SET {column} = {column};")))
                        .Number.ShouldBe(230, $"{role}: the cycle of a rotation is not a column the application may update (SUPUESTO 9 and 28): {column}");
                }

                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM sched.ShiftRotation WHERE Id = '{rotation}';")))
                    .Number.ShouldBe(229, $"{role}: a rotation is deactivated, never deleted");

                // 06 §5.1 classifies configuration as mutable: what parts 3e, 3f and 3h may change is theirs to decide (SUPUESTO 29 and 30).
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE sched.ShiftOverride SET Reason = N'Cambio de turno' WHERE Id = '{change}';"))
                    .ShouldBe(1, $"{role}: an override");
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE sched.WorkWeekDistribution SET ValidTo = '2027-07-01' WHERE Id = '{distribution}';"))
                    .ShouldBe(1, $"{role}: a distribution (07 PUT with If-Match)");
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE sched.ShiftRotationCrew SET OffsetDays = OffsetDays WHERE ShiftRotationId = '{rotation}';"))
                    .ShouldBe(1, $"{role}: a crew");
            }
        }

        // The owner of the database has every permission: the trigger keeps the cycle.
        foreach (var (assignment, reason) in new[]
        {
            ("PositionsJson = N'[\"Rest\",\"Rest\"]'", "the positions of a rotation never change: a new cycle is a new rotation (SUPUESTO 9)"),
            ("AnchorDate = '2027-01-05'", "nor its anchor"),
            ("CycleLengthDays = 3", "nor its length"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE sched.ShiftRotation SET {assignment};"))).Number
                .ShouldBe(51001, reason);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE sched.ShiftRotation SET Status = 'Active';")).ShouldBe(2, "control: the owner reactivates both");
        (await RetentionSchemaTests.CountAsync(connection, $"""
            SELECT COUNT(*) FROM sched.ShiftRotation
            WHERE Name = N'4x4 planta norte' AND CycleLengthDays = 2 AND AnchorDate = '2027-01-04' AND PositionsJson = N'{Positions}';
            """)).ShouldBe(2, "both cycles are still the ones they were saved with");
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_the_rotations_the_overrides_and_the_distributions_of_a_tenant_are_invisible_and_closed_to_another_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withSchedules: true);
        var rotation = Guid.CreateVersion7();
        var distribution = Guid.CreateVersion7();
        await using (var owner = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(owner, RotationOf(rotation))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(owner, CrewOf(rotation, "A"))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(owner, OverrideOf(Guid.CreateVersion7()))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(owner, DistributionOf(distribution))).ShouldBe(1, "control");
        }

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            foreach (var table in Tables)
            {
                (await RetentionSchemaTests.CountAsync(other, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: the filter predicate of TenantIsolation");
            }

            // @tenant is tenant A: the block predicate refuses a row of A written from B, even where its foreign key holds.
            foreach (var (statement, reason) in new[]
            {
                (RotationOf(Guid.CreateVersion7()), "a rotation"),
                (CrewOf(rotation, "B"), "a crew of the rotation of A"),
                (OverrideOf(Guid.CreateVersion7(), ("WorkdayDate", "'2027-01-07'")), "an override"),
                (DistributionOf(Guid.CreateVersion7()), "a distribution"),
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement))).Number
                    .ShouldBe(33504, $"the block predicate: {reason} of tenant A written from tenant B");
            }

            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE sched.ShiftRotation SET Name = N'Ajena';")).ShouldBe(0, "B renames no rotation of A");
            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE sched.ShiftOverride SET Reason = N'Ajena';")).ShouldBe(0, "B changes no override of A");
            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE sched.WorkWeekDistribution SET ValidTo = '2027-02-01';")).ShouldBe(0, "B ends no distribution of A");
            (await AppendOnlyTests.ExecuteAsync(other, "DELETE FROM sched.ShiftRotationCrew;")).ShouldBe(0, "B deletes no crew of A");
            (await AppendOnlyTests.ExecuteAsync(other, "DELETE FROM sched.ShiftOverride;")).ShouldBe(0, "B deletes no override of A");

            // A foreign key is checked without row-level security: a row of tenant B cannot hang from a row of tenant A, because the key includes the tenant.
            // B's own rotation lets the last row name only the distribution of A.
            var tenantB = $"'{TestDatabase.TenantB.Value}'";
            var own = Guid.CreateVersion7();
            (await AppendOnlyTests.ExecuteAsync(other, RotationOf(own, ("TenantId", tenantB)))).ShouldBe(1, "control: a rotation of B");
            foreach (var (statement, constraint) in new[]
            {
                (CrewOf(rotation, "B", ("TenantId", tenantB)), "FK_ShiftRotationCrew_ShiftRotation"),
                (AssignmentOf(Guid.CreateVersion7(), ("TenantId", tenantB), ("ShiftRotationId", $"'{rotation}'")), "FK_ScheduleAssignment_ShiftRotation"),
                (AssignmentOf(Guid.CreateVersion7(), ("TenantId", tenantB), ("ShiftRotationId", $"'{own}'"), ("WorkWeekDistributionId", $"'{distribution}'")),
                    "FK_ScheduleAssignment_WorkWeekDistribution"),
            })
            {
                var crossed = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement));
                crossed.Number.ShouldBe(547, constraint);
                crossed.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive);
            }
        }

        await using (var none = await database.OpenAsync())
        {
            foreach (var table in Tables)
            {
                (await RetentionSchemaTests.CountAsync(none, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: without SESSION_CONTEXT nothing is seen");
            }
        }

        await using var again = await database.OpenAsync(TestDatabase.TenantA);
        (await RetentionSchemaTests.CountAsync(again, $"""
            SELECT COUNT(*) FROM sched.ShiftRotation r JOIN sched.ShiftRotationCrew c ON c.TenantId = r.TenantId AND c.ShiftRotationId = r.Id
            WHERE r.Id = '{rotation}' AND r.Name = N'4x4 planta';
            """)).ShouldBe(1, "control: the rotation of A and its crew are still there unchanged");
        (await RetentionSchemaTests.CountAsync(again, "SELECT COUNT(*) FROM sched.ShiftOverride WHERE Reason IS NULL;")).ShouldBe(1, "control: and its override");
        (await RetentionSchemaTests.CountAsync(again, "SELECT COUNT(*) FROM sched.WorkWeekDistribution WHERE ValidTo IS NULL;")).ShouldBe(1, "control: and its distribution");
    }

    [Fact]
    public async Task EF_Core_writes_a_rotation_with_its_crews_an_override_and_a_distribution_for_the_tenant_of_the_scope_and_another_tenant_does_not_read_them()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withSchedules: true, configure: static services => services.AddTenantDbContext<SchedulingDbContext>(SchedulingModule.Schema));
        var rotation = new ShiftRotation
        {
            Id = Guid.CreateVersion7(),
            Name = "4x4 planta",
            CycleLengthDays = 2,
            AnchorDate = new DateOnly(2027, 1, 4),
            PositionsJson = Positions,
            Status = "Active",
            CreatedByUserId = UserId.From(Manager),
        };
        var change = new ShiftOverride
        {
            Id = Guid.CreateVersion7(),
            EmployeeId = Employee,
            WorkdayDate = new DateOnly(2027, 1, 6),
            DefinitionJson = "\"Rest\"",
            IsHolidayWorkDesignation = false,
            ApprovedByUserId = UserId.From(Manager),
            CreatedByUserId = UserId.From(Manager),
        };
        var distribution = new WorkWeekDistribution
        {
            Id = Guid.CreateVersion7(),
            EmployerId = Employer,
            Name = "Semana de 5 días",
            DailyMinutesJson = """{"Mon":576,"Tue":576,"Wed":576,"Thu":576,"Fri":576}""",
            ValidFrom = new DateOnly(2027, 1, 1),
            CreatedByUserId = UserId.From(Manager),
        };

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
            context.ShiftRotations.Add(rotation);
            context.ShiftRotationCrews.AddRange(
                new ShiftRotationCrew { ShiftRotationId = rotation.Id, CrewCode = "A", OffsetDays = 0 },
                new ShiftRotationCrew { ShiftRotationId = rotation.Id, CrewCode = "B", OffsetDays = 1 });
            context.ShiftOverrides.Add(change);
            context.WorkWeekDistributions.Add(distribution);
            await context.SaveChangesAsync(Token);
        }

        // The PUT of the rotation through EF Core: an UPDATE of its name and status alone, read back past its trigger.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
            var saved = await context.ShiftRotations.SingleAsync(Token);
            var version = saved.RowVersion;
            saved.Name = "4x4 planta norte";
            saved.Status = "Inactive";
            saved.UpdatedAtUtc = ChangedAt;
            saved.UpdatedByUserId = UserId.From(Manager);
            var agreed = await context.WorkWeekDistributions.SingleAsync(Token);
            agreed.ValidTo = new DateOnly(2027, 7, 1);
            await context.SaveChangesAsync(Token);
            saved.RowVersion.ShouldNotBe(version, "the new row version, read back past the trigger");
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
            var stored = await context.ShiftRotations.AsNoTracking().SingleAsync(Token);
            (stored.TenantId, stored.Name, stored.Status, stored.CycleLengthDays, stored.PositionsJson, stored.UpdatedAtUtc)
                .ShouldBe((TestDatabase.TenantA, "4x4 planta norte", "Inactive", (short)2, Positions, (DateTime?)ChangedAt));
            (await context.ShiftRotationCrews.AsNoTracking().ToListAsync(Token)).Select(static crew => $"{crew.TenantId.Value}:{crew.CrewCode}:{crew.OffsetDays}")
                .ShouldBe([$"{TestDatabase.TenantA.Value}:A:0", $"{TestDatabase.TenantA.Value}:B:1"], ignoreOrder: true, "the tenant of the scope, stamped on each crew");
            var day = await context.ShiftOverrides.AsNoTracking().SingleAsync(Token);
            (day.TenantId, day.EmployeeId, day.WorkdayDate, day.DefinitionJson, day.Reason).ShouldBe((TestDatabase.TenantA, Employee, new DateOnly(2027, 1, 6), "\"Rest\"", (string?)null));
            var agreement = await context.WorkWeekDistributions.AsNoTracking().SingleAsync(Token);
            (agreement.TenantId, agreement.ValidTo, agreement.DocumentAttachmentId).ShouldBe((TestDatabase.TenantA, (DateOnly?)new DateOnly(2027, 7, 1), (Guid?)null));
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
            (await context.ShiftRotations.CountAsync(Token)).ShouldBe(0, "the global filter and row-level security");
            (await context.ShiftOverrides.CountAsync(Token)).ShouldBe(0, "the global filter and row-level security");
            (await context.ShiftRotationCrews.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(Token))
                .ShouldBe(0, "without the global filter, row-level security alone");
            (await context.WorkWeekDistributions.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(Token))
                .ShouldBe(0, "without the global filter, row-level security alone");
        }
    }

    // An active rotation of two days of tenant A (@tenant, which AppendOnlyTests.ExecuteAsync binds), anchored on Monday, January 4, 2027. Each override
    // replaces the value of a column.
    private static string RotationOf(Guid id, params Pair[] overrides) => Insert(
        "ShiftRotation",
        [
            ("Id", $"'{id}'"), ("TenantId", "@tenant"), ("Name", "N'4x4 planta'"), ("CycleLengthDays", "2"), ("AnchorDate", "'2027-01-04'"),
            ("PositionsJson", $"N'{Positions}'"), ("Status", "'Active'"),
        ],
        overrides);

    private static string CrewOf(Guid rotation, string code, params Pair[] overrides) => Insert(
        "ShiftRotationCrew", [("TenantId", "@tenant"), ("ShiftRotationId", $"'{rotation}'"), ("CrewCode", $"'{code}'"), ("OffsetDays", "0")], overrides);

    // Rest for a worker on Wednesday, January 6, 2027, without a reason.
    private static string OverrideOf(Guid id, params Pair[] overrides) => Insert(
        "ShiftOverride",
        [
            ("Id", $"'{id}'"), ("TenantId", "@tenant"), ("EmployeeId", $"'{Employee}'"), ("WorkdayDate", "'2027-01-06'"), ("DefinitionJson", "N'\"Rest\"'"),
            ("IsHolidayWorkDesignation", "0"), ("Reason", "NULL"), ("ApprovedByUserId", "NULL"),
        ],
        overrides);

    // Five days of 9 h 36 min of an employer from January 1, 2027, without an end, a document or an acknowledged risk.
    private static string DistributionOf(Guid id, params Pair[] overrides) => Insert(
        "WorkWeekDistribution",
        [
            ("Id", $"'{id}'"), ("TenantId", "@tenant"), ("EmployerId", $"'{Employer}'"), ("Name", "N'Semana de 5 días'"),
            ("DailyMinutesJson", "N'{\"Mon\":576,\"Tue\":576,\"Wed\":576,\"Thu\":576,\"Fri\":576}'"), ("DocumentAttachmentId", "NULL"),
            ("LegalRiskAcknowledgedByUserId", "NULL"), ("ValidFrom", "'2027-01-01'"), ("ValidTo", "NULL"),
        ],
        overrides);

    // An assignment to the whole tenant from Monday, January 4, 2027, of nothing yet: each test names its rotation (CK_ScheduleAssignment_Schedule).
    private static string AssignmentOf(Guid id, params Pair[] overrides) => Insert(
        "ScheduleAssignment",
        [
            ("Id", $"'{id}'"), ("TenantId", "@tenant"), ("TargetType", "'Tenant'"), ("TargetId", "NULL"), ("WorkScheduleId", "NULL"), ("ShiftRotationId", "NULL"),
            ("CrewCode", "NULL"), ("WorkWeekDistributionId", "NULL"), ("ValidFrom", "'2027-01-04'"), ("ValidTo", "NULL"),
        ],
        overrides);

    // An INSERT of one row into a table of sched: its defaults, with the overrides replacing or adding columns.
    private static string Insert(string table, Pair[] defaults, Pair[] overrides)
    {
        var values = defaults.ToDictionary(static pair => pair.Column, static pair => pair.Value, StringComparer.Ordinal);
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO sched.{table} ({string.Join(", ", values.Keys.Select(static column => $"[{column}]"))}) VALUES ({string.Join(", ", values.Values)});";
    }
}
