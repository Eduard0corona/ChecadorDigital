using System.Reflection;
using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using Assembly = System.Reflection.Assembly;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>The retention facet of the contract per category of personal data (BLK-F1-033 §2, D56), which every <c>IPersonalDataHandler</c> extends.</summary>
    internal const string RetentionHandlerInterface = "Jornada.Modules.Compliance.Contracts.Retention.IRetentionHandler";

    /// <summary>
    /// The types a handler never depends on, by namespace and name without generic arity: each one gives it a connection, a context or a scope other
    /// than those of its own scope, or a transaction other than the command's.
    /// </summary>
    private static readonly (string Namespace, string Name, string What)[] ForeignUnitOfWorkTypes =
    [
        ("Microsoft.EntityFrameworkCore", "IDbContextFactory", "a factory of contexts"),
        ("Microsoft.EntityFrameworkCore.Internal", "DbContextFactory", "a factory of contexts"),
        ("Microsoft.EntityFrameworkCore.Internal", "PooledDbContextFactory", "a factory of contexts"),
        ("Microsoft.EntityFrameworkCore.Infrastructure", "PooledDbContextFactory", "a factory of contexts"),
        ("Microsoft.Extensions.DependencyInjection", "IServiceScopeFactory", "another scope"),
        ("Microsoft.Extensions.DependencyInjection", "IServiceScope", "another scope"),
        ("Microsoft.Extensions.DependencyInjection", "AsyncServiceScope", "another scope"),
        ("Microsoft.Extensions.DependencyInjection", "ActivatorUtilities", "services built outside its scope"),
        ("System", "IServiceProvider", "the container, from which it could take another scope or context"),
        ("System.Data.Common", "DbDataSource", "a source of connections"),
        ("System.Data.Common", "DbProviderFactory", "a factory of connections"),
        ("System.Data.Common", "DbProviderFactories", "a factory of connections"),
        ("System.Transactions", "TransactionScope", "an ambient transaction, which can suppress the command's"),
        ("System.Transactions", "CommittableTransaction", "a transaction of its own"),
    ];

    /// <summary>The members that start, adopt, commit or roll back a transaction: the command's is the unit of work's, never the handler's.</summary>
    private static readonly string[] TransactionControlMemberNames =
    [
        "BeginTransaction",
        "BeginTransactionAsync",
        "UseTransaction",
        "UseTransactionAsync",
        "EnlistTransaction",
        "CommitTransaction",
        "CommitTransactionAsync",
        "RollbackTransaction",
        "RollbackTransactionAsync",
        "Commit",
        "CommitAsync",
        "Rollback",
        "RollbackAsync",
        "Save",
        "SaveAsync",
    ];

    /// <summary>
    /// Rule 10 (extra, BLK-F1-033 part 33c-2b; D28): a handler of personal data (every class that implements <see cref="RetentionHandlerInterface"/>,
    /// the code nested in it included: lambdas, local functions, the state machines of its async methods) reads and writes only through the connection
    /// and the transaction of the unit of work of its scope. The pipeline of Compliance commits the suppression, its purge log and its audit entry
    /// together and rolls all of them back when a handler breaks the contract; a write on another connection or in another transaction survives that
    /// rollback, a deletion without its log. So the handler never:
    /// <list type="bullet">
    /// <item>builds a connection (a constructor of a type of <c>System.Data*</c> or <c>Microsoft.Data*</c> whose name ends in <c>Connection</c>:
    /// <c>new SqlConnection(...)</c>) or a context (a constructor of a class that derives from <c>DbContext</c>);</item>
    /// <item>depends on a factory of contexts or connections, the container, another scope, a source of connections or an ambient transaction
    /// (<see cref="ForeignUnitOfWorkTypes"/>): injected, held in a field or called;</item>
    /// <item>starts, adopts, commits or rolls back a transaction (<see cref="TransactionControlMemberNames"/> of a type of EF Core,
    /// <c>System.Data*</c> or <c>Microsoft.Data*</c>).</item>
    /// </list>
    /// Using the connection of the unit of work (a <c>SqlConnection</c> it is handed) and the context of its module is what is expected and is not reported.
    /// Not covered: a helper outside the class that the handler calls (the helper is not a handler: it is seen when the handler is), a call made through
    /// <c>dynamic</c> or reflection.
    /// </summary>
    public static IReadOnlyList<string> PersonalDataHandlers(ArchitectureSubject subject)
    {
        var violations = new List<string>();
        foreach (var assembly in subject.Assemblies)
        {
            var handlers = HandlerTypeNames(assembly);
            if (handlers.Count == 0)
            {
                continue;
            }

            foreach (var type in subject.TypesOf(ArchitectureSubject.NameOf(assembly)))
            {
                var handler = handlers.FirstOrDefault(name => type.FullName == name || type.FullName.StartsWith(name + "+", StringComparison.Ordinal));
                if (handler is null)
                {
                    continue;
                }

                foreach (var dependency in type.Dependencies)
                {
                    if (dependency is MethodCallDependency { TargetMember: MethodMember target } call)
                    {
                        var origin = $"{call.OriginMember.DeclaringType.FullName}.{MemberBaseName(call.OriginMember)}";
                        if (ForeignUnitOfWorkUse(target) is { } use)
                        {
                            violations.Add(
                                $"R10 {origin} (handler {handler}) {use}: a handler of personal data reads and writes only through the connection and the "
                                + "transaction of the unit of work of its scope, so that the pipeline commits or rolls back its suppression with the purge log "
                                + "and the audit entry (D28; BLK-F1-033 part 33c-2b).");
                        }
                    }

                    if (dependency.Target is not GenericParameter && ForeignUnitOfWorkType(dependency.Target) is { } what)
                    {
                        violations.Add(
                            $"R10 {type.FullName} (handler {handler}) depends on {StripArity(dependency.Target.FullName)} ({what}): a handler of personal data "
                            + "uses only the connection, the context and the transaction of its scope (D28; BLK-F1-033 part 33c-2b).");
                    }
                }
            }
        }

        return Normalize(violations);
    }

    /// <summary>The full names of the classes of <paramref name="assembly"/> that implement <see cref="RetentionHandlerInterface"/>, by name of the interface.</summary>
    private static List<string> HandlerTypeNames(Assembly assembly)
    {
        Type?[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            types = exception.Types;
        }

        return
        [
            .. types.OfType<Type>()
                .Where(type => type.IsClass && type.FullName is not null && type.GetInterfaces().Any(i => i.FullName == RetentionHandlerInterface))
                .Select(type => type.FullName!)
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>How a call takes a connection, a context or a transaction of its own, as the end of a sentence that starts with the caller; null otherwise.</summary>
    private static string? ForeignUnitOfWorkUse(MethodMember method)
    {
        var declaringType = method.DeclaringType;
        var declaringNamespace = declaringType.Namespace?.FullName;
        var dataNamespace = IsInNamespaceTree(declaringNamespace, "System.Data") || IsInNamespaceTree(declaringNamespace, "Microsoft.Data");
        if (method.MethodForm == MethodForm.Constructor)
        {
            if (dataNamespace && declaringType.Name.EndsWith("Connection", StringComparison.Ordinal))
            {
                return $"builds {declaringType.Name} (a connection of its own)";
            }

            return IsDbContext(declaringType) ? $"builds the context {declaringType.Name} itself (a context of its own)" : null;
        }

        var transactional = dataNamespace || IsInNamespaceTree(declaringNamespace, "Microsoft.EntityFrameworkCore");
        var name = MemberBaseName(method);
        return transactional && TransactionControlMemberNames.Contains(name, StringComparer.Ordinal)
            ? $"calls {declaringType.Name}.{name} (the transaction is the command's)"
            : null;
    }

    /// <summary>What a type of <see cref="ForeignUnitOfWorkTypes"/> gives a handler, or null for any other type.</summary>
    private static string? ForeignUnitOfWorkType(IType type)
    {
        var ns = type.Namespace?.FullName;
        var name = StripArity(type.Name);
        foreach (var (foreignNamespace, foreignName, what) in ForeignUnitOfWorkTypes)
        {
            if (string.Equals(ns, foreignNamespace, StringComparison.Ordinal) && string.Equals(name, foreignName, StringComparison.Ordinal))
            {
                return what;
            }
        }

        return null;
    }

    /// <summary>True for <c>DbContext</c> of EF Core and every class of the model that derives from it.</summary>
    private static bool IsDbContext(IType type)
    {
        const string DbContext = "Microsoft.EntityFrameworkCore.DbContext";
        return type.FullName == DbContext || (type is Class @class && @class.InheritedClasses.Any(baseClass => baseClass.FullName == DbContext));
    }

    /// <summary>A name without its generic arity and arguments (<c>IDbContextFactory`1</c> is <c>IDbContextFactory</c>).</summary>
    private static string StripArity(string name)
    {
        var end = name.IndexOfAny(['`', '<', '[']);
        return end < 0 ? name : name[..end];
    }
}
