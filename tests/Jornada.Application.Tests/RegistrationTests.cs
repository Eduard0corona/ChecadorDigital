using System.Reflection;
using System.Reflection.Emit;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Jornada.Application.Tests;

public class RegistrationTests
{
    private static readonly Assembly TestAssembly = typeof(ScanCommand).Assembly;

    [Fact]
    public void AddJornadaApplication_registers_the_dispatcher_decorators_and_the_default_audit_sink_but_no_unit_of_work()
    {
        var services = new ServiceCollection().AddJornadaApplication();

        Lifetime<IDispatcher>(services).ShouldBe(ServiceLifetime.Scoped);
        Lifetime<IAuditSink>(services).ShouldBe(ServiceLifetime.Singleton);
        Lifetime<TimeProvider>(services).ShouldBe(ServiceLifetime.Singleton);
        var decorators = services.Select(d => d.ServiceType).Where(t => t.IsGenericTypeDefinition).Select(t => t.Name).Order().ToList();
        decorators.ShouldBe(["AuditBehavior`2", "MetricsBehavior`2", "TransactionBehavior`1", "ValidationBehavior`2"]);
    }

    [Fact]
    public void There_is_no_default_unit_of_work_so_a_host_that_forgets_the_real_one_cannot_run_commands_without_a_transaction()
    {
        // Fail-open guard: a pass-through default (a unit of work that never rolls back) registered by AddJornadaApplication would
        // let a host that forgot the persistence implementation execute every command with no transaction, silently.
        var services = new ServiceCollection().AddJornadaApplication(TestAssembly);

        services.ShouldNotContain(d => d.ServiceType == typeof(IUnitOfWork));
        services.ShouldNotContain(d => d.ImplementationType != null && d.ImplementationType.Name == "PassThroughUnitOfWork");
        services.Single(d => d.ServiceType == typeof(IAuditSink)).ImplementationType!.Name.ShouldBe("LoggingAuditSink");
    }

    [Fact]
    public void AddPassThroughUnitOfWork_is_the_explicit_opt_in_for_tests_and_hosts_without_persistence()
    {
        var services = new ServiceCollection().AddJornadaApplication().AddPassThroughUnitOfWork();

        Lifetime<IUnitOfWork>(services).ShouldBe(ServiceLifetime.Scoped);
        Registration<IUnitOfWork>(services).ImplementationType!.Name.ShouldBe("PassThroughUnitOfWork");
        Should.Throw<ArgumentNullException>(() => ApplicationServiceCollectionExtensions.AddPassThroughUnitOfWork(null!));
    }

    [Fact]
    public void AddPassThroughUnitOfWork_never_replaces_a_unit_of_work_that_is_already_registered()
    {
        var services = new ServiceCollection();
        services.AddScoped<IUnitOfWork, RecordingUnitOfWork>();

        services.AddJornadaApplication().AddPassThroughUnitOfWork();

        services.Count(d => d.ServiceType == typeof(IUnitOfWork)).ShouldBe(1);
        Registration<IUnitOfWork>(services).ImplementationType.ShouldBe(typeof(RecordingUnitOfWork));
    }

    [Fact]
    public void A_unit_of_work_or_sink_registered_before_is_kept()
    {
        var services = new ServiceCollection();
        services.AddScoped<IUnitOfWork, RecordingUnitOfWork>();
        services.AddSingleton<IAuditSink, RecordingAuditSink>();

        services.AddJornadaApplication();

        services.Count(d => d.ServiceType == typeof(IUnitOfWork)).ShouldBe(1);
        services.Single(d => d.ServiceType == typeof(IUnitOfWork)).ImplementationType.ShouldBe(typeof(RecordingUnitOfWork));
        services.Count(d => d.ServiceType == typeof(IAuditSink)).ShouldBe(1);
        services.Single(d => d.ServiceType == typeof(IAuditSink)).ImplementationType.ShouldBe(typeof(RecordingAuditSink));
    }

