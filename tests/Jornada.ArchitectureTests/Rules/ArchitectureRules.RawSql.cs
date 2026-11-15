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
    /// <c>Execute*</c> methods of a command, in their synchronous, asynchronous (<c>Task</c>) and asynchronous-programming-model forms (<c>BeginExecuteReader</c>,
    /// <c>BeginExecuteNonQuery</c>, <c>BeginExecuteXmlReader</c> and their <c>End*</c>; the APM methods of <c>SqlCommand</c> run the command without calling any other member of this list).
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
        "BeginExecuteReader",
        "BeginExecuteNonQuery",
        "BeginExecuteXmlReader",
        "EndExecuteReader",
        "EndExecuteNonQuery",
        "EndExecuteXmlReader",
    ];

    /// <summary>
    /// The members of a data adapter (<c>DbDataAdapter</c>, <c>SqlDataAdapter</c>, <c>IDataAdapter</c>...) that run the commands the adapter holds: <c>Fill</c> and <c>FillSchema</c>
    /// run its <c>SelectCommand</c>, <c>Update</c> runs its insert, update and delete commands. They are listed only for a type of the ADO.NET namespaces whose name ends in
    /// <c>DataAdapter</c> (<see cref="IsDataAdapterType"/>): <c>Fill</c> and <c>Update</c> are common names.
    /// </summary>
    private static readonly string[] AdoNetAdapterMemberNames = ["Fill", "FillSchema", "Update"];

    /// <summary>
    /// Rule 5 (05 §3.4): "SQL crudo solo con <c>FromSql($"...")</c> parametrizado o Dapper en clases <c>*Reader</c> revisadas". Outside the classes named <c>*Reader</c>
    /// (the reviewed place for hand-written SQL; code nested in a Reader, such as the state machine of an async method or a lambda, belongs to it) no method may:
    /// <list type="bullet">
    /// <item>call <c>FromSqlRaw</c>, <c>ExecuteSqlRaw</c> (and its async form) or <c>SqlQueryRaw</c> of EF Core (the compiler-level ban of <c>FromSqlRaw</c>,
    /// BannedSymbols.txt, RS0030, covers one of the three; this rule covers all of them in every assembly);</item>
    /// <item>write SQL by hand through ADO.NET: set <c>DbCommand.CommandText</c>, create a command (<c>DbConnection.CreateCommand</c>, <c>DbDataSource.CreateCommand</c>,
    /// <c>CreateBatch</c>) or execute one (<c>ExecuteReader</c>, <c>ExecuteScalar</c>, <c>ExecuteNonQuery</c>, <c>ExecuteXmlReader</c>, their async forms and the begin/end forms of the
    /// asynchronous programming model, <c>BeginExecuteReader</c>...): a command whose text is concatenated skips every method above and can read the tables of another schema,
    /// which also escapes rule 3. Also the ways of putting the text in without touching <c>CommandText</c>: build a command or a data adapter with a <c>string</c> argument
    /// (<c>new SqlCommand(text, connection)</c>, <c>new SqlDataAdapter(text, connection)</c>: a constructor of a type whose name ends in <c>Command</c> or <c>DataAdapter</c> in
    /// <c>System.Data*</c> or <c>Microsoft.Data*</c>) and run an adapter (<c>DbDataAdapter.Fill</c>, <c>FillSchema</c>, <c>Update</c>);</item>
    /// <item>use Dapper at all (any call or dependency on a type of the namespace or the assembly <c>Dapper</c>, <c>Dapper.*</c>: <c>SqlMapper.Query*</c>, <c>Execute*</c>,
    /// <c>DynamicParameters</c>...). SUPUESTO: Dapper is not referenced in this repository, so it is recognised by name (namespace or assembly name), and the fixture
    /// declares a local type in a <c>Dapper</c> namespace; a module that adds the real package is covered the same way.</item>
    /// </list>
    /// It applies to every assembly of the repository, hosts included. Not covered: that the SQL inside a <c>*Reader</c> is parametrized (that is the review), ADO.NET
    /// types that are not in <c>System.Data*</c> or <c>Microsoft.Data*</c> (a third-party provider with its own namespace), a call made through <c>dynamic</c> (the member is
    /// bound at run time and the compiled code has no reference to it: <c>((dynamic)connection).CreateCommand()</c>), SQL text handed to an adapter or a command that was made
    /// somewhere else (the construction is seen where it happens, the execution where it happens), and SQL by reflection.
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
                        else if (AdoNetRawSqlUse(target) is { } use)
                        {
                            violations.Add(
                                $"R5 {origin} {use} (hand-written ADO.NET SQL): a command whose text is built by hand skips the "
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

    /// <summary>
    /// How <paramref name="method"/> puts hand-written SQL into ADO.NET, as the end of a sentence that starts with the caller (<c>calls DbCommand.ExecuteScalar</c>,
    /// <c>builds SqlCommand with its SQL text</c>), or <c>null</c> when it is not one of the members of <see cref="AdoNetRawSqlMemberNames"/>, a member of a data adapter that runs
    /// its commands, or a constructor of a command or an adapter that takes the text of the SQL.
    /// </summary>
    private static string? AdoNetRawSqlUse(MethodMember method)
    {
        var declaringType = method.DeclaringType;
        var declaringNamespace = declaringType.Namespace?.FullName;
        if (!IsInNamespaceTree(declaringNamespace, "System.Data") && !IsInNamespaceTree(declaringNamespace, "Microsoft.Data"))
        {
            return null;
        }

        if (method.MethodForm == MethodForm.Constructor)
        {
            // new SqlCommand("select ...", connection) / new SqlDataAdapter("select ...", connection): the text goes in through the constructor, not through CommandText.
            return (IsCommandType(declaringType) || IsDataAdapterType(declaringType)) && method.Parameters.Any(parameter => parameter.FullName == "System.String")
                ? $"builds {declaringType.Name} with its SQL text"
                : null;
        }

        var name = MemberBaseName(method);
        return AdoNetRawSqlMemberNames.Contains(name, StringComparer.Ordinal) || (AdoNetAdapterMemberNames.Contains(name, StringComparer.Ordinal) && IsDataAdapterType(declaringType))
            ? $"calls {declaringType.Name}.{name}"
            : null;
    }

    /// <summary>True for a command type by its name (<c>DbCommand</c>, <c>SqlCommand</c>, <c>DbBatchCommand</c>...): the name ends in <c>Command</c>.</summary>
    private static bool IsCommandType(IType type) => type.Name.EndsWith("Command", StringComparison.Ordinal);

    /// <summary>True for a data adapter type by its name (<c>DbDataAdapter</c>, <c>SqlDataAdapter</c>, <c>IDataAdapter</c>...): the name ends in <c>DataAdapter</c>.</summary>
    private static bool IsDataAdapterType(IType type) => type.Name.EndsWith("DataAdapter", StringComparison.Ordinal);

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
