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
    public async Task RF_PLT_008_a_set_that_is_not_published_never_takes_effect()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using (var connection = await database.OpenAsync())
        {
            // A set waiting for its second approval and a withdrawn one, both with another value for 2027 and an instant of publication later than the
            // seed's: without the filter by status they would win (the later set wins), so only that filter keeps them out (MAJOR of #98).
            foreach (var (code, status) in new[] { ("LFT-2027-DRAFT", "PendingSecondApproval"), ("LFT-2027-OLD", "Withdrawn") })
            {
                await RlsCoverageTests.ExecuteAsync(connection, $"""
                    DECLARE @set uniqueidentifier = NEWID();
                    INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, FirstApprovedByUserId, PublishedAtUtc)
                    VALUES (@set, '{code}', N'Prueba', N'Prueba', '{status}', NEWID(), DATEADD(day, 1, SYSUTCDATETIME()));
                    INSERT INTO plat.RegulatoryParameter (Id, ParameterSetId, [Key], ValueJson, ValidFrom, ValidTo, [Level], ImprovementDirection, LegalBasis, SourceRef)
                    VALUES (NEWID(), @set, 'weekly_max_ordinary_hours', N'47', '2027-01-01', '2028-01-01', 'M', 'Lower', N'Prueba', N'Prueba');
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
                INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, FirstApprovedByUserId, SecondApprovedByUserId, PublishedAtUtc)
                VALUES (@set, 'LFT-2027-ELECCION', N'Prueba', N'Prueba', 'Published', NEWID(), NEWID(), DATEADD(day, 1, SYSUTCDATETIME()));
                INSERT INTO plat.StatutoryHoliday (Id, HolidayDate, [Key], Scope, StateCode, IsElection, LegalBasis, ParameterSetId)
                VALUES (NEWID(), '2027-06-13', 'holiday.election', 'National', NULL, 1, N'LFT 74 fr. IX', @set);
                """);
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
        SeedScriptsReader.ScriptNames.ShouldBe(["db/seed/plat/010_lft_2026_05.sql", "db/seed/plat/020_statutory_holidays.sql"]);
        (await SnapshotAsync(connection)).ShouldBe(before, "a second run inserts nothing and keeps the ids of the rows (a result keeps the id of its version)");
    }

    [Theory]
    // The seeds never write into a published set (MINOR of #98): if the set and its seed no longer agree (a seed edited after its publication, or a row
    // changed by hand), the migration stops instead of changing a published version (RN-222).
    [InlineData("UPDATE plat.RegulatoryParameter SET ValueJson = N'47' WHERE [Key] = 'weekly_max_ordinary_hours' AND ValidFrom = '2027-01-01';", 50001)]
    [InlineData("DELETE FROM plat.RegulatoryParameter WHERE [Key] = 'uma_daily_mxn';", 50001)]
    [InlineData("DELETE FROM plat.StatutoryHoliday WHERE HolidayDate = '2027-06-06';", 50002)]
    [InlineData("UPDATE plat.StatutoryHoliday SET HolidayDate = '2027-06-13' WHERE HolidayDate = '2027-06-06';", 50002)]
    public async Task A_published_set_that_no_longer_matches_its_seed_stops_the_migration(string tampering, int error)
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        await RlsCoverageTests.ExecuteAsync(connection, tampering);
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
    public async Task SEC_004_the_application_only_reads_the_catalogue()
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

            foreach (var statement in new[]
            {
                "UPDATE plat.RegulatoryParameter SET ValueJson = N'47' WHERE [Key] = 'weekly_max_ordinary_hours';",
                "DELETE FROM plat.RegulatoryParameter;",
                "UPDATE plat.RegulatoryParameterSet SET Status = 'Withdrawn';",
                "INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status) VALUES (NEWID(), 'X', N'X', N'X', 'Draft');",
                "DELETE FROM plat.StatutoryHoliday;",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => RlsCoverageTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }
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
