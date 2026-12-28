using Jornada.IntegrationTests.Support;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The schema <c>att</c> as the migrator leaves it (06 §3.7, BLK-F1-017 part 17b): the calculated workdays (<c>att.WorkdayRecord</c>) with the values of
/// their domain and the arithmetic of RN-026, the queue of their recalculation (<c>att.RecalcQueue</c>, one row per worker and date) and the missing punches
/// (<c>att.MissingPunch</c>); the three are projections for the application (06 §5.1) and every row is isolated by tenant (06 §4.1).
/// </summary>
public sealed class AttendanceSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Employee = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_031_a_workday_keeps_the_values_of_its_domain_its_flags_and_its_minutes()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        // Every value of the enumerations of the contracts passes: the CHECKs are built from them, and a value missing from a CHECK would fail a save.
        var ordinal = 1;
        foreach (var kind in Enum.GetNames<DayKind>())
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Workday(ordinal++, ("DayKind", $"'{kind}'")))).ShouldBe(1, kind);
        }

        foreach (var mode in Enum.GetNames<DayMode>())
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Workday(ordinal++, ("WorkMode", $"'{mode}'")))).ShouldBe(1, mode);
        }

        foreach (var type in Enum.GetNames<WorkdayType>())
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Workday(ordinal++, ("WorkdayType", $"'{type}'"), ("ActualWorkdayType", $"'{type}'")))).ShouldBe(1, type);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, Workday(ordinal++, ("IsHoliday", "1"), ("IsDesignatedToWork", "1"), ("DayKind", "'Holiday'"))))
            .ShouldBe(1, "a holiday designated to work");
        (await AppendOnlyTests.ExecuteAsync(connection, Workday(ordinal++, ("IsOpen", "1"), ("LastClockOutUtc", "NULL")))).ShouldBe(1, "an open workday");
        (await AppendOnlyTests.ExecuteAsync(connection, Workday(ordinal++, ("ProvisionalMinutes", "480"), ("DisputedMinutes", "480"))))
            .ShouldBe(1, "a workday wholly provisional and disputed");
        (await ScalarAsync(connection, $"SELECT COUNT(*) FROM att.WorkdayRecord WHERE LateMinutes = 0 AND OrdinaryMinutes = 0 AND HolidayWorkMinutes = 0;"))
            .ShouldBe(ordinal - 1, "the minutes that later blocks calculate are zero by default");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.WorkdayRecord WHERE UnclassifiedBreakMinutes IS NULL AND IsUnclassifiedBreakPending = 0;"))
            .ShouldBe(ordinal - 1, "a row written without them, as the code of the previous version writes it: unknown minutes and no cause (expand)");
        (await AppendOnlyTests.ExecuteAsync(connection, Workday(ordinal++, ("UnclassifiedBreakMinutes", "0")))).ShouldBe(1, "none, known");
        (await AppendOnlyTests.ExecuteAsync(connection, Workday(ordinal++, ("UnclassifiedBreakMinutes", "30"), ("IsUnclassifiedBreakPending", "1"), ("IsProvisional", "1"))))
            .ShouldBe(1, "a break without its type pending classification (RN-026)");

        foreach (var (statement, constraint) in (IEnumerable<(string, string)>)[
            (Workday(100, ("Ordinal", "0")), "CK_WorkdayRecord_Ordinal"),
            (Workday(101, ("WorkMode", "'Hybrid'")), "CK_WorkdayRecord_WorkMode: a hybrid mode is resolved each day (RN-140)"),
            (Workday(102, ("WorkMode", "'onsite'")), "CK_WorkdayRecord_WorkMode, case-sensitive"),
            (Workday(103, ("DayKind", "'Vacation'")), "CK_WorkdayRecord_DayKind"),
            (Workday(104, ("WorkdayType", "'Split'")), "CK_WorkdayRecord_WorkdayType"),
            (Workday(105, ("ActualWorkdayType", "'night'")), "CK_WorkdayRecord_ActualWorkdayType, case-sensitive"),
            (Workday(106, ("LateMinutes", "-1")), "CK_WorkdayRecord_Minutes"),
            (Workday(107, ("ScheduledMinutes", "-1")), "CK_WorkdayRecord_Minutes"),
            (Workday(108, ("EffectiveMinutes", "541")), "CK_WorkdayRecord_EffectiveMinutes: W_d over what was worked (RN-026)"),
            (Workday(109, ("ProvisionalMinutes", "481")), "CK_WorkdayRecord_ProvisionalMinutes: provisional beyond W_d (RN-030)"),
            (Workday(110, ("DisputedMinutes", "481")), "CK_WorkdayRecord_ProvisionalMinutes: disputed beyond W_d (RN-162)"),
            (Workday(111, ("IsOpen", "1"), ("FirstClockInUtc", "NULL"), ("LastClockOutUtc", "NULL")), "CK_WorkdayRecord_Open: open without an entry (RN-005)"),
            (Workday(112, ("IsDesignatedToWork", "1")), "CK_WorkdayRecord_DesignatedToWork: designated on a day that is not a holiday"),
            (Workday(113, ("SegmentsJson", "N'['")), "CK_WorkdayRecord_SegmentsJson"),
            (Workday(114, ("CalendarSplitJson", "N'not json'")), "CK_WorkdayRecord_CalendarSplitJson"),
            (Workday(115, ("PolicyVersionsJson", "N''")), "CK_WorkdayRecord_PolicyVersionsJson"),
            (Workday(116, ("CalculationVersion", "0")), "CK_WorkdayRecord_CalculationVersion"),
            (Workday(117, ("Revision", "0")), "CK_WorkdayRecord_Revision"),
            (Workday(118, ("UnclassifiedBreakMinutes", "-1")), "CK_WorkdayRecord_UnclassifiedBreakMinutes"),
        ])
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(547, constraint);
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Workday(1)))).Number
            .ShouldBe(2627, "PK_WorkdayRecord: one row per worker, date and ordinal");
    }

    [Fact]
    public async Task RN_223_the_queue_coalesces_a_worker_and_a_date_and_a_missing_punch_keeps_its_type_and_its_status()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        (await AppendOnlyTests.ExecuteAsync(connection, Queued("2027-03-10"))).ShouldBe(1, "control");
        (await AppendOnlyTests.ExecuteAsync(connection, Queued("2027-03-11"))).ShouldBe(1, "another date of the same worker");
        (await ScalarAsync(connection, "SELECT SUM(CAST(Attempts AS int)) FROM att.RecalcQueue;")).ShouldBe(0, "no attempts by default");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Queued("2027-03-10")))).Number
            .ShouldBe(2627, "PK_RecalcQueue: the changes of a worker and a date coalesce into one row (05 §11.2)");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Queued("2027-03-12", attempts: "-1")))).Number
            .ShouldBe(547, "CK_RecalcQueue_Attempts");

        foreach (var type in Enum.GetNames<PunchTypeCode>())
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Missing(type, "'Open'"))).ShouldBe(1, type);
        }

        foreach (var status in new[] { "ResolvedByPunch", "ResolvedByCorrection" })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Missing("ClockOut", $"'{status}'"))).ShouldBe(1, status);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, Missing("ClockOut", "DEFAULT"))).ShouldBe(1, "control");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.MissingPunch WHERE Status = 'Open';"))
            .ShouldBe(Enum.GetNames<PunchTypeCode>().Length + 1, "a missing punch stands until something resolves it");

        foreach (var (statement, constraint) in (IEnumerable<(string, string)>)[
            (Missing("Clockout", "'Open'"), "CK_MissingPunch_MissingType, case-sensitive"),
            (Missing("Lunch", "'Open'"), "CK_MissingPunch_MissingType"),
            (Missing("ClockOut", "'Escalated'"), "CK_MissingPunch_Status: the escalation is a date, not a status"),
            (Missing("ClockOut", "'open'"), "CK_MissingPunch_Status, case-sensitive"),
        ])
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(547, constraint);
        }
    }

    [Fact]
    public async Task RN_025_the_occurrence_of_a_missing_punch_stays_nullable_until_its_contract_and_the_open_and_escalated_rows_have_their_indexes()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        // Expand only (06 §9): the code of the previous version leaves it NULL while both run, so the NOT NULL comes in a later contract.
        (await TextAsync(connection, """
            SELECT CONCAT(TYPE_NAME(system_type_id), ',', is_nullable) FROM sys.columns
            WHERE object_id = OBJECT_ID('att.MissingPunch') AND name = 'OccurrenceId';
            """, "")).ShouldBe("uniqueidentifier,1");

        // 06 ENT-MissingPunch: the open rows by their detection, and the pages of the reconciliation of RN-025 over (EscalatedAtUtc, OccurrenceId).
        (await IndexAsync(connection, "IX_MissingPunch_Open")).ShouldBe("TenantId,Status,DetectedAtUtc WHERE ([Status]='Open')");
        (await IndexAsync(connection, "IX_MissingPunch_Escalated"))
            .ShouldBe("TenantId,EscalatedAtUtc,OccurrenceId WHERE ([Status]='Open' AND [EscalatedAtUtc] IS NOT NULL)");

        // Transitional (SUPUESTO of part 17d-3a): the rows the backfill of the migrator still has to fill; it goes with the NOT NULL.
        (await IndexAsync(connection, "IX_MissingPunch_WithoutOccurrence")).ShouldBe("TenantId WHERE ([OccurrenceId] IS NULL)");
    }

    [Fact]
    public async Task SEC_002_the_workdays_the_queue_and_the_missing_punches_of_a_tenant_are_invisible_and_closed_to_another()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Workday(1))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, Queued("2027-03-10"))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, Missing("ClockOut", "'Open'"))).ShouldBe(1, "control");
        }

        await using var other = await database.OpenAsync(TestDatabase.TenantB);
        foreach (var table in new[] { "att.WorkdayRecord", "att.RecalcQueue", "att.MissingPunch" })
        {
            (await ScalarAsync(other, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: the filter predicate of TenantIsolation");
        }

        foreach (var statement in new[] { Workday(2), Queued("2027-03-11"), Missing("ClockIn", "'Open'") })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement))).Number
                .ShouldBe(33504, $"the block predicate: a row of tenant A written from tenant B ({statement[..40]})");
        }

        // The application updates and deletes these projections (SEC_005 below), so neither may reach a row of another tenant: tenant B changes and deletes
        // nothing of A, and A cannot move its row to B.
        await using var owner = await database.OpenAsync(TestDatabase.TenantA);
        foreach (var table in new[] { "att.WorkdayRecord", "att.RecalcQueue", "att.MissingPunch" })
        {
            (await AppendOnlyTests.ExecuteAsync(other, $"UPDATE {table} SET TenantId = TenantId;")).ShouldBe(0, $"{table}: an update from tenant B");
            (await AppendOnlyTests.ExecuteAsync(other, $"DELETE FROM {table};")).ShouldBe(0, $"{table}: a delete from tenant B");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(owner, $"UPDATE {table} SET TenantId = '{TestDatabase.TenantB.Value}';")))
                .Number.ShouldBe(33504, $"{table}: the block predicate after update, a row moved to another tenant");
            (await ScalarAsync(owner, $"SELECT COUNT(*) FROM {table};")).ShouldBe(1, $"{table}: control, the row of A is still there");
        }
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_the_application_rebuilds_the_projections_of_att_with_full_DML()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Workday(1))).ShouldBe(1);
            (await AppendOnlyTests.ExecuteAsync(connection, Queued("2027-03-10"))).ShouldBe(1);
            (await AppendOnlyTests.ExecuteAsync(connection, Missing("ClockOut", "'Open'"))).ShouldBe(1);

            // Projection (06 §5.1, RN-223): the recalculation replaces a workday, takes and deletes a queued date, and resolves a missing punch.
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE att.WorkdayRecord SET Revision = Revision + 1, LastRecalcReason = 'PunchRecorded';")).ShouldBe(1);
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE att.RecalcQueue SET LockedUntilUtc = '2027-03-10T12:05:00', Attempts = 1;")).ShouldBe(1);
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE att.MissingPunch SET Status = 'ResolvedByPunch';")).ShouldBe(1);
            (await AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM att.RecalcQueue;")).ShouldBe(1);
            (await AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM att.WorkdayRecord;")).ShouldBe(1);
            (await AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM att.MissingPunch;")).ShouldBe(1);
        }
    }

    // A closed workday of 8 h on Wednesday 2027-03-10 in Mexico City (09:00–18:00 with 1 h of meal not counted); @tenant is TestDatabase.TenantA
    // (AppendOnlyTests.ExecuteAsync binds it). Each override replaces the value of a column.
    internal static string Workday(int ordinal, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["TenantId"] = "@tenant",
            ["EmployeeId"] = $"'{Employee}'",
            ["WorkdayDate"] = "'2027-03-10'",
            ["Ordinal"] = ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["EmployerId"] = "'0199c000-0000-7000-8000-0000000000a1'",
            ["WorkSiteId"] = "'0199c000-0000-7000-8000-0000000000b1'",
            ["ReferenceTimeZone"] = "'America/Mexico_City'",
            ["WorkMode"] = "'OnSite'",
            ["DayKind"] = "'Workday'",
            ["IsHoliday"] = "0",
            ["IsDesignatedToWork"] = "0",
            ["WorkdayType"] = "'Day'",
            ["ActualWorkdayType"] = "'Day'",
            ["FirstClockInUtc"] = "'2027-03-10T15:00:00'",
            ["LastClockOutUtc"] = "'2027-03-11T00:00:00'",
            ["ScheduledMinutes"] = "480",
            ["GrossMinutes"] = "540",
            ["ComputableBreakMinutes"] = "0",
            ["NonComputableBreakMinutes"] = "60",
            ["EarlyArrivalExcludedMinutes"] = "0",
            ["EffectiveMinutes"] = "480",
            ["ProvisionalMinutes"] = "0",
            ["DisputedMinutes"] = "0",
            ["IsSundayWork"] = "0",
            ["IsOpen"] = "0",
            ["IsIncomplete"] = "0",
            ["IsProvisional"] = "0",
            ["IsCorrected"] = "0",
            ["IsDisputed"] = "0",
            ["IsPostClose"] = "0",
            ["HasNoAgreement"] = "1",
            ["IsExempt"] = "0",
            ["SegmentsJson"] = "N'[]'",
            ["CalendarSplitJson"] = "N'{\"2027-03-10\":480}'",
            ["PolicyVersionsJson"] = "N'{}'",
            ["CalculationVersion"] = "1",
            ["RuleSetVersion"] = "'test'",
            ["Revision"] = "1",
            ["LastRecalcReason"] = "'PunchRecorded'",
            ["CalculatedAtUtc"] = "'2027-03-11T00:05:00'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO att.WorkdayRecord ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static string Queued(string date, string attempts = "DEFAULT") => $"""
        INSERT INTO att.RecalcQueue (TenantId, EmployeeId, WorkdayDate, Reason, EnqueuedAtUtc, Attempts)
        VALUES (@tenant, '{Employee}', '{date}', 'PunchRecorded', '2027-03-10T12:00:00', {attempts});
        """;

    private static string Missing(string type, string status) => $"""
        INSERT INTO att.MissingPunch (Id, TenantId, EmployeeId, WorkdayDate, MissingType, DetectedAtUtc, Status)
        VALUES (NEWID(), @tenant, '{Employee}', '2027-03-10', '{type}', '2027-03-11T04:00:00', {status});
        """;

    private static async Task<int> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    // The key columns of an index of att.MissingPunch in order, and its filter as SQL Server keeps it.
    private static Task<string> IndexAsync(SqlConnection connection, string index) => TextAsync(connection, """
        SELECT STRING_AGG(c.name COLLATE DATABASE_DEFAULT, ',') WITHIN GROUP (ORDER BY ic.key_ordinal)
            + ' WHERE ' + MAX(i.filter_definition COLLATE DATABASE_DEFAULT)
        FROM sys.indexes i
        JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0
        JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE i.object_id = OBJECT_ID('att.MissingPunch') AND i.name = @index;
        """, index);

    private static async Task<string> TextAsync(SqlConnection connection, string sql, string index)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@index", index);
        return (string)(await command.ExecuteScalarAsync(Token))!;
    }
}
