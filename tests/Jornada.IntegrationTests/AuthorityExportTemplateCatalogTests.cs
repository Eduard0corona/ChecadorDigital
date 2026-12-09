using System.Security.Cryptography;
using Jornada.DbMigrator;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Exports;
using Jornada.Modules.Platform.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The catalogue of authority export templates of <c>plat</c> (BLK-F1-029 part 29c; 06 ENT-AuthorityExportTemplate, RN-242, RF-AUT-006): the migrator
/// seeds the own format <c>JORNADA-PROPIA</c> v1, <see cref="IAuthorityExportTemplates"/> offers it while the catalogue names no other template, and the
/// trigger of 060_platform.sql keeps every version as it was written, even for the owner of the database. Real SQL Server 2022.
/// </summary>
public sealed class AuthorityExportTemplateCatalogTests(SqlServerFixture sql)
{
    private const string OwnFormat = "Code = 'JORNADA-PROPIA' AND Version = 1";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_own_format_is_seeded_and_is_the_template_in_force_while_the_catalogue_names_none()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var services = Catalog(database);
        await using var context = new PlatformDbContext(PlatformDatabase.Options(await AppLoginAsync(database)));
        var templates = new SqlAuthorityExportTemplates(context, services.GetRequiredService<ILegalParameters>());

        var choices = await templates.GetChoicesAsync(new LocalDate(2027, 3, 10), Token);

        var own = choices.ShouldHaveSingleItem();
        (own.Code, own.Version, own.ValidFrom, own.ValidTo, own.InForce).ShouldBe(("JORNADA-PROPIA", 1, new LocalDate(1970, 1, 1), (LocalDate?)null, true));
        var template = (await templates.FindAsync(own.Id, Token)).ShouldNotBeNull();
        template.Definition.Files.Select(static file => file.Name).ShouldBe(["jornadas", "marcajes", "trabajadores"]);
        (await templates.FindAsync(Guid.NewGuid(), Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_draft_is_never_offered_nor_found_and_a_retired_version_is_still_found_for_the_exports_made_with_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using (var owner = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(owner, $"""
                INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId)
                SELECT '44444444-4444-4444-4444-444444444444', 'STPS-prueba', 1, DefinitionJson, '2027-01-01', 'Draft', ParameterSetId
                FROM plat.AuthorityExportTemplate WHERE {OwnFormat};
                INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId)
                SELECT '55555555-5555-5555-5555-555555555555', 'STPS-prueba', 2, DefinitionJson, '2026-01-01', 'Draft', ParameterSetId
                FROM plat.AuthorityExportTemplate WHERE {OwnFormat};
                UPDATE plat.AuthorityExportTemplate SET Status = 'Published' WHERE Id = '55555555-5555-5555-5555-555555555555';
                UPDATE plat.AuthorityExportTemplate SET Status = 'Retired' WHERE Id = '55555555-5555-5555-5555-555555555555';
                """);
        }

        await using var services = Catalog(database);
        await using var context = new PlatformDbContext(PlatformDatabase.Options(await AppLoginAsync(database)));
        var templates = new SqlAuthorityExportTemplates(context, services.GetRequiredService<ILegalParameters>());

        (await templates.GetChoicesAsync(new LocalDate(2027, 3, 10), Token)).Select(static choice => choice.Code).ShouldBe(["JORNADA-PROPIA"]);
        (await templates.FindAsync(Guid.Parse("44444444-4444-4444-4444-444444444444"), Token)).ShouldBeNull();
        (await templates.FindAsync(Guid.Parse("55555555-5555-5555-5555-555555555555"), Token)).ShouldNotBeNull().Code.ShouldBe("STPS-prueba");
    }

    [Fact]
    public async Task A_published_version_whose_definition_no_longer_fits_the_vocabulary_is_unfit_and_never_read_as_missing()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using (var owner = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(owner, $$"""
                INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId)
                SELECT '66666666-6666-6666-6666-666666666666', 'STPS-vieja', 1, N'{ "files": [] }', '2026-01-01', 'Draft', ParameterSetId
                FROM plat.AuthorityExportTemplate WHERE {{OwnFormat}};
                UPDATE plat.AuthorityExportTemplate SET Status = 'Published' WHERE Id = '66666666-6666-6666-6666-666666666666';
                """);
        }

        await using var services = Catalog(database);
        await using var context = new PlatformDbContext(PlatformDatabase.Options(await AppLoginAsync(database)));
        var templates = new SqlAuthorityExportTemplates(context, services.GetRequiredService<ILegalParameters>());

        // Its own type: the generation fails the export at once with it, and retries the InvalidOperationException of a transient failure of SQL.
        var unfit = await Should.ThrowAsync<AuthorityExportTemplateUnfitException>(() => templates.FindAsync(Guid.Parse("66666666-6666-6666-6666-666666666666"), Token));
        unfit.Message.ShouldContain("STPS-vieja v1");
    }

