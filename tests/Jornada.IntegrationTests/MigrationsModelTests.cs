extern alias Api;

using System.Reflection;
using Jornada.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// Every context with migrations matches them: a change of the model without its migration (a check constraint built from the code, a column, an index)
/// would reach the database only through the migration, so the code and the database would disagree in silence. Each context is built by its design-time
/// factory, the same one <c>dotnet ef migrations add</c> uses (the modules keep theirs inside, because their contexts are internal). No database.
/// </summary>
public sealed class MigrationsModelTests
{
    public static TheoryData<string> Factories => new(FactoryTypes().Select(static type => type.FullName!));

    [Theory]
    [MemberData(nameof(Factories))]
    public void The_model_of_each_context_is_the_one_of_its_migrations(string factoryName)
    {
        var factoryType = FactoryTypes().Single(type => type.FullName == factoryName);
        var factory = Activator.CreateInstance(factoryType, nonPublic: true)!;
        var create = factoryType.GetMethod(nameof(IDesignTimeDbContextFactory<DbContext>.CreateDbContext), BindingFlags.Public | BindingFlags.Instance)!;
        using var context = (DbContext)create.Invoke(factory, [Array.Empty<string>()])!;

        context.Database.HasPendingModelChanges().ShouldBeFalse($"{context.GetType().Name}: add the migration of the change");
    }

    [Fact]
    public void The_contexts_of_the_modules_with_migrations_are_covered()
    {
        // Control: the modules that already have a schema (BLK-F0-007) are among the factories found.
        FactoryTypes().Select(static type => type.Name).ShouldContain("PlatformDesignTimeFactory");
        FactoryTypes().Select(static type => type.Name).ShouldContain("OrganizationDesignTimeFactory");
        FactoryTypes().Select(static type => type.Name).ShouldContain("ComplianceDesignTimeFactory");
        FactoryTypes().Select(static type => type.Name).ShouldContain("SchedulingDesignTimeFactory");
        FactoryTypes().Select(static type => type.Name).ShouldContain("AttendanceDesignTimeFactory");
        FactoryTypes().Select(static type => type.Name).ShouldContain("RequestsDesignTimeFactory");
        FactoryTypes().Select(static type => type.Name).ShouldContain("ReportingDesignTimeFactory");
        FactoryTypes().Select(static type => type.Name).ShouldContain("NotificationsDesignTimeFactory");
    }

    private static IEnumerable<Type> FactoryTypes()
    {
        var assemblies = typeof(Api::Program).Assembly.GetReferencedAssemblies()
            .Where(static name => name.Name!.StartsWith("Jornada.Modules.", StringComparison.Ordinal) && !name.Name.EndsWith(".Contracts", StringComparison.Ordinal))
            .Select(Assembly.Load)
            .Append(typeof(OutboxDesignTimeFactory).Assembly);
        return assemblies
            .SelectMany(static assembly => assembly.GetTypes())
            .Where(static type => !type.IsAbstract && type.GetInterfaces().Any(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDesignTimeDbContextFactory<>)))
            .OrderBy(static type => type.FullName, StringComparer.Ordinal);
    }
}
