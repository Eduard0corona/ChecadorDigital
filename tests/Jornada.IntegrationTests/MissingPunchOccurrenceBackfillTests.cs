using Jornada.DbMigrator;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The backfill of <c>att.MissingPunch.OccurrenceId</c> (06 ENT-MissingPunch: <c>OccurrenceId = Id</c> on the rows with <c>NULL</c>, deterministic and
/// idempotent; RN-025, D59; BLK-F1-017 part 17d-3a) over SQL Server with row-level security on: the migrator runs it right after the migrations of
/// <c>att</c>, tenant by tenant of <c>plat.Tenant</c>, on every run, so running it again fills what the code of the previous version left without an
/// occurrence while both versions ran, and changes nothing else.
/// </summary>
public sealed class MissingPunchOccurrenceBackfillTests(SqlServerFixture sql)
{
    /// <summary>The migration before the column: the schema the code of the previous version runs against.</summary>
    private const string BeforeTheColumn = "20261206171646_WorkdayOpenUntil";

    private static readonly Guid Employee = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_025_the_backfill_gives_each_row_without_an_occurrence_its_id_in_every_tenant_keeps_the_others_and_a_second_run_changes_nothing()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPlatform: true, withAttendance: true);
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantB.Value, "Tenant B");

        // Tenant B is being closed: its rows stay until the purge, so it is backfilled too.
        await using (var owner = await database.OpenAsync())
        {
            (await ExecuteAsync(owner, $"UPDATE plat.Tenant SET Status = 'Offboarding' WHERE Id = '{TestDatabase.TenantB.Value}';")).ShouldBe(1);
        }

        // Tenant A: an open row and a resolved one without an occurrence, one escalated with its own, and more than a batch of rows without one; tenant B: one.
        var kept = Guid.Parse("0199c000-0000-7000-8000-00000000c0c0");
        var keptOccurrence = Guid.Parse("0199c000-0000-7000-8000-00000000c0c1");
        await using (var a = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await ExecuteAsync(a, Missing(Guid.Parse("0199c000-0000-7000-8000-00000000c0a1"), "'Open'", "NULL"))).ShouldBe(1);
            (await ExecuteAsync(a, Missing(Guid.Parse("0199c000-0000-7000-8000-00000000c0a2"), "'ResolvedByPunch'", "NULL"))).ShouldBe(1);
            (await ExecuteAsync(a, Missing(kept, "'Open'", $"'{keptOccurrence}'", escalated: "'2027-03-12T04:00:00'"))).ShouldBe(1);
            (await ExecuteAsync(a, ManyWithoutOccurrence(MissingPunchOccurrenceBackfill.BatchSize + 500))).ShouldBe(MissingPunchOccurrenceBackfill.BatchSize + 500);
        }

        await using (var b = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await ExecuteAsync(b, Missing(Guid.Parse("0199c000-0000-7000-8000-00000000c0b1"), "'Open'", "NULL"))).ShouldBe(1);
        }

        // Control: row-level security exempts no one, so an UPDATE of the owner without a tenant (what a migration would run) reaches no row.
        await using (var owner = await database.OpenAsync())
        {
            (await ExecuteAsync(owner, "UPDATE att.MissingPunch SET OccurrenceId = Id WHERE OccurrenceId IS NULL;")).ShouldBe(0);
        }

        var tenants = await TenantIdsReader.ReadAsync(database.ConnectionString, Token);
        tenants.ShouldBe([TestDatabase.TenantA, TestDatabase.TenantB]);
        (await AttendanceModule.BackfillMissingPunchOccurrencesAsync(database.ConnectionString, tenants, Token))
            .ShouldBe(MissingPunchOccurrenceBackfill.BatchSize + 500 + 2 + 1);

        var first = await RowsAsync(database, TestDatabase.TenantA);
        first.Count.ShouldBe(MissingPunchOccurrenceBackfill.BatchSize + 500 + 3);
        first.Where(row => row.Id != kept).ShouldAllBe(static row => row.OccurrenceId == row.Id);
        first.Single(row => row.Id == kept).OccurrenceId.ShouldBe(keptOccurrence, "a row with an occurrence keeps it");
        var other = (await RowsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        other.OccurrenceId.ShouldBe(other.Id);

        // Again, as the migrator does on its next run: nothing left to fill, no row written.
        (await AttendanceModule.BackfillMissingPunchOccurrencesAsync(database.ConnectionString, tenants, Token)).ShouldBe(0);
        await new MissingPunchOccurrencesMigration(NullLogger<MissingPunchOccurrencesMigration>.Instance).ApplyAsync(database.ConnectionString, Token);
        (await RowsAsync(database, TestDatabase.TenantA)).Select(static row => (row.Id, row.OccurrenceId, Convert.ToHexString(row.RowVersion)))
            .ShouldBe(first.Select(static row => (row.Id, row.OccurrenceId, Convert.ToHexString(row.RowVersion))), ignoreOrder: true);

        // The column stays inside its row: tenant B neither sees the occurrences of A nor reaches them.
        await using var fromB = await database.OpenAsync(TestDatabase.TenantB);
        (await ScalarAsync(fromB, "SELECT COUNT(*) FROM att.MissingPunch WHERE OccurrenceId IS NOT NULL;")).ShouldBe(1);
        (await ExecuteAsync(fromB, $"UPDATE att.MissingPunch SET OccurrenceId = NULL WHERE Id = '{kept}';")).ShouldBe(0);
        (await RowsAsync(database, TestDatabase.TenantA)).Single(row => row.Id == kept).OccurrenceId.ShouldBe(keptOccurrence);
    }

    [Fact]
    public async Task RN_025_the_deployment_adds_the_occurrence_to_the_rows_of_the_previous_version_and_running_the_migrator_again_fills_what_it_left()
    {
        // The database as the previous version left it: att before the column, with row-level security already covering it.
        await using var database = await TestDatabase.CreateAsync(sql, withPlatform: true);
        await using (var context = new AttendanceDbContext(AttendanceDatabase.Options(database.ConnectionString), AttendanceDatabase.NoTenant.Instance))
        {
            await context.GetService<IMigrator>().MigrateAsync(BeforeTheColumn, Token);
        }

        await new DatabaseMigrator([new PlatformSchemaMigration()], TestDatabase.Classification).MigrateAsync(database.ConnectionString, Token);
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantB.Value, "Tenant B");
        await using (var a = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await ExecuteAsync(a, Previous("'Open'"))).ShouldBe(1);
            (await ExecuteAsync(a, Previous("'ResolvedByCorrection'"))).ShouldBe(1);
        }

        await using (var b = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await ExecuteAsync(b, Previous("'Open'"))).ShouldBe(1);
        }

        // The deployment: the migration adds the column and the step right after it fills it, tenant by tenant.
        await DeployAsync(database);
        var deployed = (await RowsAsync(database, TestDatabase.TenantA)).Concat(await RowsAsync(database, TestDatabase.TenantB)).ToList();
        deployed.Count.ShouldBe(3);
        deployed.ShouldAllBe(static row => row.OccurrenceId == row.Id);

        // Until its swap the previous version keeps writing, without the column: its rows have no occurrence. Once it is gone, the operator runs the
        // migrator again (06 ENT-MissingPunch: before the escalation is switched on): those rows take theirs, and the others are not written again.
        var late = Guid.Parse("0199c000-0000-7000-8000-00000000d0d0");
        await using (var a = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await ExecuteAsync(a, Previous("'Open'", late))).ShouldBe(1);
        }

        (await RowsAsync(database, TestDatabase.TenantA)).Single(row => row.Id == late).OccurrenceId.ShouldBeNull();
        await DeployAsync(database);
        var again = (await RowsAsync(database, TestDatabase.TenantA)).Concat(await RowsAsync(database, TestDatabase.TenantB)).ToList();
        again.Single(row => row.Id == late).OccurrenceId.ShouldBe(late);
        again.Where(row => row.Id != late).Select(static row => (row.Id, row.OccurrenceId, Convert.ToHexString(row.RowVersion)))
            .ShouldBe(deployed.Select(static row => (row.Id, row.OccurrenceId, Convert.ToHexString(row.RowVersion))), ignoreOrder: true);
    }

    /// <summary>The migrator of the deployment as far as <c>att</c> and the step right after it, with its security and its gates.</summary>
    private static Task<MigrationReport> DeployAsync(TestDatabase database) =>
        new DatabaseMigrator(
            [new PlatformSchemaMigration(), new AttendanceSchemaMigration(), new MissingPunchOccurrencesMigration(NullLogger<MissingPunchOccurrencesMigration>.Instance)],
            TestDatabase.Classification).MigrateAsync(database.ConnectionString, Token);

    /// <summary>The rows of a tenant, read in its scope through the context of the module (filter and row-level security).</summary>
    private static async Task<List<MissingPunchRecord>> RowsAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        var options = new DbContextOptionsBuilder<AttendanceDbContext>().UseSqlServer(connection).Options;
        await using var context = new AttendanceDbContext(options, new OneTenant(tenant));
        return await context.MissingPunches.AsNoTracking().ToListAsync(Token);
    }

    // A missing exit of Wednesday 2027-03-10 of the tenant of the session (@tenant is bound by ExecuteAsync).
    private static string Missing(Guid id, string status, string occurrence, string escalated = "NULL") => $"""
        INSERT INTO att.MissingPunch (Id, TenantId, EmployeeId, WorkdayDate, MissingType, DetectedAtUtc, Status, EscalatedAtUtc, OccurrenceId)
        VALUES ('{id}', @tenant, '{Employee}', '2027-03-10', 'ClockOut', '2027-03-11T04:00:00', {status}, {escalated}, {occurrence});
        """;

    // As the code of the previous version writes a row: it does not know the column.
    private static string Previous(string status, Guid? id = null) => $"""
        INSERT INTO att.MissingPunch (Id, TenantId, EmployeeId, WorkdayDate, MissingType, DetectedAtUtc, Status)
        VALUES ({(id is { } value ? $"'{value}'" : "NEWID()")}, @tenant, '{Employee}', '2027-03-10', 'ClockOut', '2027-03-11T04:00:00', {status});
        """;

    private static string ManyWithoutOccurrence(int count) => $"""
        INSERT INTO att.MissingPunch (Id, TenantId, EmployeeId, WorkdayDate, MissingType, DetectedAtUtc, Status)
        SELECT TOP ({count}) NEWID(), @tenant, '{Employee}', '2027-03-10', 'ClockIn', '2027-03-11T04:00:00', 'Open'
        FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b;
        """;

    /// <summary>Runs a statement on a connection of <see cref="TestDatabase.OpenAsync"/>, with the tenant of its session as <c>@tenant</c>.</summary>
    private static async Task<int> ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@tenant", await TenantOfSessionAsync(connection) ?? (object)DBNull.Value);
        return await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<Guid?> TenantOfSessionAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);";
        return await command.ExecuteScalarAsync(Token) is Guid tenant ? tenant : null;
    }

    private sealed class OneTenant(TenantId tenant) : Jornada.Application.ITenantContext
    {
        public TenantId? TenantId => tenant;
    }
}
