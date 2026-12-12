using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The schema <c>rep</c> as the migrator leaves it (06 §3.11, BLK-F1-017 part 17f-1): the daily fact of each worker (<c>rep.DailyEmployeeFact</c>) with
/// the measures of the core, dense (a date without workdays has its row, 04 S-01), with the values of its domain and the arithmetic of RN-026; a
/// projection for the application (06 §5.1), isolated by tenant (06 §4.1).
/// </summary>
public sealed class ReportingSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Employee = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_031_a_daily_fact_keeps_the_values_of_its_domain_its_minutes_and_its_flags_with_or_without_workdays()
    {
        // Reporting spells the values of Scheduling, whose contracts it does not consume (05 §3.4): both lists are the same.
        ReportingVocabulary.DayKinds.ShouldBe(Enum.GetNames<DayKind>());
        ReportingVocabulary.WorkModes.ShouldBe(Enum.GetNames<DayMode>());
        ReportingVocabulary.WorkdayTypes.ShouldBe(Enum.GetNames<WorkdayType>());

        await using var database = await TestDatabase.CreateAsync(sql, withReporting: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        var day = 1;
        foreach (var kind in ReportingVocabulary.DayKinds)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("DayKind", $"'{kind}'")))).ShouldBe(1, kind);
        }

        foreach (var mode in ReportingVocabulary.WorkModes)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("EffectiveWorkMode", $"'{mode}'")))).ShouldBe(1, mode);
        }

        foreach (var type in ReportingVocabulary.WorkdayTypes)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("WorkdayType", $"'{type}'"), ("ActualWorkdayType", $"'{type}'")))).ShouldBe(1, type);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, Rest))).ShouldBe(1, "a rest day without workdays: the dense row (04 S-01)");
        (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, [.. Rest, ("DayKind", "'Holiday'"), ("IsHoliday", "1"), ("IsCorrected", "1"), ("IsPostClose", "1")])))
            .ShouldBe(1, "a holiday left without workdays by a correction after the close (RN-162, RN-224)");
        (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("WorkdayCount", "2"), ("GrossMinutes", "600"), ("EffectiveMinutes", "540"))))
            .ShouldBe(1, "a double shift adds its two workdays in one row (RN-005, 04 §2.2)");
        (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("IsOpen", "1"), ("IsIncomplete", "1"), ("MissingPunchOpenCount", "1"))))
            .ShouldBe(1, "an open workday with a missing punch");
        (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("IsProvisional", "1"), ("ProvisionalMinutes", "480"), ("DisputedMinutes", "480"))))
            .ShouldBe(1, "a day wholly provisional and disputed");
        (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("DayKind", "'Holiday'"), ("IsHoliday", "1"), ("DesignatedToWork", "1"), ("DepartmentId", "NULL"))))
            .ShouldBe(1, "a holiday designated to work, without department");

        foreach (var (statement, constraints, reason) in (IEnumerable<(string, string[], string)>)[
            (Fact(100, ("FactVersion", "0")), ["CK_DailyEmployeeFact_FactVersion"], ""),
            (Fact(101, ("DayKind", "'Vacation'")), ["CK_DailyEmployeeFact_DayKind"], ""),
            (Fact(102, ("DayKind", "'workday'")), ["CK_DailyEmployeeFact_DayKind"], "case-sensitive"),
            (Fact(103, ("EffectiveWorkMode", "'Hybrid'")), ["CK_DailyEmployeeFact_EffectiveWorkMode"], "a hybrid mode is resolved each day (RN-140)"),
            (Fact(104, ("WorkdayType", "'Split'")), ["CK_DailyEmployeeFact_WorkdayType"], ""),
            (Fact(105, ("ActualWorkdayType", "'night'")), ["CK_DailyEmployeeFact_ActualWorkdayType"], "case-sensitive"),
            (Fact(106, ("ScheduledMinutes", "-1")), ["CK_DailyEmployeeFact_Minutes"], ""),
            (Fact(107, ("DisputedMinutes", "-1")), ["CK_DailyEmployeeFact_Minutes"], ""),
            (Fact(108, ("EffectiveMinutes", "541")), ["CK_DailyEmployeeFact_EffectiveMinutes"], "W_d over what was worked (RN-026)"),
            (Fact(109, ("ProvisionalMinutes", "481")), ["CK_DailyEmployeeFact_ProvisionalMinutes"], "provisional beyond W_d (RN-030)"),
            (Fact(110, ("DisputedMinutes", "481")), ["CK_DailyEmployeeFact_ProvisionalMinutes"], "disputed beyond W_d (RN-162)"),
            (Fact(111, ("DesignatedToWork", "1")), ["CK_DailyEmployeeFact_DesignatedToWork"], "designated on a day that is not a holiday"),
            (Fact(112, ("WorkdayCount", "-1")), ["CK_DailyEmployeeFact_Counts", "CK_DailyEmployeeFact_Workdays"], "a negative count; CK_DailyEmployeeFact_Workdays also rejects it, since neither of its branches accepts fewer than 0 workdays"),
            (Fact(113, ("MissingPunchOpenCount", "-1")), ["CK_DailyEmployeeFact_Counts"], ""),
            (Fact(114, ("CalculationVersion", "0")), ["CK_DailyEmployeeFact_CalculationVersion"], ""),
            (Fact(115, ("CalculationVersion", "NULL")), ["CK_DailyEmployeeFact_Workdays"], "workdays without the version that calculated them"),
            (Fact(116, ("WorkdayType", "NULL")), ["CK_DailyEmployeeFact_Workdays"], "workdays without their classification"),
            (Fact(117, ("WorkdayCount", "0")), ["CK_DailyEmployeeFact_Workdays"], "a version without workdays"),
            (Fact(118, [.. Rest, ("GrossMinutes", "60")]), ["CK_DailyEmployeeFact_Workdays"], "time worked without workdays"),
            (Fact(119, [.. Rest, ("IsOpen", "1")]), ["CK_DailyEmployeeFact_Workdays"], "open without workdays"),
            (Fact(120, [.. Rest, ("MissingPunchOpenCount", "1")]), ["CK_DailyEmployeeFact_Workdays"], "a missing punch without workdays"),
            (Fact(121, [.. Rest, ("RuleSetVersion", "'test'")]), ["CK_DailyEmployeeFact_Workdays"], "a set of rules without workdays"),
        ])
        {
            // SQL Server names the CHECK constraint that rejected the row (error 547): the row must break the one it is there for, not just any.
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(547, $"{string.Join(" or ", constraints)}: {reason}");
            constraints.ShouldContain(name => exception.Message.Contains($"\"{name}\"", StringComparison.Ordinal), $"{reason}; SQL Server said: {exception.Message}");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Fact(1)))).Number
            .ShouldBe(2627, "PK_DailyEmployeeFact: one row per worker and date");

        // 06 ENT-DailyEmployeeFact: clustered by tenant, date and worker; unique by tenant, worker and date (the upsert of a date).
        (await KeyColumnsAsync(connection, "PK_DailyEmployeeFact")).ShouldBe("CLUSTERED,1:TenantId,WorkdayDate,EmployeeId");
        (await KeyColumnsAsync(connection, "IX_DailyEmployeeFact_TenantId_EmployeeId_WorkdayDate")).ShouldBe("NONCLUSTERED,1:TenantId,EmployeeId,WorkdayDate");
    }

    [Fact]
    public async Task RN_168_the_columns_of_part_32b_3_are_null_on_a_row_written_before_and_keep_their_domain_and_their_counts_when_present()
    {
        // Reporting spells the values that Attendance gives (05 §3.4); the standing of the agreement is the one of Compliance, which reaches it through
        // Attendance (S10): the three lists are the same.
        ReportingVocabulary.ScheduleKinds.ShouldBe([AttendanceDays.Fixed, AttendanceDays.Rotating, AttendanceDays.Flexible, AttendanceDays.None]);
        ReportingVocabulary.AgreementStatuses.ShouldBe(Enum.GetNames<AgreementStatus>(), ignoreOrder: true);

        await using var database = await TestDatabase.CreateAsync(sql, withReporting: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        (await AppendOnlyTests.ExecuteAsync(connection, Fact(1))).ShouldBe(1, "a row without the new columns: the one written before the migration (S18)");
        var day = 2;
        foreach (var kind in ReportingVocabulary.ScheduleKinds)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("ScheduleKind", $"'{kind}'")))).ShouldBe(1, kind);
        }

        foreach (var status in ReportingVocabulary.AgreementStatuses)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("AgreementStatus", $"'{status}'")))).ShouldBe(1, status);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, Full))).ShouldBe(1, "a row with every new column");
        (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, [.. Rest, .. Counts(0, 0, 0, 0, 0, 0), ("ScheduleKind", "'None'")])))
            .ShouldBe(1, "a date without workdays nor punches counts 0, not null (S2)");
        (await AppendOnlyTests.ExecuteAsync(
            connection, Fact(day++, ("ShiftStartLocalMinute", "0"), ("ExpectedStartUtc", "'2027-03-01T06:00:00'"), ("ExpectedStartLocalMinute", "0"))))
            .ShouldBe(1, "midnight");
        (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("ShiftStartLocalMinute", "1439"))))
            .ShouldBe(1, "the last minute of the day, with a shift and no expected start");
        (await AppendOnlyTests.ExecuteAsync(connection, Fact(day++, ("AgreementStatus", "'PendingReacceptance'"), ("AgreementVersion", "2"))))
            .ShouldBe(1, "tied to the version accepted before");

        foreach (var (statement, constraint, reason) in (IEnumerable<(string, string, string)>)[
            (Fact(100, ("ScheduleKind", "'Rotation'")), "CK_DailyEmployeeFact_ScheduleKind", "the length of the column, not a kind of 04"),
            (Fact(101, ("ScheduleKind", "'fixed'")), "CK_DailyEmployeeFact_ScheduleKind", "case-sensitive"),
            (Fact(102, ("AgreementStatus", "'Pending'")), "CK_DailyEmployeeFact_AgreementStatus", ""),
            (Fact(103, ("AgreementStatus", "'accepted'")), "CK_DailyEmployeeFact_AgreementStatus", "case-sensitive"),
            (Fact(104, ("ShiftStartLocalMinute", "1440")), "CK_DailyEmployeeFact_LocalMinutes", "a minute of the next day"),
            (Fact(105, ("ShiftStartLocalMinute", "-1")), "CK_DailyEmployeeFact_LocalMinutes", ""),
            (Fact(106, ("ExpectedStartUtc", "'2027-03-01T06:00:00'"), ("ExpectedStartLocalMinute", "1440")), "CK_DailyEmployeeFact_LocalMinutes", ""),
            (Fact(107, ("ExpectedStartUtc", "'2027-03-01T15:00:00'")), "CK_DailyEmployeeFact_ExpectedStart", "the instant without its local minute"),
            (Fact(108, ("ExpectedStartLocalMinute", "540")), "CK_DailyEmployeeFact_ExpectedStart", "the local minute without its instant"),
            (Fact(109, ("RegistrationGraceMinutes", "-1")), "CK_DailyEmployeeFact_RegistrationGraceMinutes", ""),
            (Fact(110, ("AgreementVersion", "3")), "CK_DailyEmployeeFact_AgreementVersion", "a version without the standing that ties it"),
            (Fact(111, ("AgreementStatus", "'Accepted'"), ("AgreementVersion", "0")), "CK_DailyEmployeeFact_AgreementVersion", "versions start at 1"),
            (Fact(112, ("PunchCount", "2")), "CK_DailyEmployeeFact_PunchCounts", "a total without its parts: every count or none"),
            (Fact(113, Counts(2, -1, 2, 0, 1, 0)), "CK_DailyEmployeeFact_PunchCounts", "a negative count"),
            (Fact(114, Counts(2, 1, 1, 0, 1, 0)), "CK_DailyEmployeeFact_PunchCounts", "the statuses in force add more than the punches (RN-180)"),
            (Fact(115, Counts(2, 2, 0, 3, 0, 0)), "CK_DailyEmployeeFact_PunchCounts", "more punches born under review than punches"),
            (Fact(116, Counts(2, 2, 0, 0, 0, 3)), "CK_DailyEmployeeFact_PunchCounts", "more punches added by a correction than punches"),
        ])
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        // The kinds of 06 ENT-WorkSchedule that are not of 04 (WeeklyVariable, Unscheduled) do not even fit the column: Attendance maps them (AttendanceDays).
        foreach (var kind in (string[])["WeeklyVariable", "Unscheduled"])
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Fact(120, ("ScheduleKind", $"'{kind}'"))));
            exception.Number.ShouldBe(2628, $"{kind}: longer than varchar(8)");
        }
    }

    /// <summary>Every column of part 32b-3 on a closed workday of a fixed schedule at 09:00 in Mexico City, with an accepted agreement.</summary>
    private static readonly (string Column, string Value)[] Full =
    [
        ("ManagerEmployeeId", "'0199c000-0000-7000-8000-0000000000e2'"), ("ScheduleKind", "'Fixed'"), ("ScheduleTemplateId", "'0199c000-0000-7000-8000-0000000000d1'"),
        ("ShiftStartLocalMinute", "540"), ("ExpectedStartUtc", "'2027-03-01T15:00:00'"), ("ExpectedStartLocalMinute", "540"), ("RegistrationGraceMinutes", "10"),
        ("AgreementStatus", "'Accepted'"), ("AgreementVersion", "3"), ("NoAgreement", "0"), .. Counts(3, 1, 1, 1, 1, 1),
    ];

    // The punches of a date: the total, valid, under review, born under review, invalidated and added by a correction (04 §2.2).
    private static (string Column, string Value)[] Counts(int total, int valid, int underReview, int initialUnderReview, int invalidated, int byCorrection) =>
    [
        ("PunchCount", $"{total}"), ("PunchValidCount", $"{valid}"), ("PunchUnderReviewCount", $"{underReview}"),
        ("PunchInitialUnderReviewCount", $"{initialUnderReview}"), ("PunchInvalidatedCount", $"{invalidated}"), ("PunchByCorrectionCount", $"{byCorrection}"),
    ];

    [Fact]
    public async Task SEC_002_the_daily_facts_of_a_tenant_are_invisible_and_closed_to_another()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withReporting: true);
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Fact(1))).ShouldBe(1, "control");
        }

        await using var other = await database.OpenAsync(TestDatabase.TenantB);
        (await ScalarAsync(other, "SELECT COUNT(*) FROM rep.DailyEmployeeFact;")).ShouldBe(0, "the filter predicate of TenantIsolation");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, Fact(2)))).Number
            .ShouldBe(33504, "the block predicate: a row of tenant A written from tenant B");

        // The application rewrites and deletes the fact (SEC_005 below), so neither may reach a row of another tenant: tenant B changes and deletes nothing
        // of A, and A cannot move its row to B.
        await using var owner = await database.OpenAsync(TestDatabase.TenantA);
        (await AppendOnlyTests.ExecuteAsync(other, "UPDATE rep.DailyEmployeeFact SET FactVersion = FactVersion + 1;")).ShouldBe(0, "an update from tenant B");
        (await AppendOnlyTests.ExecuteAsync(other, "DELETE FROM rep.DailyEmployeeFact;")).ShouldBe(0, "a delete from tenant B");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(owner, $"UPDATE rep.DailyEmployeeFact SET TenantId = '{TestDatabase.TenantB.Value}';")))
            .Number.ShouldBe(33504, "the block predicate after update, a row moved to another tenant");
        (await ScalarAsync(owner, "SELECT COUNT(*) FROM rep.DailyEmployeeFact WHERE FactVersion = 1;")).ShouldBe(1, "control, the row of A is still there unchanged");
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_the_application_rebuilds_the_daily_fact_with_full_DML()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withReporting: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Fact(1))).ShouldBe(1);

            // Projection (06 §5.1, 04 §2.7): each change of the attendance of the date rewrites the row with FactVersion + 1, and a date that leaves the
            // labour relation loses its row.
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE rep.DailyEmployeeFact SET FactVersion = FactVersion + 1, EffectiveMinutes = 470;")).ShouldBe(1);
            (await AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM rep.DailyEmployeeFact;")).ShouldBe(1);
        }
    }

    /// <summary>The columns that leave a date without workdays: a rest day of 0 scheduled minutes.</summary>
    private static readonly (string Column, string Value)[] Rest =
    [
        ("DayKind", "'RestDay'"), ("ScheduledMinutes", "0"), ("WorkdayCount", "0"), ("CalculationVersion", "NULL"), ("RuleSetVersion", "NULL"),
        ("WorkdayType", "NULL"), ("ActualWorkdayType", "NULL"), ("GrossMinutes", "0"), ("NonComputableBreakMinutes", "0"), ("EffectiveMinutes", "0"),
    ];

    // A closed workday of 8 h on March 2027 in Mexico City (9 h worked with 1 h of meal not counted), on the day of the month that <paramref name="day"/>
    // gives from March 1 (beyond 31 it runs into April and on); @tenant is TestDatabase.TenantA (AppendOnlyTests.ExecuteAsync binds it). Each override
    // replaces the value of a column.
    private static string Fact(int day, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["TenantId"] = "@tenant",
            ["EmployeeId"] = $"'{Employee}'",
            ["WorkdayDate"] = $"DATEADD(day, {day - 1}, '2027-03-01')",
            ["FactVersion"] = "1",
            ["CalculationVersion"] = "1",
            ["RuleSetVersion"] = "'test'",
            ["UpdatedAtUtc"] = "'2027-03-11T00:05:00'",
            ["EmployerId"] = "'0199c000-0000-7000-8000-0000000000a1'",
            ["WorkSiteId"] = "'0199c000-0000-7000-8000-0000000000b1'",
            ["DepartmentId"] = "'0199c000-0000-7000-8000-0000000000c1'",
            ["DayKind"] = "'Workday'",
            ["IsHoliday"] = "0",
            ["DesignatedToWork"] = "0",
            ["WorkdayType"] = "'Day'",
            ["ActualWorkdayType"] = "'Day'",
            ["ReferenceTimeZone"] = "'America/Mexico_City'",
            ["EffectiveWorkMode"] = "'OnSite'",
            ["ScheduledMinutes"] = "480",
            ["GrossMinutes"] = "540",
            ["ComputableBreakMinutes"] = "0",
            ["NonComputableBreakMinutes"] = "60",
            ["EarlyArrivalExcludedMinutes"] = "0",
            ["EffectiveMinutes"] = "480",
            ["ProvisionalMinutes"] = "0",
            ["DisputedMinutes"] = "0",
            ["IsOpen"] = "0",
            ["IsIncomplete"] = "0",
            ["IsProvisional"] = "0",
            ["IsCorrected"] = "0",
            ["IsDisputed"] = "0",
            ["IsPostClose"] = "0",
            ["WorkdayCount"] = "1",
            ["MissingPunchOpenCount"] = "0",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO rep.DailyEmployeeFact ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    // The type of the index, whether it is unique (1) or not (0) and its key columns in order.
    private static async Task<string> KeyColumnsAsync(SqlConnection connection, string index)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.type_desc COLLATE DATABASE_DEFAULT + ',' + CAST(i.is_unique AS varchar(1)) + ':'
                + STRING_AGG(c.name COLLATE DATABASE_DEFAULT, ',') WITHIN GROUP (ORDER BY ic.key_ordinal)
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID('rep.DailyEmployeeFact') AND i.name = @index
            GROUP BY i.type_desc, i.is_unique;
            """;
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
