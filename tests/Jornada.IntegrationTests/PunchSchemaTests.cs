using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The schema of the punch of BLK-F1-006 (part 6c, expand; 06 §3.6, §5.1): the canonical columns of <c>time.Punch</c> beside its provisional rows, the
/// attempts and the rejected submissions (append-only, TST-046; the second of part 6e) and the two projections of the punch path (<c>time.PunchView</c>,
/// <c>time.EmployeePunchState</c>).
/// </summary>
public sealed class PunchSchemaTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_an_attempt_is_append_only_for_the_application_and_the_owner()
    {
        await using var database = await SeededAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, AttemptOf(Guid.CreateVersion7()))).ShouldBe(1, $"control: {role} records an attempt");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].PunchAttempt SET Reason = 'ChannelNotAllowed';")))
                    .Number.ShouldBe(229, $"{role}: UPDATE of an attempt is denied");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].PunchAttempt;"))).Number
                    .ShouldBe(229, $"{role}: DELETE of an attempt is denied");
            }
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].PunchAttempt SET Reason = 'ChannelNotAllowed';"))).Number
            .ShouldBe(51000, "the trigger stops even the owner");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].PunchAttempt;"))).Number.ShouldBe(51000);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM [time].PunchAttempt WHERE Reason = 'InactiveEmployment';")).ShouldBe(4, "nothing changed: the two seeded and the two recorded");
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_of_the_state_of_a_worker_the_application_changes_only_its_state_and_never_deletes_it_and_the_view_is_a_projection()
    {
        await using var database = await SeededAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            // Suppressible (06 §5.1): the punch path moves the state of the worker; the worker and the tenant of the row never change, and only the retention
            // role deletes it, with the dissociation of the worker.
            (await AppendOnlyTests.ExecuteAsync(connection, """
                UPDATE [time].EmployeePunchState
                SET LastPunchId = NEWID(), LastPunchType = 'ClockOut', LastTrustedOccurredAtUtc = SYSUTCDATETIME(), WorkState = 'Off', OpenWorkdayExpiresAtUtc = NULL,
                    UpdatedAtUtc = SYSUTCDATETIME();
                """)).ShouldBe(2, "the application moves the state of both workers of A");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].EmployeePunchState SET EmployeeId = NEWID();"))).Number
                .ShouldBe(230, "the worker of a state never changes");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].EmployeePunchState;"))).Number
                .ShouldBe(229, "the application does not delete a state, and the retention role has no direct DML either");

            // Projection (06 §5.1): rebuildable from the punches, so the application has full DML on it.
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].PunchView SET CurrentStatus = 'UnderReview', StatusReasonCode = 'ReviewReopened';"))
                .ShouldBe(2);
            (await AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].PunchView;")).ShouldBe(2);
        }

        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            // Not directly either (part 33g-1f-2a): the dissociation goes through a signed procedure of retention (06 §8), which does not exist yet, so the
            // transitional grant of the role left this table (PA-107).
            foreach (var statement in new[] { "SELECT TOP (1) EmployeeId FROM [time].EmployeePunchState;", "UPDATE [time].EmployeePunchState SET WorkState = 'Off';", "DELETE FROM [time].EmployeePunchState;" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM [time].EmployeePunchState;")).ShouldBe(2, "nothing deleted");
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_a_rejected_submission_is_append_only_and_only_a_signed_procedure_of_the_retention_deletes_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, RejectedOf("ClientPunchIdConflict"))).ShouldBe(1, "control: the application logs a rejected submission");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RejectedOf("Conflict")))).Number
                .ShouldBe(547, "a reason outside 06 ENT-RejectedSubmission");
            foreach (var statement in new[] { "UPDATE [time].RejectedSubmission SET Reason = 'UnknownDevice';", "DELETE FROM [time].RejectedSubmission;" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].RejectedSubmission SET Reason = 'UnknownDevice';"))).Number
            .ShouldBe(51000, "the trigger stops even the owner");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].RejectedSubmission;"))).Number.ShouldBe(51000);

        // R-IP (06 ENT-RejectedSubmission): after a year, the retention deletes it through its signed procedure in the Retention mode, never directly.
        await AppendOnlyTests.CreateSignedPurgeProceduresAsync(connection, "time.RejectedSubmission");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].RejectedSubmission;"))).Number
                .ShouldBe(229, "the retention role has no DELETE of its own");
        }

        await AppendOnlyTests.ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'Retention';");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "EXEC retention.usp_PurgeRejectedSubmission;")).ShouldBe(1);
        }
    }

    [Fact]
    public async Task A_punch_of_a_correction_names_it_and_keeps_its_agreed_time_as_an_estimate_never_later_than_its_receipt()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        (await AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(OfACorrection()))).ShouldBe(1, "control: the punch an accepted AddPunch created");
        (await AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch([.. OfACorrection(), ("TrustedOccurredAtUtc", "'2027-01-15T15:02:11.482'")])))
            .ShouldBe(1, "control: accepted at the very instant it proposes");

        // 06 CK_Punch_ChannelSource, CK_Punch_TrustedNotAfterReceived and the time of each channel (RN-007): a web punch never names a correction and its time
        // is its receipt; a punch of a correction always names it, and its agreed time is an estimate without an anchor, never later than the acceptance.
        foreach (var (overrides, what) in new (string Column, string Value)[][]
        {
            [("CorrectionId", $"'{Guid.CreateVersion7()}'")],
            [("TrustedTimeSource", "'Unverifiable'"), ("TimeEvidenceStatus", "'UnanchoredEstimate'")],
            [("TrustedOccurredAtUtc", "'2027-01-15T15:02:11.481'")],
            [.. OfACorrection(), ("CorrectionId", "NULL")],
            [.. OfACorrection(), ("TrustedTimeSource", "'ServerReceipt'"), ("TimeEvidenceStatus", "'ServerObserved'")],
            [.. OfACorrection(), ("TimeEvidenceStatus", "'AnchoredEstimate'")],
            [.. OfACorrection(), ("TrustedOccurredAtUtc", "'2027-01-15T15:02:11.483'")],
            [.. OfACorrection(), ("Channel", "'App'")],
        }.Select(static (overrides, index) => (overrides, $"case {index}")))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(overrides)))).Number.ShouldBe(547, what);
        }
    }

    [Fact]
    public async Task A_punch_is_wholly_provisional_or_wholly_canonical()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        (await AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch())).ShouldBe(1, "control: a canonical punch with every column");
        (await AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("ClockSkewSeconds", "NULL"), ("DeviceWallClock", "NULL"))))
            .ShouldBe(1, "control: without the clock of the device, a canonical punch has no skew");
        await TestDatabase.AddPunchAsync(database.ConnectionString, TestDatabase.TenantA, Guid.CreateVersion7(), Guid.CreateVersion7());

        // Half of each kind: a canonical punch that lacks one of its columns, or whose worker has no employer or work site in force, and a provisional punch
        // with one canonical column.
        foreach (var column in new[]
        {
            "Folio", "SyncDelaySeconds", "IsCaptureTimeZoneInferred", "ReferenceTimeZone", "WorkMode", "VerificationOutcome", "MethodResultsJson",
            "InitialStatus", "InitialRiskScore", "JustificationRequired", "LedgerSeq", "EnvelopeSha256", "EmployerId", "WorkSiteId",
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch((column, "NULL"))))).Number.ShouldBe(547, column);
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ProvisionalPunchWith("LedgerSeq", "1")))).Number
            .ShouldBe(547, "a provisional punch with an entry of the ledger");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ProvisionalPunchWith("ClockSkewSeconds", "0")))).Number
            .ShouldBe(547, "a provisional punch with a skew");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ProvisionalPunchWith("EnvelopeSha256", "0x" + new string('0', 64))))).Number
            .ShouldBe(547, "a provisional punch with the hash of an envelope");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ProvisionalPunchWith("CommentCommitment", "0x" + new string('0', 64))))).Number
            .ShouldBe(547, "a provisional punch with the commitment of a comment (part 6h-2)");
        (await AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("CommentCommitment", "0x" + new string('0', 64)))))
            .ShouldBe(1, "control: a canonical punch with the commitment of its comment");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ProvisionalPunchWith("IpCommitment", "0x" + new string('0', 64))))).Number
            .ShouldBe(547, "a provisional punch with the commitment of an address (BLK-F1-007 part 7c)");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ProvisionalPunchWith("AllowedIpRangeId", "NEWID()")))).Number
            .ShouldBe(547, "a provisional punch with an allowed range");
        (await AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("IpCommitment", "0x" + new string('0', 64)), ("AllowedIpRangeId", "NEWID()"))))
            .ShouldBe(1, "control: a canonical punch with the commitment of its address and the range it matched");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ProvisionalPunchWith("LocationCommitment", "0x" + new string('0', 64))))).Number
            .ShouldBe(547, "a provisional punch with the commitment of a location (BLK-F1-010 part 10d-1)");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("MunicipalityCode", "'25006'"))))).Number
            .ShouldBe(547, "a municipality without the reading it comes from");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("LocationCommitment", "0x" + new string('0', 64)), ("MunicipalityCode", "'2500A'"))))).Number
            .ShouldBe(547, "a municipality is the five digits of its INEGI key");
        (await AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("LocationCommitment", "0x" + new string('0', 64)), ("MunicipalityCode", "'25006'"))))
            .ShouldBe(1, "control: a canonical punch with the commitment of its location and the municipality it fell in");

        // BLK-F1-010 part 10d-2: the geofence of a canonical punch, named with its version and its distance at 100 m (0 inside), or Indeterminate without them.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ProvisionalPunchWith("GeofenceResult", "'Indeterminate'")))).Number
            .ShouldBe(547, "a provisional punch with a geofence");
        foreach (var (overrides, reason) in new (string Column, string Value)[][]
        {
            [("GeofenceResult", "'Near'")],
            [("GeofenceResult", "'Outside'"), ("GeofenceVersionId", "NEWID()"), ("GeofenceDistanceM", "250")],
            [("GeofenceResult", "'Outside'"), ("GeofenceVersionId", "NEWID()"), ("GeofenceDistanceM", "-100")],
            [("GeofenceResult", "'Inside'"), ("GeofenceVersionId", "NEWID()"), ("GeofenceDistanceM", "100")],
            [("GeofenceResult", "'Outside'")],
            [("GeofenceResult", "'Outside'"), ("GeofenceVersionId", "NEWID()")],
            [("GeofenceResult", "'Indeterminate'"), ("GeofenceDistanceM", "0")],
            [("GeofenceVersionId", "NEWID()"), ("GeofenceDistanceM", "0")],
        }.Select(static overrides => (overrides, string.Join(", ", overrides.Select(static column => $"{column.Column} = {column.Value}")))))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(overrides)))).Number.ShouldBe(547, reason);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("GeofenceResult", "'Outside'"), ("GeofenceVersionId", "NEWID()"), ("GeofenceDistanceM", "300")))).ShouldBe(1, "control: outside by 300 m");
        (await AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("GeofenceResult", "'Indeterminate'")))).ShouldBe(1, "control: no reading, or no geofence in force");
        (await AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("GeofenceResult", "'Indeterminate'"), ("GeofenceVersionId", "NEWID()"), ("GeofenceDistanceM", "300"))))
            .ShouldBe(1, "control: a reading too coarse for the geofence in force (RN-142) keeps its version and its distance (MINOR of #216)");

        // The domains of the canonical columns.
        foreach (var (column, value) in new[]
        {
            ("Folio", "'J-9P273-X01W'"), ("Folio", "'J-9P273-X01WI'"), ("Folio", "'j-9p273-x01wa'"), ("Folio", "'K-9P273-X01WA'"),
            ("WorkMode", "'Hybrid'"), ("VerificationOutcome", "'Passed'"), ("MethodResultsJson", "N'not json'"), ("InitialStatus", "'Invalidated'"),
            ("InitialRiskScore", "-1"), ("LedgerSeq", "0"), ("SyncDelaySeconds", "-1"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch((column, value))))).Number
                .ShouldBe(547, $"{column} = {value}");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("DeviceWallClock", "NULL"))))).Number
            .ShouldBe(547, "a skew without the clock of the device");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CanonicalPunch(("ClockSkewSeconds", "NULL"))))).Number
            .ShouldBe(547, "RN-001: a canonical punch with the clock of the device has its skew");

        // A canonical punch is evidence like any other: not even the owner changes it.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].Punch SET InitialStatus = 'UnderReview' WHERE Folio IS NOT NULL;")))
            .Number.ShouldBe(51000);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM [time].Punch WHERE Folio IS NOT NULL;")).ShouldBe(8, "the eight controls");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM [time].Punch WHERE Folio IS NULL;")).ShouldBe(1);
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_the_network_of_a_punch_is_one_per_punch_with_an_address_of_4_or_16_bytes_and_only_the_retention_deletes_it()
    {
        // 06 ENT-PunchNetwork (BLK-F1-007 part 7c-1; MINOR of #169): one row per punch, the address in 4 or 16 bytes, retained after its capture, and
        // Suppressible (06 §5.1): the application only inserts, and the retention role deletes it only through its signed procedure (R-IP; BLK-F1-033 part
        // 33g-1e), with no direct DML.
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        Task<Guid> PunchAsync() => TestDatabase.AddPunchAsync(database.ConnectionString, TestDatabase.TenantA, Guid.CreateVersion7(), Guid.CreateVersion7());

        var punch = await PunchAsync();
        (await AppendOnlyTests.ExecuteAsync(connection, NetworkOf(punch))).ShouldBe(1, "control: an IPv4 address");
        (await AppendOnlyTests.ExecuteAsync(connection, NetworkOf(await PunchAsync(), ("IpAddress", "0x20010DB8000000000000000000000001")))).ShouldBe(1, "control: an IPv6 address");

        foreach (var (column, value, constraint) in new[]
        {
            ("IpAddress", "0x010203040506", "CK_PunchNetwork_IpAddress"),
            ("IpAddress", "0x", "CK_PunchNetwork_IpAddress"),
            ("RetainUntilUtc", "'2027-01-15T15:02:11.482'", "CK_PunchNetwork_Retention"),
        })
        {
            var fresh = await PunchAsync();
            var refused = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, NetworkOf(fresh, (column, value))));
            (refused.Number, refused.Message.Contains(constraint, StringComparison.Ordinal)).ShouldBe((547, true), $"{column} = {value}: {refused.Message}");
        }

        var orphan = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, NetworkOf(Guid.CreateVersion7())));
        (orphan.Number, orphan.Message.Contains("FK_PunchNetwork_Punch", StringComparison.Ordinal)).ShouldBe((547, true), orphan.Message);

        // A second network for the same punch, from another tenant so that the key of the row is new: only UQ_PunchNetwork_PunchId refuses it.
        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            var second = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, NetworkOf(punch, ("TenantId", $"'{TestDatabase.TenantB.Value}'"))));
            (second.Number, second.Message.Contains("UQ_PunchNetwork_PunchId", StringComparison.Ordinal)).ShouldBe((2601, true), second.Message);
        }

        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, NetworkOf(await PunchAsync()))).ShouldBe(1, "control: the punch path records a network");
            foreach (var statement in new[] { "UPDATE [time].PunchNetwork SET UserAgent = N'otro';", "DELETE FROM [time].PunchNetwork;" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            // R-IP and the cancellation go only through retention.usp_SuppressPunchNetworks (parts 33g-1e and 33g-1e2): the transitional grant left (33g-1f-2a).
            foreach (var statement in new[] { "SELECT TOP (1) PunchId FROM [time].PunchNetwork;", "UPDATE [time].PunchNetwork SET UserAgent = N'otro';", "DELETE FROM [time].PunchNetwork;" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM [time].PunchNetwork;")).ShouldBe(3, "nothing deleted");
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task D34_the_location_of_a_punch_is_one_per_punch_with_its_salt_and_key_and_only_the_retention_deletes_it()
    {
        // 06 ENT-PunchLocation (BLK-F1-010 part 10d-1): one row per punch, a cipher always with the salt of its commitment and the version of its key, a
        // precision and a distance that are not negative, retained after its capture, and Suppressible (06 §5.1): the application only inserts, and only
        // the retention role deletes it (R-GEO).
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        Task<Guid> PunchAsync() => TestDatabase.AddPunchAsync(database.ConnectionString, TestDatabase.TenantA, Guid.CreateVersion7(), Guid.CreateVersion7());

        var punch = await PunchAsync();
        (await AppendOnlyTests.ExecuteAsync(connection, LocationOf(punch))).ShouldBe(1, "control: an encrypted reading");
        (await AppendOnlyTests.ExecuteAsync(connection, LocationOf(await PunchAsync(), ("CoordinatesCipher", "NULL"), ("Salt", "NULL"), ("KeyVersion", "NULL"))))
            .ShouldBe(1, "control: a reading whose cipher the retention already suppressed");
        (await AppendOnlyTests.ExecuteAsync(connection, LocationOf(await PunchAsync(), ("DistanceToGeofenceM", "0")))).ShouldBe(1, "control: inside its geofence");

        foreach (var (column, value, constraint) in new[]
        {
            ("Salt", "NULL", "CK_PunchLocation_Salt"),
            ("KeyVersion", "NULL", "CK_PunchLocation_Salt"),
            ("AccuracyM", "-1", "CK_PunchLocation_Accuracy"),
            ("DistanceToGeofenceM", "-1", "CK_PunchLocation_DistanceToGeofence"),
            ("RetainUntilUtc", "'2027-01-15T15:02:11.482'", "CK_PunchLocation_Retention"),
        })
        {
            var fresh = await PunchAsync();
            var refused = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, LocationOf(fresh, (column, value))));
            (refused.Number, refused.Message.Contains(constraint, StringComparison.Ordinal)).ShouldBe((547, true), $"{column} = {value}: {refused.Message}");
        }

        var orphan = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, LocationOf(Guid.CreateVersion7())));
        (orphan.Number, orphan.Message.Contains("FK_PunchLocation_Punch", StringComparison.Ordinal)).ShouldBe((547, true), orphan.Message);

        // A second location for the same punch, from another tenant so that the key of the row is new: only UQ_PunchLocation_PunchId refuses it.
        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            var second = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, LocationOf(punch, ("TenantId", $"'{TestDatabase.TenantB.Value}'"))));
            (second.Number, second.Message.Contains("UQ_PunchLocation_PunchId", StringComparison.Ordinal)).ShouldBe((2601, true), second.Message);
        }

        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, LocationOf(await PunchAsync()))).ShouldBe(1, "control: the punch path records a location");
            foreach (var statement in new[] { "UPDATE [time].PunchLocation SET DistanceToGeofenceM = 0;", "DELETE FROM [time].PunchLocation;" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            // R-GEO and the cancellation go only through retention.usp_SuppressPunchLocations (parts 33g-1e and 33g-1e2): the transitional grant left (33g-1f-2a).
            foreach (var statement in new[] { "SELECT TOP (1) PunchId FROM [time].PunchLocation;", "UPDATE [time].PunchLocation SET DistanceToGeofenceM = 0;", "DELETE FROM [time].PunchLocation;" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM [time].PunchLocation;")).ShouldBe(4, "nothing deleted");
    }

    [Fact]
    public async Task An_attempt_is_idempotent_by_its_key_and_the_projections_are_one_row_per_punch_and_per_worker()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var employee = Guid.CreateVersion7();
        var punch = await TestDatabase.AddPunchAsync(database.ConnectionString, TestDatabase.TenantA, employee, Guid.CreateVersion7());
        await TestDatabase.AddPunchCompanionsAsync(database.ConnectionString, TestDatabase.TenantA, employee, punch);

        var key = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, AttemptOf(key))).ShouldBe(1);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, AttemptOf(key)))).Number
            .ShouldBe(2601, "RN-023: the key of idempotency of an attempt is unique per tenant");
        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await AppendOnlyTests.ExecuteAsync(other, AttemptOf(key, ("TenantId", $"'{TestDatabase.TenantB.Value}'"))))
                .ShouldBe(1, "RN-023: per tenant, so another tenant uses the same key without learning that it exists in A");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO [time].PunchView (PunchId, TenantId, EmployeeId, OriginalOccurredAtUtc, EffectiveOccurredAtUtc, EffectivePunchType, CurrentStatus,
                RiskScore, IsCorrected, IsDisputed, HasEvidence, UpdatedAtUtc)
            VALUES ('{punch}', @tenant, '{employee}', SYSUTCDATETIME(), SYSUTCDATETIME(), 'ClockIn', 'Valid', 0, 0, 0, 0, SYSUTCDATETIME());
            """))).Number.ShouldBe(2627, "one view per punch");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO [time].EmployeePunchState (TenantId, EmployeeId, LastPunchId, LastPunchType, LastTrustedOccurredAtUtc, WorkState,
                OpenWorkdayExpiresAtUtc, UpdatedAtUtc)
            VALUES (@tenant, '{employee}', NEWID(), 'ClockIn', SYSUTCDATETIME(), 'Working', DATEADD(HOUR, 16, SYSUTCDATETIME()), SYSUTCDATETIME());
            """))).Number.ShouldBe(2627, "one state per worker");

        // RN-005: the open workday of the seeded worker (Working) has the instant it closes; a worker out of any workday has none.
        foreach (var change in new[] { "WorkState = 'Away'", "LastPunchType = 'Lunch'", "WorkState = 'Off'", "OpenWorkdayExpiresAtUtc = NULL" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE [time].EmployeePunchState SET {change};"))).Number
                .ShouldBe(547, change);
        }

        foreach (var change in new[] { "CurrentStatus = 'Rejected'", "MaxSeverity = 'Critical'", "RiskScore = -1", "EffectivePunchType = 'Lunch'" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE [time].PunchView SET {change};"))).Number
                .ShouldBe(547, change);
        }

        foreach (var (column, value) in new[] { ("Reason", "'Offline'"), ("Channel", "'App'"), ("ActorKind", "'Robot'"), ("ActorUserId", "NULL"), ("LedgerSeq", "0") })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, AttemptOf(Guid.CreateVersion7(), (column, value))))).Number
                .ShouldBe(547, $"{column} = {value}");
        }

        // RN-023 compares a repeated key by the hash of the envelope, so every attempt keeps it.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, AttemptOf(Guid.CreateVersion7(), ("EnvelopeSha256", "NULL"))))).Number
            .ShouldBe(515, "an attempt without the hash of its envelope");
    }

    // Two workers of A and one of B, each with a provisional punch, its view, the state of the worker and an attempt.
    private async Task<TestDatabase> SeededAsync()
    {
        var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantA, TestDatabase.TenantB })
        {
            var employee = Guid.CreateVersion7();
            var punch = await TestDatabase.AddPunchAsync(database.ConnectionString, tenant, employee, Guid.CreateVersion7());
            await TestDatabase.AddPunchCompanionsAsync(database.ConnectionString, tenant, employee, punch);
        }

        return database;
    }

    // An online web punch of the punch path (6d) with every canonical column, received now; each override replaces the SQL value of one column.
    private static string CanonicalPunch(params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["EmployeeId"] = $"'{Guid.CreateVersion7()}'",
            ["EmployerId"] = $"'{Guid.CreateVersion7()}'",
            ["WorkSiteId"] = $"'{Guid.CreateVersion7()}'",
            ["ClientPunchId"] = $"'{Guid.CreateVersion7()}'",
            ["PunchType"] = "'ClockIn'",
            ["Channel"] = "'Web'",
            ["CapturedOffline"] = "0",
            ["TrustedOccurredAtUtc"] = "'2027-01-15T15:02:11.482'",
            ["TrustedTimeSource"] = "'ServerReceipt'",
            ["ReceivedAtUtc"] = "'2027-01-15T15:02:11.482'",
            ["DeviceWallClock"] = "'2027-01-15T09:02:40.100-06:00'",
            ["TimeEvidenceStatus"] = "'ServerObserved'",
            ["CaptureTimeZone"] = "'America/Mexico_City'",
            ["RecordedByUserId"] = $"'{Guid.CreateVersion7()}'",
            ["RecordedAtUtc"] = "'2027-01-15T15:02:11.490'",
            ["Folio"] = "'J-9P273-X01WA'",
            ["ClockSkewSeconds"] = "28",
            ["SyncDelaySeconds"] = "0",
            ["IsCaptureTimeZoneInferred"] = "0",
            ["ReferenceTimeZone"] = "'America/Mexico_City'",
            ["WorkMode"] = "'OnSite'",
            ["VerificationOutcome"] = "'Pass'",
            ["MethodResultsJson"] = "N'[]'",
            ["InitialStatus"] = "'Valid'",
            ["InitialRiskScore"] = "0",
            ["JustificationRequired"] = "0",
            ["LedgerSeq"] = "1",
            ["EnvelopeSha256"] = "0x" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData([1])),
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO [time].Punch ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    // What makes the canonical punch the one an accepted AddPunch created (part 19e-2): the channel Correction with its correction, the proposed time an hour
    // before the acceptance, as an estimate without an anchor, and no clock of a device.
    private static (string Column, string Value)[] OfACorrection() =>
    [
        ("Channel", "'Correction'"),
        ("CorrectionId", $"'{Guid.CreateVersion7()}'"),
        ("TrustedOccurredAtUtc", "'2027-01-15T14:02:11.482'"),
        ("TrustedTimeSource", "'Unverifiable'"),
        ("TimeEvidenceStatus", "'UnanchoredEstimate'"),
        ("DeviceWallClock", "NULL"),
        ("ClockSkewSeconds", "NULL"),
        ("SyncDelaySeconds", "3600"),
        ("IsCaptureTimeZoneInferred", "1"),
    ];

    // The provisional punch of the walking skeleton (TestDatabase.AddPunchAsync) with one more column.
    private static string ProvisionalPunchWith(string column, string value) => $"""
        INSERT INTO [time].Punch (Id, TenantId, EmployeeId, ClientPunchId, PunchType, Channel, CapturedOffline, TrustedOccurredAtUtc, TrustedTimeSource,
            ReceivedAtUtc, DeviceWallClock, TimeEvidenceStatus, CaptureTimeZone, RecordedAtUtc, {column})
        VALUES (NEWID(), @tenant, NEWID(), NEWID(), 'ClockIn', 'Web', 0, '2027-01-15T15:02:11.482', 'ServerReceipt', '2027-01-15T15:02:11.482',
            '2027-01-15T09:02:11.482-06:00', 'ServerObserved', 'America/Mexico_City', '2027-01-15T15:02:11.482', {value});
        """;

    // The network of a web punch (7c-1): an IPv4 address with its salt, the user-agent and its retention of a year; each override replaces one column.
    private static string NetworkOf(Guid punch, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["TenantId"] = "@tenant",
            ["PunchId"] = $"'{punch}'",
            ["CapturedAtUtc"] = "'2027-01-15T15:02:11.482'",
            ["IpAddress"] = "0xC9960A2D",
            ["IpSalt"] = "CRYPT_GEN_RANDOM(32)",
            ["UserAgent"] = "N'Mozilla/5.0'",
            ["IsAnonymizer"] = "0",
            ["RetainUntilUtc"] = "'2028-01-15T15:02:11.482'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO [time].PunchNetwork ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    // The location of a web punch (10d-1): a cipher with its salt and the version of its key, a precision of 12 m and its retention of 90 days; each override
    // replaces one column.
    private static string LocationOf(Guid punch, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["TenantId"] = "@tenant",
            ["PunchId"] = $"'{punch}'",
            ["CapturedAtUtc"] = "'2027-01-15T15:02:11.482'",
            ["CoordinatesCipher"] = "CRYPT_GEN_RANDOM(96)",
            ["Salt"] = "CRYPT_GEN_RANDOM(32)",
            ["KeyVersion"] = "1",
            ["AccuracyM"] = "12",
            ["IsMocked"] = "0",
            ["IsApproximate"] = "0",
            ["DistanceToGeofenceM"] = "NULL",
            ["RetainUntilUtc"] = "'2027-04-15T15:02:11.482'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO [time].PunchLocation ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    // An online attempt of a worker without employment in force, with its key of idempotency; each override replaces the SQL value of one column.
    private static string AttemptOf(Guid clientPunchId, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["EmployeeId"] = $"'{Guid.CreateVersion7()}'",
            ["ClientPunchId"] = $"'{clientPunchId}'",
            ["PunchType"] = "'ClockIn'",
            ["Channel"] = "'Web'",
            ["TrustedOccurredAtUtc"] = "'2027-01-15T15:02:11.482'",
            ["Reason"] = "'InactiveEmployment'",
            ["EnvelopeSha256"] = "0x" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(clientPunchId.ToByteArray())),
            ["LedgerSeq"] = "1",
            ["RecordedAtUtc"] = "'2027-01-15T15:02:11.490'",
            ["ActorUserId"] = $"'{Guid.CreateVersion7()}'",
            ["ActorKind"] = "'User'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO [time].PunchAttempt ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    // A rejected submission of the web: the conflict of a key, with the worker it claims and the hash of its envelope.
    private static string RejectedOf(string reason) => $"""
        INSERT INTO [time].RejectedSubmission (Id, TenantId, ReceivedAtUtc, Reason, ClaimedEmployeeId, ClientPunchId, EnvelopeSha256)
        VALUES (NEWID(), @tenant, '2027-01-15T15:02:11.482', '{reason}', NEWID(), NEWID(), HASHBYTES('SHA2_256', 'envelope'));
        """;

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Token);
    }
}