    [Fact]
    public void A_real_unit_of_work_registered_after_the_pass_through_one_wins_when_resolved()
    {
        var services = new ServiceCollection().AddSingleton<Probe>().AddJornadaApplication().AddPassThroughUnitOfWork().AddLogging();
        services.AddScoped<IUnitOfWork, RecordingUnitOfWork>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ShouldBeOfType<RecordingUnitOfWork>();
    }

    [Fact]
    public void A_time_provider_registered_before_is_kept()
    {
        var fake = new FakeTimeProvider();
        var services = new ServiceCollection().AddSingleton<TimeProvider>(fake).AddJornadaApplication();
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<TimeProvider>().ShouldBeSameAs(fake);
        services.Count(d => d.ServiceType == typeof(TimeProvider)).ShouldBe(1);
    }

    [Fact]
    public void The_scan_registers_internal_handlers_for_commands_and_queries_as_scoped()
    {
        var services = new ServiceCollection().AddJornadaApplication(TestAssembly);

        Registration<ICommandHandler<ScanCommand, string>>(services).ImplementationType.ShouldBe(typeof(ScanCommandHandler));
        Registration<IQueryHandler<ScanQuery, string>>(services).ImplementationType.ShouldBe(typeof(ScanQueryHandler));
        Registration<ICommandHandler<ScanCommand, string>>(services).Lifetime.ShouldBe(ServiceLifetime.Scoped);
        Registration<IQueryHandler<ScanQuery, string>>(services).Lifetime.ShouldBe(ServiceLifetime.Scoped);
    }

    [Fact]
    public void A_class_that_handles_a_command_and_a_query_is_registered_for_both()
    {
        var services = new ServiceCollection().AddJornadaApplication(TestAssembly);

        Registration<ICommandHandler<ScanBothCommand, int>>(services).ImplementationType.ShouldBe(typeof(ScanBothHandler));
        Registration<IQueryHandler<ScanBothQuery, int>>(services).ImplementationType.ShouldBe(typeof(ScanBothHandler));
    }

    [Fact]
    public void The_scan_registers_every_validator_of_a_request_and_ignores_abstract_and_open_generic_classes()
    {
        var services = new ServiceCollection().AddJornadaApplication(TestAssembly);

        services.Where(d => d.ServiceType == typeof(IValidator<ScanCommand>)).Select(d => d.ImplementationType)
            .ShouldBe([typeof(ScanNameRequiredValidator), typeof(ScanNameLengthValidator)], ignoreOrder: true);
        services.ShouldNotContain(d => d.ImplementationType == typeof(AbstractScanHandler));
        services.ShouldNotContain(d => d.ImplementationType == typeof(GenericScanHandler<>));
        services.ShouldNotContain(d => d.ServiceType == typeof(ICommandHandler<AbstractScanCommand, string>));
    }

    [Fact]
    public void Scanning_the_same_assembly_twice_is_harmless()
    {
        var services = new ServiceCollection().AddJornadaApplication(TestAssembly).AddJornadaApplication(TestAssembly, TestAssembly);

        services.Count(d => d.ServiceType == typeof(ICommandHandler<ScanCommand, string>)).ShouldBe(1);
        services.Count(d => d.ServiceType == typeof(IValidator<ScanCommand>)).ShouldBe(2);
        services.Count(d => d.ServiceType == typeof(IDispatcher)).ShouldBe(1);
    }

    [Fact]
    public void Two_handlers_for_the_same_command_fail_fast_naming_the_contract()
    {
        var services = new ServiceCollection();

        var exception = Should.Throw<InvalidOperationException>(() => services.AddJornadaApplication(BuildAssemblyWithTwoHandlers()));

        exception.Message.ShouldContain("DuplicatedCommand");
        exception.Message.ShouldContain("FirstHandler");
        exception.Message.ShouldContain("SecondHandler");
    }

