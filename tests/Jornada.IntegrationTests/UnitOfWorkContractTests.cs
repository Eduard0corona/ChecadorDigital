using System.Data;
using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The contract of <see cref="IUnitOfWork"/> (the four points of its remarks), reusable by any implementation: derive, provide a scope whose unit of work and
/// sample context share the same transaction, and say how nested calls are handled. The persistence of the hosts runs it in
/// <see cref="SqlUnitOfWorkContractTests"/>.
/// </summary>
public abstract class UnitOfWorkContractTests
{
    /// <summary>Whether the implementation refuses nested calls (point 3 allows refusing them or joining the outer transaction).</summary>
    protected abstract bool RefusesNestedCalls { get; }

    /// <summary>Creates a database with the sample table and the services of a host.</summary>
    protected abstract Task<TestDatabase> CreateDatabaseAsync();

    [Fact]
    public async Task Point_1_a_successful_result_commits_and_a_failed_result_rolls_back_and_comes_back_as_the_same_instance()
    {
        await using var database = await CreateDatabaseAsync();

        var ok = await RunAsync(database, async context =>
        {
            context.Records.Add(new SampleRecord { Note = "committed" });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            return Result.Success(1);
        });
        ok.IsSuccess.ShouldBeTrue();

        var failure = Result.Failure<int>(Error.Validation("SampleInvalid", "invalid"));
        var returned = await RunAsync(database, async context =>
        {
            context.Records.Add(new SampleRecord { Note = "rolled back" });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            return failure;
        });

        returned.ShouldBeSameAs(failure);
        (await NotesAsync(database)).ShouldBe(["committed"]);
    }

    [Fact]
    public async Task Point_2_an_exception_or_a_cancellation_rolls_back_and_is_rethrown_as_the_same_instance()
    {
        await using var database = await CreateDatabaseAsync();
        var boom = new InvalidOperationException("boom");

        var thrown = await Should.ThrowAsync<InvalidOperationException>(() => RunAsync(database, async context =>
        {
            context.Records.Add(new SampleRecord { Note = "lost" });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            throw boom;
        }));
        thrown.ShouldBeSameAs(boom);

        using var cancellation = new CancellationTokenSource();
        await Should.ThrowAsync<OperationCanceledException>(() => RunAsync(database, async context =>
        {
            context.Records.Add(new SampleRecord { Note = "cancelled" });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            await cancellation.CancelAsync();
            cancellation.Token.ThrowIfCancellationRequested();
            return Result.Success(0);
        }));

        (await NotesAsync(database)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Point_3_a_nested_call_is_refused_or_joins_and_never_commits_on_its_own()
    {
        await using var database = await CreateDatabaseAsync();
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();

        var outer = unitOfWork.ExecuteInTransactionAsync(
            async cancellationToken =>
            {
                context.Records.Add(new SampleRecord { Note = "outer" });
                await context.SaveChangesAsync(cancellationToken);
                await unitOfWork.ExecuteInTransactionAsync(_ => Task.FromResult(Result.Success(0)), cancellationToken);
                return Result.Failure<int>(Error.Validation("SampleOuterFailed", "the outer command fails after the nested one"));
            },
            TestContext.Current.CancellationToken);

        if (RefusesNestedCalls)
        {
            (await Should.ThrowAsync<InvalidOperationException>(() => outer)).Message.ShouldContain("nested");
        }
        else
        {
            (await outer).IsFailure.ShouldBeTrue();
        }

        (await NotesAsync(database)).ShouldBeEmpty("nothing of a command that did not succeed is committed, nested part included");
    }

    [Fact]
    public async Task Point_4_the_action_runs_once_when_nothing_fails()
    {
        await using var database = await CreateDatabaseAsync();
        var runs = 0;

        await RunAsync(database, async context =>
        {
            runs++;
            context.Records.Add(new SampleRecord { Note = "once" });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            return Result.Success(0);
        });

        runs.ShouldBe(1);
        (await NotesAsync(database)).ShouldBe(["once"]);
    }

    private static async Task<Result<int>> RunAsync(TestDatabase database, Func<SampleDbContext, Task<Result<int>>> action)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
        return await scope.ServiceProvider.GetRequiredService<IUnitOfWork>()
            .ExecuteInTransactionAsync(_ => action(context), TestContext.Current.CancellationToken);
    }

    protected static async Task<List<string>> NotesAsync(TestDatabase database)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SampleDbContext>().Records.Select(r => r.Note).OrderBy(n => n)
            .ToListAsync(TestContext.Current.CancellationToken);
    }
}

/// <summary>
/// The contract of <see cref="IUnitOfWork"/> run on the unit of work of the hosts, against SQL Server, and what is particular to it: the connection and the
/// transaction shared by the scope (<see cref="UnitOfWorkConnection"/>).
/// </summary>
public sealed class SqlUnitOfWorkContractTests(SqlServerFixture sql) : UnitOfWorkContractTests
{
    protected override bool RefusesNestedCalls => true;

    protected override Task<TestDatabase> CreateDatabaseAsync() => TestDatabase.CreateAsync(sql);

    [Fact]
    public async Task A_context_first_resolved_inside_a_command_joins_its_transaction_and_rolls_back_with_it()
    {
        await using var database = await CreateDatabaseAsync();
        var failure = Result.Failure<int>(Error.Validation("SampleLateFailed", "the command fails after a context resolved inside it saved"));

        Result<int> returned;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();

            // Nothing of the scope resolves the context before the command: it is created inside it, like the Integrity context resolved by a handler to
            // chain the ledger and write the outbox in the same transaction.
            returned = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
                async cancellationToken =>
                {
                    var late = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
                    late.Records.Add(new SampleRecord { Note = "late" });
                    await late.SaveChangesAsync(cancellationToken);
                    return failure;
                },
                TestContext.Current.CancellationToken);
        }

        returned.ShouldBeSameAs(failure, "the save of the late context ran in the transaction (without it, a command on a connection with a pending transaction fails)");
        (await NotesAsync(database)).ShouldBeEmpty("the row of the late context rolled back with the command");
    }

    [Fact]
    public async Task A_command_that_fails_right_after_opening_the_connection_closes_it_and_the_next_command_of_the_scope_sets_the_tenant_again()
    {
        await using var database = await CreateDatabaseAsync();
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1");
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var shared = scope.ServiceProvider.GetRequiredService<UnitOfWorkConnection>();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();

        // Cancelled as soon as the connection opens: the tenant is never set in the session and no transaction begins (a cancellation or a transient fault).
        using var cancellation = new CancellationTokenSource();
        shared.Connection.StateChange += (_, change) =>
        {
            if (change.CurrentState == ConnectionState.Open && !cancellation.IsCancellationRequested)
            {
                cancellation.Cancel();
            }
        };
        var ran = false;
        await Should.ThrowAsync<OperationCanceledException>(() => unitOfWork.ExecuteInTransactionAsync(
            _ =>
            {
                ran = true;
                return Task.FromResult(Result.Success(0));
            },
            cancellation.Token));

        ran.ShouldBeFalse("control: the command failed before its action");
        shared.Connection.State.ShouldBe(ConnectionState.Closed, "the connection that the failed command opened goes back to the pool");
        var count = await unitOfWork.ExecuteInTransactionAsync(
            async cancellationToken => Result.Success(await context.Records.CountAsync(cancellationToken)),
            TestContext.Current.CancellationToken);
        count.Value.ShouldBe(1, "the next command of the scope opens the connection again, with the tenant in its session");
    }
}
