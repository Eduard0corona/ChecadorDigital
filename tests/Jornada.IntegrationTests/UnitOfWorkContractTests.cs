using Jornada.Application;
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

    private static async Task<List<string>> NotesAsync(TestDatabase database)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SampleDbContext>().Records.Select(r => r.Note).OrderBy(n => n)
            .ToListAsync(TestContext.Current.CancellationToken);
    }
}

/// <summary>The contract of <see cref="IUnitOfWork"/> run on the unit of work of the hosts, against SQL Server.</summary>
public sealed class SqlUnitOfWorkContractTests(SqlServerFixture sql) : UnitOfWorkContractTests
{
    protected override bool RefusesNestedCalls => true;

    protected override Task<TestDatabase> CreateDatabaseAsync() => TestDatabase.CreateAsync(sql);
}