    [Fact]
    public async Task The_seed_is_idempotent_and_keeps_the_id_of_the_version()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        var before = await OwnFormatIdAsync(connection);

        await new DatabaseMigrator([new PlatformSchemaMigration(), new OrganizationSchemaMigration()], TestDatabase.Classification)
            .MigrateAsync(database.ConnectionString, Token);

        (await OwnFormatIdAsync(connection)).ShouldBe(before, "an export keeps the id of the version it was generated with");
    }

    [Theory]
    // The seed never writes into a published version: if the row and the seed no longer agree, the migration stops (RN-242: a change is a new version).
    [InlineData("UPDATE plat.AuthorityExportTemplate SET DefinitionJson = DefinitionJson + N' ' WHERE " + OwnFormat + ";")]
    [InlineData("UPDATE plat.AuthorityExportTemplate SET ValidFrom = '2026-01-01' WHERE " + OwnFormat + ";")]
    [InlineData("UPDATE plat.AuthorityExportTemplate SET ValidTo = '2030-01-01' WHERE " + OwnFormat + ";")]
    [InlineData("UPDATE plat.AuthorityExportTemplate SET Status = 'Draft' WHERE " + OwnFormat + ";")]
    public async Task A_seeded_version_that_no_longer_matches_its_seed_stops_the_migration(string tampering)
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        await AppendOnlyTests.ExecuteAsync(connection, $"""
            DISABLE TRIGGER plat.TR_AuthorityExportTemplate_Lifecycle ON plat.AuthorityExportTemplate;
            {tampering}
            ENABLE TRIGGER plat.TR_AuthorityExportTemplate_Lifecycle ON plat.AuthorityExportTemplate;
            """);

        var failure = await Should.ThrowAsync<SqlException>(() => new DatabaseMigrator([new PlatformSchemaMigration(), new OrganizationSchemaMigration()], TestDatabase.Classification)
            .MigrateAsync(database.ConnectionString, Token));

        failure.Number.ShouldBe(50003);
        failure.Message.ShouldContain("versión nueva");
    }

    [Theory]
    // 060_platform.sql: a version is born a draft, only its status moves forward, and it is never deleted, even by the owner of the database.
    [InlineData("UPDATE plat.AuthorityExportTemplate SET DefinitionJson = N'{}' WHERE " + OwnFormat + ";", 51005)]
    [InlineData("UPDATE plat.AuthorityExportTemplate SET ValidTo = '2030-01-01' WHERE " + OwnFormat + ";", 51005)]
    [InlineData("UPDATE plat.AuthorityExportTemplate SET ValidFrom = '1971-01-01' WHERE " + OwnFormat + ";", 51005)]
    [InlineData(
        "INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES ('99999999-9999-9999-9999-999999999999', "
        + "'LFT-OTRO', N'Prueba', N'Prueba', 'Draft', NEWID()); UPDATE plat.AuthorityExportTemplate SET ParameterSetId = '99999999-9999-9999-9999-999999999999' "
        + "WHERE " + OwnFormat + ";",
        51005)]
    [InlineData("UPDATE plat.AuthorityExportTemplate SET Code = 'OTRA' WHERE " + OwnFormat + ";", 51005)]
    [InlineData("UPDATE plat.AuthorityExportTemplate SET Version = 9 WHERE " + OwnFormat + ";", 51005)]
    [InlineData("UPDATE plat.AuthorityExportTemplate SET Status = 'Draft' WHERE " + OwnFormat + ";", 51005)]
    [InlineData("UPDATE plat.AuthorityExportTemplate SET Id = NEWID() WHERE " + OwnFormat + ";", 51004)]
    [InlineData("DELETE FROM plat.AuthorityExportTemplate WHERE " + OwnFormat + ";", 51004)]
    [InlineData("INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId) SELECT NEWID(), 'X', 1, N'{}', '2027-01-01', 'Published', ParameterSetId FROM plat.AuthorityExportTemplate WHERE " + OwnFormat + ";", 51005)]
    public async Task The_trigger_keeps_each_version_as_it_was_written_even_for_the_owner(string statement, int error)
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(error, statement);
    }

    [Fact]
    public async Task A_draft_is_published_or_retired_and_a_published_version_is_retired_but_nothing_goes_back()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync();
        await AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId)
            SELECT '66666666-6666-6666-6666-666666666666', 'STPS-prueba', 1, DefinitionJson, '2027-01-01', 'Draft', ParameterSetId
            FROM plat.AuthorityExportTemplate WHERE {OwnFormat};
            INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId)
            SELECT '77777777-7777-7777-7777-777777777777', 'STPS-prueba', 2, DefinitionJson, '2028-01-01', 'Draft', ParameterSetId
            FROM plat.AuthorityExportTemplate WHERE {OwnFormat};
            UPDATE plat.AuthorityExportTemplate SET Status = 'Published' WHERE Id = '66666666-6666-6666-6666-666666666666';
            UPDATE plat.AuthorityExportTemplate SET Status = 'Retired' WHERE Id = '66666666-6666-6666-6666-666666666666';
            UPDATE plat.AuthorityExportTemplate SET Status = 'Retired' WHERE Id = '77777777-7777-7777-7777-777777777777';
            """);

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, "UPDATE plat.AuthorityExportTemplate SET Status = 'Published' WHERE Id = '66666666-6666-6666-6666-666666666666';"))).Number.ShouldBe(51005);
    }

    [Fact]
    public async Task SEC_004_the_application_creates_drafts_and_moves_their_status_but_never_edits_or_deletes_a_template()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = new SqlConnection(await AppLoginAsync(database));
        await connection.OpenAsync(Token);

        // What the endpoints of the platform need (BLK-F1-029 part 29c-2): read, insert a draft and publish it.
        await AppendOnlyTests.ExecuteAsync(connection, "SELECT COUNT(*) FROM plat.AuthorityExportTemplate;");
        await AppendOnlyTests.ExecuteAsync(connection, """
            INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId)
            SELECT '88888888-8888-8888-8888-888888888888', 'APP', 1, N'{}', '2027-01-01', 'Draft', Id FROM plat.RegulatoryParameterSet WHERE Code = 'LFT-2026-05';
            UPDATE plat.AuthorityExportTemplate SET Status = 'Published' WHERE Id = '88888888-8888-8888-8888-888888888888';
            """);

        // 229: no permission on the object; 230: no permission on the column (only the status is granted); 51005: the trigger, because the INSERT the
        // application holds only lets a draft in (MINOR of #296: the grant alone would let a version be born published).
        foreach (var (statement, error) in new[]
        {
            ("UPDATE plat.AuthorityExportTemplate SET DefinitionJson = N'{ }' WHERE Code = 'APP';", 230),
            ("UPDATE plat.AuthorityExportTemplate SET ValidTo = '2030-01-01' WHERE Code = 'APP';", 230),
            ("UPDATE plat.AuthorityExportTemplate SET ValidFrom = '2027-02-01' WHERE Code = 'APP';", 230),
            ("DELETE FROM plat.AuthorityExportTemplate WHERE Code = 'APP';", 229),
            ("""
             INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId)
             SELECT NEWID(), 'APP', 2, N'{}', '2028-01-01', 'Published', Id FROM plat.RegulatoryParameterSet WHERE Code = 'LFT-2026-05';
             """, 51005),
            ("""
             INSERT INTO plat.AuthorityExportTemplate (Id, Code, Version, DefinitionJson, ValidFrom, Status, ParameterSetId)
             SELECT NEWID(), 'APP', 3, N'{}', '2029-01-01', 'Retired', Id FROM plat.RegulatoryParameterSet WHERE Code = 'LFT-2026-05';
             """, 51005),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(error, statement);
        }
    }

    private static async Task<Guid> OwnFormatIdAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT Id FROM plat.AuthorityExportTemplate WHERE {OwnFormat} AND Status = 'Published';";
        return (Guid)(await command.ExecuteScalarAsync(Token)).ShouldNotBeNull();
    }

    // The services of a host: the persistence (with the connection string of the database) and the Platform module.
    private static ServiceProvider Catalog(TestDatabase database) =>
        TestDatabase.BuildServices(database.ConnectionString, static services => services.AddLogging().AddPlatformModule());

    private static async Task<string> AppLoginAsync(TestDatabase database)
    {
        var login = "tpl_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE jornada_app_role ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }
}
