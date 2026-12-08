using System.Text.Json;
using Jornada.DbMigrator;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Regulatory;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The regulatory catalogue of <c>plat</c> (BLK-F1-001; 01 §5, 06 ENT-RegulatoryParameterSet and its rows, RN-222, RN-048): the migrator seeds the set
/// <c>LFT-2026-05</c> and the days of mandatory rest of 2026–2030, and <see cref="ILegalParameters"/> reads only what is published. Real SQL Server 2022.
/// </summary>
public sealed class RegulatoryCatalogTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-079")]
    public async Task TST_079_the_seed_publishes_the_parameters_of_01_and_each_workday_gets_the_value_of_its_date()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var services = Catalog(database);
        var catalog = services.GetRequiredService<ILegalParameters>();

        // RN-222: the workday of 31-dic-2026 → 48 h; the one of 4-ene-2027 → 46 h.
        (await HoursAsync(catalog, LegalParameterKeys.WeeklyMaxOrdinaryHours, 2026, 12, 31)).ShouldBe(48);
        (await HoursAsync(catalog, LegalParameterKeys.WeeklyMaxOrdinaryHours, 2027, 1, 4)).ShouldBe(46);
        (await HoursAsync(catalog, LegalParameterKeys.WeeklyMaxOrdinaryHours, 2030, 6, 1)).ShouldBe(40);
        (await catalog.GetNextChangeAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2026, 12, 7), Token)).ShouldBe(new LocalDate(2027, 1, 1));
        (await catalog.GetNextChangeAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2030, 6, 1), Token)).ShouldBeNull();

        // The caps of double overtime by year (01 §5.1).
        foreach (var (year, hours) in new[] { (2026, 9), (2027, 9), (2028, 10), (2029, 11), (2030, 12) })
        {
            (await HoursAsync(catalog, LegalParameterKeys.OvertimeDoubleWeeklyCapHours, year, 7, 1)).ShouldBe(hours, $"{year}");
        }

        // The reform of 1-may-2026: no triple cap the day before, 4 h from that day.
        (await catalog.GetAsync(LegalParameterKeys.OvertimeTripleWeeklyCapHours, new LocalDate(2026, 4, 30), Token))!.AsDecimal().ShouldBeNull();
        (await HoursAsync(catalog, LegalParameterKeys.OvertimeTripleWeeklyCapHours, 2026, 5, 1)).ShouldBe(4);

        // CP-17 over the seeded catalogue (RN-006).
        (await catalog.GetWeeklyAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2027, 12, 27), WeekCrossingRule.MostFavorable, Token)).Minutes.ShouldBe(2_640);

        // The levels and their basis, and the pending STPS parameters in null (01 §5.3).
        var weekly = (await catalog.GetAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2027, 1, 4), Token))!;
        weekly.Level.ShouldBe(LegalLevel.Minimum);
        weekly.Direction.ShouldBe(ImprovementDirection.Lower);
        weekly.LegalBasis.ShouldBe("LFT 59; T2");
        weekly.ParameterSetCode.ShouldBe("LFT-2026-05");
        weekly.ValidFrom.ShouldBe(new LocalDate(2027, 1, 1));
        weekly.ValidTo.ShouldBe(new LocalDate(2028, 1, 1));
        var stps = (await catalog.GetAsync("stps_rules_version", new LocalDate(2027, 1, 4), Token))!;
        stps.Level.ShouldBe(LegalLevel.Stps);
        stps.Value.ValueKind.ShouldBe(JsonValueKind.Null);
        (await catalog.GetAsync("registration_mandatory_from", new LocalDate(2027, 1, 4), Token))!.Value.GetString().ShouldBe("2027-01-01");
        (await catalog.GetAsync("registration_min_fields", new LocalDate(2027, 1, 4), Token))!.Value.EnumerateArray().Select(static field => field.GetString()).ShouldBe(["start", "end"]);
        (await catalog.GetAsync(LegalParameterKeys.WeekCrossingRule, new LocalDate(2027, 1, 4), Token))!.Value.GetString().ShouldBe("most_favorable");
        (await catalog.GetAsync("uma_daily_mxn", new LocalDate(2027, 1, 31), Token))!.AsDecimal().ShouldBe(117.31m);
        (await catalog.GetAsync("uma_daily_mxn", new LocalDate(2027, 2, 1), Token)).ShouldBeNull("the UMA of 2027 is published by INEGI every year");
    }

    [Fact]
    [Trait("TST", "TST-079")]
    public async Task RF_TUR_009_CA1_the_seeded_days_of_mandatory_rest_are_the_ones_the_rules_of_the_seed_give()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var services = Catalog(database);
        var catalog = services.GetRequiredService<ILegalParameters>();

        // NRM-035 CA: 2027 holds 1-ene, 1-feb, 15-mar, 1-may, 16-sep, 15-nov and 25-dic, plus the federal election day, activable.
        var holidays2027 = await catalog.GetHolidaysAsync(2027, Token);
        holidays2027.Where(static holiday => !holiday.IsElection).Select(static holiday => holiday.Date).ShouldBe(
        [
            new LocalDate(2027, 1, 1), new LocalDate(2027, 2, 1), new LocalDate(2027, 3, 15), new LocalDate(2027, 5, 1),
            new LocalDate(2027, 9, 16), new LocalDate(2027, 11, 15), new LocalDate(2027, 12, 25),
        ]);
        holidays2027.Where(static holiday => holiday.IsElection).Select(static holiday => holiday.Date).ShouldBe([new LocalDate(2027, 6, 6)]);
        holidays2027.ShouldAllBe(static holiday => holiday.StateCode == null && holiday.LegalBasis.StartsWith("LFT 74 fr.", StringComparison.Ordinal));

        // Every seeded date of 2026–2030 is the date its rule (the holiday.* row of the same seed) gives, and every rule has its date: the seed and the
        // rules cannot drift apart (the dates are data, never constants, AI-01 invariant 7).
        string[] keys =
        [
            "holiday.new_year", "holiday.constitution", "holiday.benito_juarez", "holiday.labor_day", "holiday.independence", "holiday.revolution",
            "holiday.executive_transfer", "holiday.christmas",
        ];
        for (var year = 2026; year <= 2030; year++)
        {
            var expected = new List<(LocalDate, string)>();
            foreach (var key in keys)
            {
                var rule = (await catalog.GetAsync(key, new LocalDate(year, 1, 1), Token)).ShouldNotBeNull(key);
                rule.Level.ShouldBe(LegalLevel.Fixed);
                if (HolidayRule.Parse(rule.Value).DateIn(year) is { } date)
                {
                    expected.Add((date, key));
                }
            }

            var seeded = (await catalog.GetHolidaysAsync(year, Token)).Where(static holiday => !holiday.IsElection).Select(static holiday => (holiday.Date, holiday.Key));
            seeded.ShouldBe(expected.OrderBy(static day => day.Item1), $"{year}");
        }

        (await catalog.GetHolidaysAsync(2030, Token)).ShouldContain(static holiday => holiday.Key == "holiday.executive_transfer" && holiday.Date == new LocalDate(2030, 10, 1));
        (await catalog.GetHolidaysAsync(2031, Token)).ShouldBeEmpty("the platform publishes the following years");
    }

    [Fact]
    [Trait("TST", "TST-079")]
    public async Task RN_221_a_value_of_a_tenant_never_worsens_the_legal_minimum_in_force_on_its_date()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var services = Catalog(database);
        var improvements = services.GetRequiredService<ILegalImprovements>();

        async Task<LegalImprovementCheck> CheckAsync(string key, string value, int year) =>
            await improvements.CheckAsync(key, JsonDocument.Parse(value).RootElement, new LocalDate(year, 6, 15), Token);

        // 44 hours improve the 48 of 2026 and worsen the 40 of 2030 (01 §5.1, the reform in steps): the check is by the date of the value.
        (await CheckAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, "44", 2026)).Outcome.ShouldBe(LegalImprovementOutcome.Accepted);
        var worse = await CheckAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, "44", 2030);
        worse.Outcome.ShouldBe(LegalImprovementOutcome.BelowLegalMinimum);
        worse.ErrorCode.ShouldBe("LegalMinimumViolation");
        worse.Message.ShouldBe("Supera el máximo legal (40, LFT 59; T2): la empresa solo puede mejorarlo para el trabajador (RN-221).");

        // Art. 76: 12 days in the first year are the minimum; 10 are not.
        (await CheckAsync(LegalParameterKeys.VacationDaysBySeniority, """{"1":10,"2":14,"3":16,"4":18,"5":20,"6-10":22,"11-15":24,"16-20":26,"21-25":28,"26-30":30,"31-35":32,"thereafter":{"everyYears":5,"addDays":2}}""", 2026))
            .Outcome.ShouldBe(LegalImprovementOutcome.BelowLegalMinimum);

        // The instrument of the STPS and an informative value are not the tenant's; a key outside the catalogue is a policy of the company only.
        var locked = await CheckAsync(LegalParameterKeys.RegistrationGracePeriodDays, "30", 2026);
        locked.Outcome.ShouldBe(LegalImprovementOutcome.Locked);
        locked.ErrorCode.ShouldBe("RegulatoryParameterLocked");
        (await CheckAsync("fine_registration_uma", """{"min":1,"max":2,"perAffectedWorker":true}""", 2026)).Outcome.ShouldBe(LegalImprovementOutcome.Locked);
        (await CheckAsync("company_only_policy", "1", 2026)).Outcome.ShouldBe(LegalImprovementOutcome.Accepted);
    }

    [Fact]
    [Trait("TST", "TST-079")]
    public async Task RF_PLT_008_a_set_that_is_not_published_never_takes_effect()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using (var connection = await database.OpenAsync())
        {
            // A set waiting for its second approval and a withdrawn one, both with another value for 2027 and an instant of publication later than the
            // seed's: without the filter by status they would win (the later set wins), so only that filter keeps them out (MAJOR of #98). The workflow
            // trigger of 060_platform.sql no longer lets a set that is not published carry an instant; the test turns it off to prove that the reading
            // does not depend on it (two barriers, not one).
            foreach (var (code, status) in new[] { ("LFT-2027-DRAFT", "PendingSecondApproval"), ("LFT-2027-OLD", "Withdrawn") })
            {
                // The rows go into a draft (the triggers of 060_platform.sql), then the set takes its status.
                await RlsCoverageTests.ExecuteAsync(connection, $"""
                    DECLARE @set uniqueidentifier = NEWID();
                    INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES (@set, '{code}', N'Prueba', N'Prueba', 'Draft', NEWID());
                    INSERT INTO plat.RegulatoryParameter (Id, ParameterSetId, [Key], ValueJson, ValidFrom, ValidTo, [Level], ImprovementDirection, LegalBasis, SourceRef)
                    VALUES (NEWID(), @set, 'weekly_max_ordinary_hours', N'47', '2027-01-01', '2028-01-01', 'M', 'Lower', N'Prueba', N'Prueba');
                    DISABLE TRIGGER plat.TR_RegulatoryParameterSet_Workflow ON plat.RegulatoryParameterSet;
                    UPDATE plat.RegulatoryParameterSet SET Status = '{status}', FirstApprovedByUserId = NEWID(), PublishedAtUtc = DATEADD(day, 1, SYSUTCDATETIME())
                    WHERE Id = @set;
                    ENABLE TRIGGER plat.TR_RegulatoryParameterSet_Workflow ON plat.RegulatoryParameterSet;
                    """);
            }
        }

        await using var services = Catalog(database);
        (await HoursAsync(services.GetRequiredService<ILegalParameters>(), LegalParameterKeys.WeeklyMaxOrdinaryHours, 2027, 6, 1)).ShouldBe(46);
    }

    [Fact]
    public async Task RN_048_a_later_published_set_replaces_the_election_day_instead_of_adding_another()
    {
        // MAJOR of #98: the federal election of 2027 moves to 13-jun; a correction set publishes it, and 6-jun stops being a day of rest.
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using (var connection = await database.OpenAsync())
        {
            await RlsCoverageTests.ExecuteAsync(connection, """
                DECLARE @set uniqueidentifier = NEWID();
                INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES (@set, 'LFT-2027-ELECCION', N'Prueba', N'Prueba', 'Draft', NEWID());
                INSERT INTO plat.StatutoryHoliday (Id, HolidayDate, [Key], Scope, StateCode, IsElection, LegalBasis, ParameterSetId)
                VALUES (NEWID(), '2027-06-13', 'holiday.election', 'National', NULL, 1, N'LFT 74 fr. IX', @set);
                """ + Publish("@set", "DATEADD(day, 1, SYSUTCDATETIME())"));
        }

        await using var services = Catalog(database);
        var holidays = await services.GetRequiredService<ILegalParameters>().GetHolidaysAsync(2027, Token);

        holidays.Where(static holiday => holiday.IsElection).Select(static holiday => holiday.Date).ShouldBe([new LocalDate(2027, 6, 13)]);
        holidays.Count(static holiday => !holiday.IsElection).ShouldBe(7);
    }

    [Fact]
    public async Task The_seeds_are_idempotent()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        var before = await SnapshotAsync(connection);
        before.Parameters.ShouldBe(92);
        before.Holidays.ShouldBe(38);

        var report = await new DatabaseMigrator([new PlatformSchemaMigration(), new OrganizationSchemaMigration()], TestDatabase.Classification)
            .MigrateAsync(database.ConnectionString, Token);

        report.Seeds.ShouldBe(SeedScriptsReader.ScriptNames.Count);
        SeedScriptsReader.ScriptNames.ShouldBe(["db/seed/plat/010_lft_2026_05.sql", "db/seed/plat/020_authority_export_templates.sql"]);
        (await SnapshotAsync(connection)).ShouldBe(before, "a second run inserts nothing and keeps the ids of the rows (a result keeps the id of its version)");
    }

    [Theory]
    // The seeds never write into a published set (MINORs of #98): if the set and its seed no longer agree (a seed edited after its publication, or a row
    // changed by someone who disabled the triggers), the migration stops instead of changing a published version (RN-222). The comparison is exact: a
    // change only of case, or only of a trailing space, counts.
    [InlineData("UPDATE plat.RegulatoryParameter SET ValueJson = N'47' WHERE [Key] = 'weekly_max_ordinary_hours' AND ValidFrom = '2027-01-01';", 50001)]
    [InlineData("DELETE FROM plat.RegulatoryParameter WHERE [Key] = 'uma_daily_mxn';", 50001)]
    [InlineData("UPDATE plat.RegulatoryParameter SET ValueJson = N'\"Most_Favorable\"' WHERE [Key] = 'week_crossing_rule';", 50001)]
    [InlineData("UPDATE plat.RegulatoryParameter SET LegalBasis = LegalBasis + N' ' WHERE [Key] = 'week_start_day';", 50001)]
    [InlineData("UPDATE plat.RegulatoryParameter SET ValueJson = N'{\"rule\":\"fixed\",\"month\":1,\"day\":1}' WHERE [Key] = 'holiday.new_year';", 50001)]
    [InlineData("DELETE FROM plat.StatutoryHoliday WHERE HolidayDate = '2027-06-06';", 50002)]
    [InlineData("UPDATE plat.StatutoryHoliday SET HolidayDate = '2027-06-13' WHERE HolidayDate = '2027-06-06';", 50002)]
    [InlineData("UPDATE plat.StatutoryHoliday SET LegalBasis = N'lft 74 fr. I' WHERE HolidayDate = '2027-01-01';", 50002)]
    public async Task A_published_set_that_no_longer_matches_its_seed_stops_the_migration(string tampering, int error)
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        await RlsCoverageTests.ExecuteAsync(connection, $"""
            DISABLE TRIGGER plat.TR_RegulatoryParameter_DraftOnly ON plat.RegulatoryParameter;
            DISABLE TRIGGER plat.TR_StatutoryHoliday_DraftOnly ON plat.StatutoryHoliday;
            {tampering}
            ENABLE TRIGGER plat.TR_RegulatoryParameter_DraftOnly ON plat.RegulatoryParameter;
            ENABLE TRIGGER plat.TR_StatutoryHoliday_DraftOnly ON plat.StatutoryHoliday;
            """);
        var before = await SnapshotAsync(connection);

        var failure = await Should.ThrowAsync<SqlException>(() => new DatabaseMigrator([new PlatformSchemaMigration(), new OrganizationSchemaMigration()], TestDatabase.Classification)
            .MigrateAsync(database.ConnectionString, Token));

        failure.Number.ShouldBe(error);
        failure.Message.ShouldContain("un set nuevo");
        (await SnapshotAsync(connection)).ShouldBe(before, "the seed wrote nothing");
    }

    [Fact]
    public async Task A_database_without_the_catalogue_is_not_seeded()
    {
        // The seeds do nothing when the migration of plat did not run (the tests that only need other schemas).
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT OBJECT_ID(N'plat.RegulatoryParameter', N'U');";
        (await command.ExecuteScalarAsync(Token)).ShouldBe(DBNull.Value);
    }

    [Fact]
    public async Task SEC_004_the_application_creates_drafts_and_moves_their_status_but_never_edits_or_deletes_the_catalogue()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            foreach (var table in new[] { "plat.RegulatoryParameterSet", "plat.RegulatoryParameter", "plat.StatutoryHoliday", "plat.AuthorityExportTemplate" })
            {
                await RlsCoverageTests.ExecuteAsync(connection, $"SELECT COUNT(*) FROM {table};");
            }

            // What the workflow of the two approvals needs: a draft with its rows, and the columns of its status.
            await RlsCoverageTests.ExecuteAsync(connection, """
                DECLARE @set uniqueidentifier = '11111111-1111-1111-1111-111111111111';
                INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES (@set, 'X-DRAFT', N'x', N'x', 'Draft', NEWID());
                INSERT INTO plat.RegulatoryParameter (Id, ParameterSetId, [Key], ValueJson, ValidFrom, [Level], LegalBasis, SourceRef)
                VALUES (NEWID(), @set, 'k', N'1', '2027-01-01', 'I', N'x', N'x');
                INSERT INTO plat.StatutoryHoliday (Id, HolidayDate, [Key], Scope, IsElection, LegalBasis, ParameterSetId)
                VALUES (NEWID(), '2031-01-01', 'holiday.new_year', 'National', 0, N'x', @set);
                UPDATE plat.RegulatoryParameterSet SET Status = 'PendingSecondApproval', FirstApprovedByUserId = NEWID() WHERE Id = @set;
                """);

            // 229: no permission on the object; 230: no permission on the column (the set grants UPDATE only of its status columns).
            foreach (var (statement, error) in new[]
            {
                ("UPDATE plat.RegulatoryParameter SET ValueJson = N'47' WHERE [Key] = 'weekly_max_ordinary_hours';", 229),
                ("DELETE FROM plat.RegulatoryParameter;", 229),
                ("UPDATE plat.RegulatoryParameterSet SET Description = N'otra' WHERE Code = 'X-DRAFT';", 230),
                ("DELETE FROM plat.RegulatoryParameterSet WHERE Code = 'X-DRAFT';", 229),
                ("UPDATE plat.StatutoryHoliday SET HolidayDate = '2031-01-02';", 229),
                ("DELETE FROM plat.StatutoryHoliday;", 229),
                ("INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId) SELECT NEWID(), 'X', 1, N'{}', '2027-01-01', 'Draft', Id FROM plat.RegulatoryParameterSet WHERE Code = 'X-DRAFT';", 229),
            })
            {
                (await Should.ThrowAsync<SqlException>(() => RlsCoverageTests.ExecuteAsync(connection, statement))).Number.ShouldBe(error, statement);
            }
        }
    }

    [Theory]
    // 060_platform.sql: a published set does not change, even for the owner of the database; its rows only change while it is a draft (RN-222).
    [InlineData("UPDATE plat.RegulatoryParameterSet SET Description = N'otra' WHERE Code = 'LFT-2026-05';", 51001)]
    [InlineData("UPDATE plat.RegulatoryParameterSet SET Status = 'Withdrawn' WHERE Code = 'LFT-2026-05';", 51001)]
    [InlineData("UPDATE plat.RegulatoryParameter SET ValueJson = N'47' WHERE [Key] = 'weekly_max_ordinary_hours';", 51002)]
    [InlineData("DELETE FROM plat.RegulatoryParameter WHERE [Key] = 'uma_daily_mxn';", 51002)]
    [InlineData("INSERT INTO plat.RegulatoryParameter (Id, ParameterSetId, [Key], ValueJson, ValidFrom, [Level], LegalBasis, SourceRef) SELECT NEWID(), Id, 'k', N'1', '2031-01-01', 'I', N'x', N'x' FROM plat.RegulatoryParameterSet WHERE Code = 'LFT-2026-05';", 51002)]
    [InlineData("UPDATE plat.StatutoryHoliday SET HolidayDate = '2027-06-13' WHERE HolidayDate = '2027-06-06';", 51002)]
    [InlineData("INSERT INTO plat.StatutoryHoliday (Id, HolidayDate, [Key], Scope, IsElection, LegalBasis, ParameterSetId) SELECT NEWID(), '2031-01-01', 'holiday.new_year', 'National', 0, N'x', Id FROM plat.RegulatoryParameterSet WHERE Code = 'LFT-2026-05';", 51002)]
    public async Task The_triggers_keep_a_published_set_as_it_was_published_even_for_the_owner(string statement, int error)
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();

        (await Should.ThrowAsync<SqlException>(() => RlsCoverageTests.ExecuteAsync(connection, statement))).Number.ShouldBe(error, statement);
    }

    [Fact]
    public async Task A_published_set_is_never_deleted_and_an_approved_one_no_longer_takes_rows()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        await RlsCoverageTests.ExecuteAsync(connection, """
            INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES ('22222222-2222-2222-2222-222222222222', 'X-EMPTY', N'x', N'x', 'Draft', NEWID());
            """ + Publish("'22222222-2222-2222-2222-222222222222'") + """
            INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES ('33333333-3333-3333-3333-333333333333', 'X-APPROVED', N'x', N'x', 'Draft', NEWID());
            UPDATE plat.RegulatoryParameterSet SET Status = 'PendingSecondApproval', FirstApprovedByUserId = NEWID() WHERE Code = 'X-APPROVED';
            """);

        (await Should.ThrowAsync<SqlException>(() => RlsCoverageTests.ExecuteAsync(connection, "DELETE FROM plat.RegulatoryParameterSet WHERE Code = 'X-EMPTY';"))).Number.ShouldBe(51001);
        (await Should.ThrowAsync<SqlException>(() => RlsCoverageTests.ExecuteAsync(connection, """
            INSERT INTO plat.RegulatoryParameter (Id, ParameterSetId, [Key], ValueJson, ValidFrom, [Level], LegalBasis, SourceRef)
            VALUES (NEWID(), '33333333-3333-3333-3333-333333333333', 'k', N'1', '2031-01-01', 'I', N'x', N'x');
            """))).Number.ShouldBe(51002, "an approved set no longer changes: the second approver approves what the first one saw");
    }

    [Fact]
    [Trait("TST", "TST-079")]
    public async Task RF_PLT_008_CA2_the_database_only_moves_a_set_through_the_two_approvals_even_for_the_owner()
    {
        // MAJOR of #99: the handlers are not the only barrier. A set is born a clean draft with its author and only moves forward: first approval, second
        // approval by another person, publication with both; or it is withdrawn. Never back to a draft to change its rows, never another approver or author.
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        const string First = "'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'";
        const string Second = "'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb'";
        await RlsCoverageTests.ExecuteAsync(connection, $"""
            INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES (NEWID(), 'X-DRAFT', N'x', N'x', 'Draft', NEWID());
            INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES (NEWID(), 'X-PENDING', N'x', N'x', 'Draft', NEWID());
            UPDATE plat.RegulatoryParameterSet SET Status = 'PendingSecondApproval', FirstApprovedByUserId = {First} WHERE Code = 'X-PENDING';
            INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES (NEWID(), 'X-SECOND', N'x', N'x', 'Draft', NEWID());
            UPDATE plat.RegulatoryParameterSet SET Status = 'PendingSecondApproval', FirstApprovedByUserId = {First} WHERE Code = 'X-SECOND';
            UPDATE plat.RegulatoryParameterSet SET SecondApprovedByUserId = {Second} WHERE Code = 'X-SECOND';
            INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES (NEWID(), 'X-WITHDRAWN', N'x', N'x', 'Draft', NEWID());
            UPDATE plat.RegulatoryParameterSet SET Status = 'Withdrawn' WHERE Code = 'X-WITHDRAWN';
            """);

        foreach (var (statement, why) in new (string, string)[]
        {
            ($"INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, FirstApprovedByUserId) VALUES (NEWID(), 'Y', N'y', N'y', 'PendingSecondApproval', {First});", "a set is born a draft"),
            ($"INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId, FirstApprovedByUserId) VALUES (NEWID(), 'Z', N'z', N'z', 'Draft', NEWID(), {First});", "a draft is born without approvers"),
            ("INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status) VALUES (NEWID(), 'V', N'v', N'v', 'Draft');", "a set is born with its author (UX-121)"),
            ("UPDATE plat.RegulatoryParameterSet SET CreatedByUserId = NEWID() WHERE Code = 'X-DRAFT';", "the author never changes"),
            ("UPDATE plat.RegulatoryParameterSet SET CreatedByUserId = NULL WHERE Code = 'X-DRAFT';", "the author is never taken away"),
            ("INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, PublishedAtUtc) VALUES (NEWID(), 'W', N'w', N'w', 'Published', SYSUTCDATETIME());", "nothing is born published"),
            ("UPDATE plat.RegulatoryParameterSet SET Status = 'Published', PublishedAtUtc = SYSUTCDATETIME() WHERE Code = 'X-DRAFT';", "a draft is never published without its approvals"),
            ($"UPDATE plat.RegulatoryParameterSet SET Status = 'Published', FirstApprovedByUserId = {First}, SecondApprovedByUserId = {Second}, PublishedAtUtc = SYSUTCDATETIME() WHERE Code = 'X-DRAFT';", "the approvals are two steps before the publication"),
            ("UPDATE plat.RegulatoryParameterSet SET Status = 'PendingSecondApproval' WHERE Code = 'X-DRAFT';", "the first approval has its approver"),
            ($"UPDATE plat.RegulatoryParameterSet SET FirstApprovedByUserId = {First} WHERE Code = 'X-DRAFT';", "a draft has no approver"),
            ("UPDATE plat.RegulatoryParameterSet SET Status = 'Draft', FirstApprovedByUserId = NULL WHERE Code = 'X-PENDING';", "an approved set never goes back to a draft to change its rows"),
            ("UPDATE plat.RegulatoryParameterSet SET FirstApprovedByUserId = NEWID() WHERE Code = 'X-PENDING';", "the first approver never changes"),
            ("UPDATE plat.RegulatoryParameterSet SET Status = 'Published', PublishedAtUtc = SYSUTCDATETIME() WHERE Code = 'X-PENDING';", "one approval does not publish"),
            ("UPDATE plat.RegulatoryParameterSet SET PublishedAtUtc = SYSUTCDATETIME() WHERE Code = 'X-PENDING';", "a set that is not published has no instant of publication"),
            ("UPDATE plat.RegulatoryParameterSet SET Description = N'otra' WHERE Code = 'X-PENDING';", "what was approved does not change"),
            ("UPDATE plat.RegulatoryParameterSet SET Code = 'X-OTHER' WHERE Code = 'X-PENDING';", "the code of an approved set does not change"),
            ("UPDATE plat.RegulatoryParameterSet SET SecondApprovedByUserId = NULL WHERE Code = 'X-SECOND';", "an approval is never taken back"),
            ("UPDATE plat.RegulatoryParameterSet SET SecondApprovedByUserId = NEWID() WHERE Code = 'X-SECOND';", "the second approver never changes"),
            ("UPDATE plat.RegulatoryParameterSet SET Status = 'Published', SecondApprovedByUserId = NEWID(), PublishedAtUtc = SYSUTCDATETIME() WHERE Code = 'X-SECOND';", "it is published with the approvals it had"),
            ($"UPDATE plat.RegulatoryParameterSet SET Status = 'Withdrawn', FirstApprovedByUserId = {Second}, SecondApprovedByUserId = NULL WHERE Code = 'X-SECOND';", "a withdrawal keeps its approvers"),
            ("UPDATE plat.RegulatoryParameterSet SET Status = 'Draft' WHERE Code = 'X-WITHDRAWN';", "a withdrawn set is withdrawn for good"),
            ($"UPDATE plat.RegulatoryParameterSet SET Status = 'PendingSecondApproval', FirstApprovedByUserId = {First} WHERE Code = 'X-WITHDRAWN';", "a withdrawn set is never approved"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => RlsCoverageTests.ExecuteAsync(connection, statement), why)).Number.ShouldBe(51003, why);
        }

        // What the workflow allows still works, and the refused statements left nothing behind.
        await RlsCoverageTests.ExecuteAsync(connection, """
            UPDATE plat.RegulatoryParameterSet SET Status = 'Published', PublishedAtUtc = SYSUTCDATETIME() WHERE Code = 'X-SECOND';
            UPDATE plat.RegulatoryParameterSet SET Status = 'Withdrawn' WHERE Code = 'X-PENDING';
            UPDATE plat.RegulatoryParameterSet SET Description = N'otra' WHERE Code = 'X-DRAFT';
            """);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT STRING_AGG(CONCAT(Code, ':', Status, ':', IIF(FirstApprovedByUserId IS NULL, 0, 1), IIF(SecondApprovedByUserId IS NULL, 0, 1)), ',')
                   WITHIN GROUP (ORDER BY Code)
            FROM plat.RegulatoryParameterSet WHERE Code LIKE 'X-%';
            """;
        ((string?)await command.ExecuteScalarAsync(Token))
            .ShouldBe("X-DRAFT:Draft:00,X-PENDING:Withdrawn:10,X-SECOND:Published:11,X-WITHDRAWN:Withdrawn:00");
    }

    [Fact]
    public async Task The_constraints_of_the_catalogue_refuse_what_06_forbids()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        var user = Guid.NewGuid();
        foreach (var (statement, why) in new (string, string)[]
        {
            ($"INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, FirstApprovedByUserId, SecondApprovedByUserId) VALUES (NEWID(), 'A', N'a', N'a', 'Draft', '{user}', '{user}');", "the second approver is another person"),
            ($"INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, SecondApprovedByUserId) VALUES (NEWID(), 'B', N'b', N'b', 'Draft', '{user}');", "never a second approval without the first"),
            ($"INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId, FirstApprovedByUserId) VALUES (NEWID(), 'E', N'e', N'e', 'PendingSecondApproval', '{user}', '{user}');", "whoever creates a version never approves it (UX-121)"),
            ($"INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId, FirstApprovedByUserId, SecondApprovedByUserId) VALUES (NEWID(), 'F', N'f', N'f', 'PendingSecondApproval', '{user}', NEWID(), '{user}');", "not as the second approver either"),
            ("INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status) VALUES (NEWID(), 'C', N'c', N'c', 'Published');", "a published set has its instant"),
            ("INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status) VALUES (NEWID(), 'D', N'd', N'd', 'published');", "the statuses are exact"),
            ("INSERT INTO plat.RegulatoryParameter (Id, ParameterSetId, [Key], ValueJson, ValidFrom, [Level], LegalBasis, SourceRef) SELECT NEWID(), Id, 'k', N'{', '2027-01-01', 'M', N'x', N'x' FROM plat.RegulatoryParameterSet;", "the value is JSON"),
            ("INSERT INTO plat.RegulatoryParameter (Id, ParameterSetId, [Key], ValueJson, ValidFrom, [Level], LegalBasis, SourceRef) SELECT NEWID(), Id, 'k', N'1', '2027-01-01', 'X', N'x', N'x' FROM plat.RegulatoryParameterSet;", "the levels of 01 §5"),
            ("INSERT INTO plat.RegulatoryParameter (Id, ParameterSetId, [Key], ValueJson, ValidFrom, ValidTo, [Level], LegalBasis, SourceRef) SELECT NEWID(), Id, 'k', N'1', '2027-01-01', '2027-01-01', 'M', N'x', N'x' FROM plat.RegulatoryParameterSet;", "a version is not empty"),
            ("INSERT INTO plat.StatutoryHoliday (Id, HolidayDate, [Key], Scope, StateCode, IsElection, LegalBasis, ParameterSetId) SELECT NEWID(), '2027-06-06', 'holiday.x', 'National', 'NL', 1, N'x', Id FROM plat.RegulatoryParameterSet;", "a national day has no state"),
            ("INSERT INTO plat.StatutoryHoliday (Id, HolidayDate, [Key], Scope, StateCode, IsElection, LegalBasis, ParameterSetId) SELECT NEWID(), '2027-06-06', 'holiday.x', 'State', 'NL', 0, N'x', Id FROM plat.RegulatoryParameterSet;", "only an election is local to a state"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => RlsCoverageTests.ExecuteAsync(connection, statement))).Number.ShouldBe(547, why);
        }
    }

    // The two approvals by different people and the publication, in the steps the workflow trigger of 060_platform.sql allows (RF-PLT-008 CA2).
    private static string Publish(string set, string publishedAt = "SYSUTCDATETIME()") => $"""
        UPDATE plat.RegulatoryParameterSet SET Status = 'PendingSecondApproval', FirstApprovedByUserId = NEWID() WHERE Id = {set};
        UPDATE plat.RegulatoryParameterSet SET SecondApprovedByUserId = NEWID() WHERE Id = {set};
        UPDATE plat.RegulatoryParameterSet SET Status = 'Published', PublishedAtUtc = {publishedAt} WHERE Id = {set};

        """;

    // The services of a host: the persistence (with the connection string of the database) and the Platform module.
    private static ServiceProvider Catalog(TestDatabase database) =>
        TestDatabase.BuildServices(database.ConnectionString, static services => services.AddLogging().AddPlatformModule());

    private static async Task<decimal?> HoursAsync(ILegalParameters catalog, string key, int year, int month, int day) =>
        (await catalog.GetAsync(key, new LocalDate(year, month, day), Token)).ShouldNotBeNull($"{key} on {year}-{month}-{day}").AsDecimal();

    private static async Task<(int Parameters, int Holidays, string Ids)> SnapshotAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM plat.RegulatoryParameter),
                   (SELECT COUNT(*) FROM plat.StatutoryHoliday),
                   (SELECT STRING_AGG(CONVERT(nvarchar(36), Id), ',') WITHIN GROUP (ORDER BY Id) FROM plat.RegulatoryParameter);
            """;
        await using var reader = await command.ExecuteReaderAsync(Token);
        await reader.ReadAsync(Token);
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2));
    }
}
