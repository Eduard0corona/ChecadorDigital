using System.Transactions;
using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>
/// Rule 10 (BLK-F1-033 part 33c-2b; D28): a handler of personal data reads and writes only through the connection and the transaction of the unit of work
/// of its scope. The samples are types of this test project, not a fixture project: they implement the real contract of
/// <c>Compliance.Contracts</c>, which no fixture references, and no other test scans this assembly for handlers (rule 11 scans it for
/// <c>IgnoreQueryFilters</c>, which these samples never call).
/// </summary>
public partial class FixtureTests
{
    private const string Samples = "Jornada.ArchitectureTests.PersonalDataHandlerSamples";

    [Fact]
    public void R10_reports_a_handler_that_builds_a_connection_or_a_context_of_its_own_even_inside_its_async_methods_and_lambdas()
    {
        var violations = ArchitectureRules.PersonalDataHandlers(SamplesSubject.Value);

        violations.ShouldReport($"{Samples}+OwnConnectionHandler", "builds SqlConnection (a connection of its own)", "unit of work");
        violations.ShouldReport($"{Samples}+OwnContextHandler", "builds the context SampleContext itself");
        violations.ShouldReport($"{Samples}+DerivedHandler", "builds SqlConnection", $"handler {Samples}+DerivedHandler");
    }

    [Fact]
    public void R10_reports_a_handler_that_takes_another_scope_a_factory_of_contexts_the_container_or_a_transaction_of_its_own()
    {
        var violations = ArchitectureRules.PersonalDataHandlers(SamplesSubject.Value);

        violations.ShouldReport($"{Samples}+ScopeHandler", "Microsoft.Extensions.DependencyInjection.IServiceScopeFactory (another scope)");
        violations.ShouldReport($"{Samples}+FactoryHandler", "Microsoft.EntityFrameworkCore.IDbContextFactory (a factory of contexts)");
        violations.ShouldReport($"{Samples}+ContainerHandler", "System.IServiceProvider (the container");
        violations.ShouldReport($"{Samples}+AmbientTransactionHandler", "System.Transactions.TransactionScope (an ambient transaction");
        violations.ShouldReport($"{Samples}+CommittingHandler", "calls DatabaseFacade.BeginTransactionAsync (the transaction is the command's)");
        violations.ShouldReport($"{Samples}+CommittingHandler", "calls IDbContextTransaction.CommitAsync (the transaction is the command's)");
    }

    [Fact]
    public void R10_accepts_a_handler_that_uses_the_connection_and_the_context_it_is_handed_and_ignores_what_is_not_a_handler()
    {
        var violations = ArchitectureRules.PersonalDataHandlers(SamplesSubject.Value);

        // The clean handler holds a SqlConnection and a context it is handed and saves through the context: the scope's own, not reported.
        violations.ShouldNotReport($"{Samples}+UnitOfWorkHandler");
        // A class that opens a connection and implements nothing of the contract is not a handler: rule 5 and the review see it, not this rule.
        violations.ShouldNotReport($"{Samples}+NotAHandler");
        // The base class is a handler too, and clean: only what the derived class adds is reported, under its own name.
        violations.ShouldNotReport($"handler {Samples}+HandlerBase)");
    }

    private static readonly Lazy<ArchitectureSubject> SamplesSubject = new(() => new ArchitectureSubject([typeof(PersonalDataHandlerSamples).Assembly]));
}

/// <summary>Handlers of personal data that break rule 10 in each way, a clean one, and a class that is not a handler.</summary>
internal static class PersonalDataHandlerSamples
{
    internal abstract class HandlerBase : IPersonalDataHandler
    {
        public DataCategory Category => DataCategory.Location;

        public virtual PersonalDataStore Store => PersonalDataStore.Table("sample.Store");

        public PersonalDataRectification Rectification => PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum);

        public virtual Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken) => Task.FromResult(PersonalDataResult.Of());

        public virtual Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken) => Task.FromResult(PersonalDataResult.Of());

        public virtual Task<PersonalDataResult> DeliverAsync(PersonalDataContext context, IPersonalDataDelivery delivery, CancellationToken cancellationToken) =>
            Task.FromResult(PersonalDataResult.Of());

        public virtual Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken) => Task.FromResult(PersonalDataResult.Of());

        public virtual Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken) => Task.FromResult(PersonalDataResult.Of());
    }

    internal sealed class OwnConnectionHandler : HandlerBase
    {
        public override async Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
        {
            await using var connection = new SqlConnection("Server=sample");
            await connection.OpenAsync(cancellationToken);
            return PersonalDataResult.Of();
        }
    }

    internal sealed class OwnContextHandler : HandlerBase
    {
        public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
        {
            Func<SampleContext> make = () => new SampleContext(new DbContextOptions<SampleContext>());
            using var own = make();
            return Task.FromResult(PersonalDataResult.Of());
        }
    }

    internal sealed class DerivedHandler : HandlerBase
    {
        public override Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken)
        {
            using var connection = new SqlConnection("Server=sample");
            return Task.FromResult(PersonalDataResult.Of());
        }
    }

    internal sealed class ScopeHandler(IServiceScopeFactory scopes) : HandlerBase
    {
        public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
        {
            using var scope = scopes.CreateScope();
            return Task.FromResult(PersonalDataResult.Of());
        }
    }

    internal sealed class FactoryHandler(IDbContextFactory<SampleContext> contexts) : HandlerBase
    {
        public override async Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
        {
            await using var own = await contexts.CreateDbContextAsync(cancellationToken);
            return PersonalDataResult.Of();
        }
    }

    internal sealed class ContainerHandler(IServiceProvider services) : HandlerBase
    {
        public override PersonalDataStore Store => services.GetService(typeof(PersonalDataStore)) as PersonalDataStore ?? base.Store;
    }

    internal sealed class AmbientTransactionHandler : HandlerBase
    {
        public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
        {
            using var suppressed = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
            return Task.FromResult(PersonalDataResult.Of());
        }
    }

    internal sealed class CommittingHandler(SampleContext own) : HandlerBase
    {
        public override async Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
        {
            await using var transaction = await own.Database.BeginTransactionAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return PersonalDataResult.Of();
        }
    }

    internal sealed class UnitOfWorkHandler(SqlConnection unitOfWork, SampleContext context) : HandlerBase
    {
        public override PersonalDataStore Store => unitOfWork.State == System.Data.ConnectionState.Open ? base.Store : PersonalDataStore.Table("sample.Closed");

        public override async Task<PersonalDataResult> SuppressAsync(PersonalDataContext personalData, CancellationToken cancellationToken)
        {
            await context.SaveChangesAsync(cancellationToken);
            return PersonalDataResult.Of();
        }
    }

    internal sealed class NotAHandler
    {
        public static void Open()
        {
            using var connection = new SqlConnection("Server=sample");
        }
    }

    internal sealed class SampleContext(DbContextOptions<SampleContext> options) : DbContext(options);
}
