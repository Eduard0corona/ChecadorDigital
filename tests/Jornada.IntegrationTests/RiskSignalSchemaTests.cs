using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The table of the signals of risk of a punch (BLK-F1-018 part 18a; 06 ENT-RiskSignal, RN-143, D35): append-only for the application and the owner, and
/// deleted only by the retention through its signed procedure (06 §5.2, TST-046); and its check constraints keep the catalogue of 06 §3.6.1 whoever writes
/// it (TST-082: a name outside it is a violation of the check constraint), with its four severities, its two detectors and the entry of the chain of each.
/// </summary>
public sealed class RiskSignalSchemaTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_a_signal_is_append_only_and_only_a_signed_procedure_of_the_retention_deletes_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, punch) = await PunchAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        foreach (var (user, role, code) in new[] { ("test_api", "jornada_app_role", "OutOfSequence"), ("test_worker", "jornada_worker_role", "ClockSkewExceeded") })
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, SignalOf(employee, punch, ("SignalCode", $"'{code}'")))).ShouldBe(1, $"control: {role} records a signal");
                foreach (var statement in new[] { "UPDATE [time].RiskSignal SET Severity = 'Info';", "DELETE FROM [time].RiskSignal;" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, $"{role}: {statement}");
                }
            }
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].RiskSignal SET Severity = 'Info';"))).Number
            .ShouldBe(51000, "the trigger stops even the owner");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].RiskSignal;"))).Number.ShouldBe(51000);
        (await CountAsync(connection, "SELECT COUNT(*) FROM [time].RiskSignal;")).ShouldBe(3, "nothing changed: the one seeded and the two recorded");

        // 06 ENT-RiskSignal: after a year, the retention deletes it through its signed procedure in the Retention mode, never directly; the fact that names it
        // stays in the chain.
        await AppendOnlyTests.CreateSignedPurgeProceduresAsync(connection, "time.RiskSignal");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].RiskSignal;"))).Number
                .ShouldBe(229, "the retention role has no DELETE of its own");
        }

        await AppendOnlyTests.ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'Retention';");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "EXEC retention.usp_PurgeRiskSignal;")).ShouldBe(3);
        }
    }

    [Fact]
    [Trait("TST", "TST-082")]
    public async Task D35_the_table_takes_every_name_of_the_catalogue_and_refuses_any_other_signal()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, punch) = await PunchAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        // The 34 names of 06 §3.6.1, written here as 06 writes them so the check constraint is compared with the document, not with itself. The seeded
        // NearDuplicate is the first; each other one goes on the punch once.
        string[] catalogue =
        [
            "NearDuplicate", "OffTripDestination", "OutsideScheduleWork", "EvidenceReencoded", "ClockSkewExceeded", "PunchDuringAbsence", "LowLocationAccuracy",
            "ApproximateLocationOnly", "SelfieQualityLow", "SequenceGap", "ForeignSite", "KioskBurstPunches", "NewDeviceLogin", "IpLocationMismatch", "WeakKeyStorage",
            "TimeUnverifiable", "OfflineDelayExceeded", "OutOfSequence", "ImpossibleTravel", "SharedDevice", "DeviceMismatch", "QrTokenExpired", "AnonymizerIp",
            "DeviceIntegrityFailed", "DeviceRevokedAfterCapture", "KioskRevokedAfterCapture", "NewDevice", "EvidenceNotReceived", "MockLocationDetected",
            "QrTokenReplayed", "KioskPinMismatch", "FaceMismatch", "LivenessFailed", "KioskUnmanaged",
        ];
        catalogue.Length.ShouldBe(34);
        foreach (var code in catalogue.Skip(1))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, SignalOf(employee, punch, ("SignalCode", $"'{code}'")))).ShouldBe(1, code);
        }

        // Every severity, a weight of zero, an asynchronous signal with its entry and a detail in JSON are taken too, each one on a punch of its own.
        var taken = new (string Why, (string Column, string Value)[] Signal)[]
        {
            ("Low", [("Severity", "'Low'"), ("Weight", "10")]),
            ("High", [("Severity", "'High'"), ("Weight", "60")]),
            ("Info with weight 0", [("Severity", "'Info'"), ("Weight", "0")]),
            ("an asynchronous signal with its entry", [("DetectedBy", "'Async'"), ("LedgerSeq", "7")]),
            ("a detail in JSON", [("DetailJson", "N'{\"skewSeconds\":1800}'")]),
        };
        foreach (var (why, signal) in taken)
        {
            var other = await PunchAsync(database);
            (await AppendOnlyTests.ExecuteAsync(connection, SignalOf(other.Employee, other.Punch, signal))).ShouldBe(1, why);
        }

        // Anything else is refused by its check constraint (547) or its foreign key, whoever writes it: on a punch without an OutOfSequence, so that only the
        // constraint can refuse it.
        var fresh = await PunchAsync(database);
        var refused = new (string Why, string Constraint, (string Column, string Value)[] Signal)[]
        {
            ("TST-082: a name outside the catalogue", "CK_RiskSignal_SignalCode", [("SignalCode", "'ClockTampering'")]),
            ("an alias of an earlier document (RN-143)", "CK_RiskSignal_SignalCode", [("SignalCode", "'LateSync'")]),
            ("a Reject is not a signal (06 §3.6.1)", "CK_RiskSignal_SignalCode", [("SignalCode", "'SignatureInvalid'")]),
            ("a name in other case", "CK_RiskSignal_SignalCode", [("SignalCode", "'outofsequence'")]),
            ("a severity outside 06", "CK_RiskSignal_Severity", [("Severity", "'Reject'")]),
            ("a severity in other case", "CK_RiskSignal_Severity", [("Severity", "'medium'")]),
            ("a negative weight", "CK_RiskSignal_Weight", [("Weight", "-1")]),
            ("a detector outside 06", "CK_RiskSignal_DetectedBy", [("DetectedBy", "'Job'")]),
            ("a signal of the path with an entry of its own", "CK_RiskSignal_LedgerSeq", [("LedgerSeq", "7")]),
            ("an asynchronous signal without its entry", "CK_RiskSignal_LedgerSeq", [("DetectedBy", "'Async'")]),
            ("an asynchronous signal out of the chain", "CK_RiskSignal_LedgerSeq", [("DetectedBy", "'Async'"), ("LedgerSeq", "0")]),
            ("a detail that is not JSON", "CK_RiskSignal_DetailJson", [("DetailJson", "N'skew 1800'")]),
            ("a person does not detect a signal", "CK_RiskSignal_Actor", [("ActorKind", "'User'"), ("ActorUserId", $"'{employee}'")]),
            ("the system with a person behind it", "CK_RiskSignal_Actor", [("ActorUserId", $"'{employee}'")]),
            ("a delegation", "CK_RiskSignal_Actor", [("OnBehalfOfUserId", $"'{employee}'")]),
            ("a punch that does not exist", "FK_RiskSignal_Punch", [("PunchId", $"'{Guid.CreateVersion7()}'")]),
        };
        foreach (var (why, constraint, signal) in refused)
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SignalOf(fresh.Employee, fresh.Punch, signal)));
            exception.Number.ShouldBe(547, $"{constraint}: {why}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{why}; SQL Server said: {exception.Message}");
        }

        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].RiskSignal WHERE PunchId = '{fresh.Punch}';")).ShouldBe(1, "only its seeded NearDuplicate");

        // A punch carries each signal once (SUPUESTO of part 18a).
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, SignalOf(employee, punch, ("SignalCode", "'OutOfSequence'")))))
            .Number.ShouldBe(2601, "UQ_RiskSignal_PunchId_SignalCode");
        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].RiskSignal WHERE PunchId = '{punch}';")).ShouldBe(34, "one row per name of the catalogue");
    }

    // A provisional punch of a worker of A, with the rows beside it (its NearDuplicate among them).
    private static async Task<(Guid Employee, Guid Punch)> PunchAsync(TestDatabase database)
    {
        var employee = Guid.CreateVersion7();
        var punch = await TestDatabase.AddPunchAsync(database.ConnectionString, TestDatabase.TenantA, employee, Guid.CreateVersion7());
        await TestDatabase.AddPunchCompanionsAsync(database.ConnectionString, TestDatabase.TenantA, employee, punch);
        return (employee, punch);
    }

    // A signal of the path (Medium OutOfSequence, weight 30) of the punch, saved now by the system; each override replaces the SQL value of one column.
    private static string SignalOf(Guid employee, Guid punch, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["PunchId"] = $"'{punch}'",
            ["EmployeeId"] = $"'{employee}'",
            ["SignalCode"] = "'OutOfSequence'",
            ["Severity"] = "'Medium'",
            ["Weight"] = "30",
            ["DetectedBy"] = "'Sync'",
            ["RecordedAtUtc"] = "SYSUTCDATETIME()",
            ["ActorKind"] = "'System'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO [time].RiskSignal ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static async Task<int> CountAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
