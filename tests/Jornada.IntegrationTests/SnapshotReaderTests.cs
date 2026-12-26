using Jornada.Application;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The reads of one point in time of the hosts (<see cref="ISnapshotReader"/>, 05 §11.4; BLK-F1-029 part 29g-2), against SQL Server: every query of a read
/// sees the rows committed before its first one, whatever commits meanwhile, and only those of the tenant of the scope; it keeps nothing it writes; it
/// refuses a command inside it and does not start inside one; and the migrator allows it in a database that did not.
/// </summary>
public sealed class SnapshotReaderTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_query_of_a_read_sees_the_rows_committed_before_its_first_one_and_only_those_of_its_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1", "a2");
        await database.AddRecordsAsync(TestDatabase.TenantB, "b1");

        List<string> first, second;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
            (first, second) = await scope.ServiceProvider.GetRequiredService<ISnapshotReader>().ReadAsync(
                async cancellationToken =>
                {
                    var before = await NotesAsync(context, cancellationToken);

                    // Another connection, outside the read, commits a row of the tenant while the read is open (a punch, a recalculation).
                    await database.AddRecordsAsync(TestDatabase.TenantA, "a3");
                    return (before, await NotesAsync(context, cancellationToken));
                },
                Token);
        }

        first.ShouldBe(["a1", "a2"], "only the rows of the tenant of the scope (row-level security with the tenant in the session)");
        second.ShouldBe(first, "the second query sees the database as of the first one");
        (await NotesOfAsync(database, TestDatabase.TenantA)).ShouldBe(["a1", "a2", "a3"], "control: the row was committed, and a later read sees it");
    }

    [Fact]
    public async Task What_a_read_writes_is_never_kept_and_a_command_inside_it_is_refused()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var reader = scope.ServiceProvider.GetRequiredService<ISnapshotReader>();

            var saved = await reader.ReadAsync(
                async cancellationToken =>
                {
                    context.Records.Add(new SampleRecord { Note = "written in a read" });
                    return await context.SaveChangesAsync(cancellationToken);
                },
                Token);
            saved.ShouldBe(1, "control: the row was written in the transaction of the read");
            context.ChangeTracker.Entries().ShouldBeEmpty("what the read wrote is forgotten with its transaction");
            await reader.ReadAsync(
                _ =>
                {
                    context.Records.Add(new SampleRecord { Note = "added in a read and never saved" });
                    return Task.FromResult(0);
                },
                Token);

            var refused = await Should.ThrowAsync<InvalidOperationException>(() => reader.ReadAsync(
                cancellationToken => unitOfWork.ExecuteInTransactionAsync(_ => Task.FromResult(Result.Success(0)), cancellationToken),
                Token));
            refused.Message.ShouldContain("nested");

            var inside = await Should.ThrowAsync<InvalidOperationException>(() => unitOfWork.ExecuteInTransactionAsync(
                async cancellationToken => Result.Success(await reader.ReadAsync(_ => Task.FromResult(0), cancellationToken)),
                Token));
            inside.Message.ShouldContain("snapshot read");

            // The scope is usable after all of it: the connection went back closed, and the next read sets the tenant again.
            (await reader.ReadAsync(cancellationToken => NotesAsync(context, cancellationToken), Token)).ShouldBeEmpty();

            // The next command of the scope saves only what it adds itself, not what a read left in the contexts.
            (await unitOfWork.ExecuteInTransactionAsync(
                async cancellationToken =>
                {
                    context.Records.Add(new SampleRecord { Note = "a command" });
                    return Result.Success(await context.SaveChangesAsync(cancellationToken));
                },
                Token)).Value.ShouldBe(1);
        }

        (await NotesOfAsync(database, TestDatabase.TenantA)).ShouldBe(["a command"], "a read rolls back what it wrote and a later command saves only its own");
    }

    [Fact]
    public async Task A_read_that_fails_is_rolled_back_and_its_failure_comes_back_as_it_was()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        var broken = new InvalidOperationException("The read failed.");
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
            var thrown = await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<ISnapshotReader>().ReadAsync<int>(
                async cancellationToken =>
                {
                    context.Records.Add(new SampleRecord { Note = "lost" });
                    await context.SaveChangesAsync(cancellationToken);
                    throw broken;
                },
                Token));
            thrown.ShouldBeSameAs(broken);
        }

        (await NotesOfAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_migrator_allows_snapshot_isolation_in_a_database_that_did_not()
    {
        var bare = await sql.CreateDatabaseAsync();
        try
        {
            (await SnapshotStateAsync(bare)).ShouldBe("OFF", "control: SQL Server has it off by default (Azure SQL Database has it on)");
        }
        finally
        {
            await sql.DropDatabaseAsync(bare);
        }

        await using var database = await TestDatabase.CreateAsync(sql);

        (await SnapshotStateAsync(database.ConnectionString)).ShouldBe("ON");
    }

    private static Task<List<string>> NotesAsync(SampleDbContext context, CancellationToken cancellationToken) =>
        context.Records.Select(static record => record.Note).OrderBy(static note => note).ToListAsync(cancellationToken);

    private static async Task<List<string>> NotesOfAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await NotesAsync(scope.ServiceProvider.GetRequiredService<SampleDbContext>(), Token);
    }

    private static async Task<string> SnapshotStateAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT snapshot_isolation_state_desc FROM sys.databases WHERE database_id = DB_ID();";
        return (string)(await command.ExecuteScalarAsync(Token))!;
    }
}
