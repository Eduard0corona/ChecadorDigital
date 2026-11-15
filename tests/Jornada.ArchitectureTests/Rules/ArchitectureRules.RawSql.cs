using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>EF Core methods that run SQL built as a plain string (05 §3.4 rule 5). The parametrized <c>FromSql($"...")</c> and <c>ExecuteSql($"...")</c> are fine.</summary>
    private static readonly string[] RawSqlMethodNames = ["FromSqlRaw", "ExecuteSqlRaw", "ExecuteSqlRawAsync", "SqlQueryRaw"];

    /// <summary>
    /// The members of the ADO.NET types (<c>System.Data*</c>, <c>Microsoft.Data*</c>) that put hand-written SQL into a command or run it: the setter of
    /// <c>CommandText</c>, the factories of commands (<c>DbConnection.CreateCommand</c>, <c>DbDataSource.CreateCommand</c>, <c>CreateBatch</c>) and the
    /// <c>Execute*</c> methods of a command. Constructors such as <c>new SqlCommand(text, connection)</c> are not listed: the command is still executed
    /// through one of these (and no ADO.NET provider is referenced by this repository).
    /// </summary>
    private static readonly string[] AdoNetRawSqlMemberNames =
    [
        "set_CommandText",
        "CreateCommand",
        "CreateBatch",
        "CreateBatchCommand",
        "ExecuteReader",
        "ExecuteReaderAsync",
        "ExecuteScalar",
        "ExecuteScalarAsync",
        "ExecuteNonQuery",
        "ExecuteNonQueryAsync",
        "ExecuteXmlReader",
        "ExecuteXmlReaderAsync",
    ];

    /// <summary>
    /// Rule 5 (05 §3.4): "SQL crudo solo con <c>FromSql($"...")</c> parametrizado o Dapper en clases <c>*Reader</c> revisadas". Outside the classes named <c>*Reader</c>
    /// (the reviewed place for hand-written SQL; code nested in a Reader, such as the state machine of an async method or a lambda, belongs to it) no method may:
    /// <list type="bullet">
    /// <item>call <c>FromSqlRaw</c>, <c>ExecuteSqlRaw</c> (and its async form) or <c>SqlQueryRaw</c> of EF Core (the compiler-level ban of <c>FromSqlRaw</c>,
    /// BannedSymbols.txt, RS0030, covers one of the three; this rule covers all of them in every assembly);</item>
    /// <item>write SQL by hand through ADO.NET: set <c>DbCommand.CommandText</c>, create a command (<c>DbConnection.CreateCommand</c>, <c>DbDataSource.CreateCommand</c>,
    /// <c>CreateBatch</c>) or execute one (<c>ExecuteReader</c>, <c>ExecuteScalar</c>, <c>ExecuteNonQuery</c>, <c>ExecuteXmlReader</c> and their async forms): a command whose text
    /// is concatenated skips every method above and can read the tables of another schema, which also escapes rule 3;</item>
    /// <item>use Dapper at all (any call or dependency on a type of the namespace or the assembly <c>Dapper</c>, <c>Dapper.*</c>: <c>SqlMapper.Query*</c>, <c>Execute*</c>,
    /// <c>DynamicParameters</c>...). SUPUESTO: Dapper is not referenced in this repository, so it is recognised by name (namespace or assembly name), and the fixture
    /// declares a local type in a <c>Dapper</c> namespace; a module that adds the real package is covered the same way.</item>
    /// </list>
    /// It applies to every assembly of the repository, hosts included. Not covered: that the SQL inside a <c>*Reader</c> is parametrized (that is the review), and ADO.NET
    /// types that are not in <c>System.Data*</c> or <c>Microsoft.Data*</c> (a third-party provider with its own namespace).
    /// </summary>
    public static IReadOnlyList<string> RawSql(ArchitectureSubject subject)
    {
        var violations = new List<string>();
        foreach (var assemblyName in subject.AssemblyNames)
        {
            foreach (var type in subject.TypesOf(assemblyName))
            {
                if (IsInReaderClass(type))
                {
                    continue;
                }

                foreach (var dependency in type.Dependencies)
                {
                    if (dependency is MethodCallDependency { TargetMember: MethodMember target } call)
                    {
                        var origin = $"{call.OriginMember.DeclaringType.FullName}.{MemberBaseName(call.OriginMember)}";
                        if (IsRawSqlMethod(target))
                        {
                            violations.Add(
                                $"R5 {origin} calls {target.DeclaringType.Name}.{MemberBaseName(target)} (EF Core raw SQL); "
                                + "use FromSql($\"...\") parametrized, or put reviewed SQL in a *Reader class (05 §3.4 rule 5).");
                        }
                        else if (IsAdoNetRawSqlMember(target))
                        {
                            violations.Add(
                                $"R5 {origin} calls {target.DeclaringType.Name}.{MemberBaseName(target)} (hand-written ADO.NET SQL): a command whose text is built by hand skips the "
                                + "parametrized FromSql($\"...\") and can read the tables of another schema; put the reviewed SQL in a *Reader class (05 §3.4 rule 5).");
                        }
                        else if (IsDapperType(target.DeclaringType))
                        {
                            violations.Add(
                                $"R5 {origin} calls {target.DeclaringType.Name}.{MemberBaseName(target)} (Dapper): Dapper is only for *Reader classes, where the SQL is reviewed (05 §3.4 rule 5).");
                        }
                    }
                    else if (dependency.Target is not GenericParameter && IsDapperType(dependency.Target))
                    {
                        violations.Add(
                            $"R5 {type.FullName} depends on the Dapper type {dependency.Target.FullName} (Dapper): Dapper is only for *Reader classes, where the SQL is reviewed (05 §3.4 rule 5).");
                    }
                }
            }
        }

        return Normalize(violations);
    }

    private static bool IsRawSqlMethod(MethodMember method) =>
        method.DeclaringType.Namespace?.FullName == "Microsoft.EntityFrameworkCore"
        && RawSqlMethodNames.Contains(MemberBaseName(method), StringComparer.Ordinal);

    private static bool IsAdoNetRawSqlMember(MethodMember method)
    {
        var declaringNamespace = method.DeclaringType.Namespace?.FullName;
        return (IsInNamespaceTree(declaringNamespace, "System.Data") || IsInNamespaceTree(declaringNamespace, "Microsoft.Data"))
            && AdoNetRawSqlMemberNames.Contains(MemberBaseName(method), StringComparer.Ordinal);
    }

    /// <summary>True for a type of the namespace <c>Dapper</c> (or one under it) or of an assembly named <c>Dapper</c> or <c>Dapper.*</c>.</summary>
    private static bool IsDapperType(IType type) =>
        IsInNamespaceTree(type.Namespace?.FullName, "Dapper") || IsInNamespaceTree(ArchitectureSubject.SimpleAssemblyName(type), "Dapper");

    /// <summary>True when <paramref name="name"/> is <paramref name="root"/> or starts with <c>root.</c> (a namespace tree or an assembly family).</summary>
    private static bool IsInNamespaceTree(string? name, string root) =>
        name is not null && (name.Equals(root, StringComparison.Ordinal) || name.StartsWith(root + ".", StringComparison.Ordinal));

    /// <summary>Member name without parameters or generic arguments (ArchUnitNET names methods like <c>FromSqlRaw&lt;T&gt;(...)</c>).</summary>
    private static string MemberBaseName(IMember member)
    {
        var name = member.Name;
        var end = name.IndexOfAny(['(', '<']);
        return end < 0 ? name : name[..end];
    }

    /// <summary>
    /// True when the outermost declaring type of <paramref name="type"/> has a name that ends in <c>Reader</c>. Nested types
    /// (closures, state machines) are named <c>Outer+Inner</c>, so the outermost type is what comes before the first <c>+</c>.
    /// </summary>
    private static bool IsInReaderClass(IType type)
    {
        var fullName = type.FullName;
        var plus = fullName.IndexOf('+', StringComparison.Ordinal);
        var outermost = plus < 0 ? fullName : fullName[..plus];
        var simple = outermost[(outermost.LastIndexOf('.') + 1)..];
        return simple.EndsWith("Reader", StringComparison.Ordinal);
    }
}