    [Fact]
    public void A_handler_already_registered_by_hand_conflicts_with_a_scanned_one()
    {
        var services = new ServiceCollection();
        services.AddScoped<ICommandHandler<ScanCommand, string>>(_ => new DelegateCommandHandler<ScanCommand, string>((_, _) => Task.FromResult<Result<string>>("manual")));

        Should.Throw<InvalidOperationException>(() => services.AddJornadaApplication(TestAssembly));
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        Should.Throw<ArgumentNullException>(() => ApplicationServiceCollectionExtensions.AddJornadaApplication(null!));
        Should.Throw<ArgumentNullException>(() => new ServiceCollection().AddJornadaApplication(null!));
    }

    [Fact]
    public async Task Scanned_handlers_and_validators_work_end_to_end_through_the_dispatcher()
    {
        using var provider = BuildHost();
        using var scope = provider.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        var ct = TestContext.Current.CancellationToken;

        (await dispatcher.Send(new ScanCommand("Ana"), ct)).Value.ShouldStartWith("scanned:Ana:");
        (await dispatcher.Query(new ScanQuery("Ana"), ct)).Value.ShouldBe("found:Ana");
        (await dispatcher.Send(new ScanBothCommand(), ct)).Value.ShouldBe(1);
        (await dispatcher.Query(new ScanBothQuery(), ct)).Value.ShouldBe(2);
        (await dispatcher.Send(new ScanCommand(string.Empty), ct)).Error!.FieldErrors!["name"].ShouldBe(["El nombre es obligatorio."]);
        (await dispatcher.Send(new ScanCommand("A name that is far too long"), ct)).Error!.FieldErrors!["name"].ShouldBe(["El nombre es demasiado largo."]);
    }

    [Fact]
    public async Task Each_scope_gets_its_own_handler_instance_even_though_the_invoker_is_cached_across_scopes()
    {
        using var provider = BuildHost();
        var ct = TestContext.Current.CancellationToken;

        async Task<string> SendInNewScope(IServiceScope scope, string name) =>
            (await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ScanCommand(name), ct)).Value;

        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var inFirstA = await SendInNewScope(first, "Ana");
        var inFirstB = await SendInNewScope(first, "Ana");
        var inSecond = await SendInNewScope(second, "Ana");

        inFirstA.ShouldBe(inFirstB, "the handler is scoped: one instance per scope");
        inSecond.ShouldNotBe(inFirstA, "a second scope must not reuse the first scope's handler");
    }

    [Fact]
    public async Task A_command_without_a_registered_handler_fails_clearly_and_runs_nothing()
    {
        using var harness = Harness.Create();

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => harness.Dispatcher.Send(new ScanCommand("Ana"), TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("ICommandHandler");
        harness.Probe.Events.ShouldBeEmpty();
    }

    private static ServiceProvider BuildHost() =>
        new ServiceCollection()
            .AddLogging()
            .AddJornadaApplication(TestAssembly)
            .AddPassThroughUnitOfWork()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    private static ServiceLifetime Lifetime<T>(IServiceCollection services) => Registration<T>(services).Lifetime;

    private static ServiceDescriptor Registration<T>(IServiceCollection services) => services.Single(d => d.ServiceType == typeof(T));

    /// <summary>Builds, in memory, an assembly with two public handlers for the same command.</summary>
    private static AssemblyBuilder BuildAssemblyWithTwoHandlers()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("DuplicateHandlers"), AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule("DuplicateHandlers");
        var contract = typeof(ICommandHandler<DuplicatedCommand, string>);
        foreach (var name in new[] { "FirstHandler", "SecondHandler" })
        {
            var type = module.DefineType(name, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed, typeof(object), [contract]);
            type.DefineDefaultConstructor(MethodAttributes.Public);
            var handle = type.DefineMethod(
                "Handle",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(Task<Result<string>>),
                [typeof(DuplicatedCommand), typeof(CancellationToken)]);
            var il = handle.GetILGenerator();
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ret);
            type.DefineMethodOverride(handle, contract.GetMethod("Handle")!);
            type.CreateType();
        }

        return assembly;
    }
}
