using System.Reflection;
using Jornada.ArchitectureTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>
    /// Connection string used only to configure the SQL Server provider so the EF model can be built. It is fictional and never opened:
    /// building the model does not connect (the host name is reserved for documentation, RFC 2606).
    /// </summary>
    private const string FictionalConnectionString = "Server=tcp:architecture-tests.invalid,1433;Database=architecture_tests;User Id=none;Password=none;Encrypt=True";

    /// <summary>
    /// Rule 3 (05 §3.4): no <c>DbContext</c> of a module maps tables of a schema other than the module's (05 §3.2). The rule is verified
    /// on the EF model, not on the code: every <c>DbContext</c> found in a module is built with the SQL Server provider and a fictional
    /// connection string, and the schema of each mapped table or view is read from the model. It reads EVERY store object an entity maps
    /// to, not only the primary one: the table and the view (<c>ToTable</c>, <c>ToView</c>), each fragment of a split entity
    /// (<c>SplitToTable</c>, <c>SplitToView</c>: <c>GetTableMappings()</c> and <c>GetViewMappings()</c>) and the history table of a
    /// temporal table (<c>IsTemporal(h =&gt; h.UseHistoryTable(name, schema))</c>; when no schema is given EF puts the history table in the
    /// schema of the main table, which is what the model reports). It also reads the objects that no entity maps: the sequences of the model
    /// (<c>HasSequence</c>, and the ones <c>UseHiLo</c> and <c>UseSequence</c> add: <c>GetSequences()</c>) and the database functions it registers
    /// (<c>HasDbFunction</c>, <c>[DbFunction]</c> on a method of the context: <c>GetDbFunctions()</c>). A built-in function (<c>IsBuiltIn</c>: EF adds no schema to it) is skipped only when its
    /// name is a simple identifier (<see cref="IsSimpleIdentifier"/>): EF writes the name of a built-in function as is, so <c>HasName("org.fn").IsBuiltIn()</c> calls a function of
    /// the schema <c>org</c>, and every built-in function whose name has a dot, a bracket or anything else that is not a plain identifier is reported.
    /// The schema of the module is the internal constant <c>{X}Module.Schema</c>. A context that cannot be built fails the rule (the rule fails closed, it never skips).
    /// A DbContext that is a generic definition (<c>GenericCtx&lt;T&gt;</c>, abstract or not) is reported without being built: no instance of it exists to build,
    /// its closed forms (<c>AddDbContext&lt;GenericCtx&lt;Foo&gt;&gt;</c>, <c>typeof(GenericCtx&lt;Foo&gt;)</c>) are not types of the assembly, and the rule would never see
    /// the tables it maps. A module declares its context as a non-generic class (a subclass that closes a generic base is built and checked, but then the generic
    /// base itself belongs in a building block, not in the module). An entity mapped with <c>ToSqlQuery</c>, <c>ToFunction</c> or a stored procedure (insert, update or delete) has no table to read the
    /// schema from and the SQL behind it can touch any schema, so each one is reported unless it is in the reviewed list
    /// (<see cref="ReviewedQueryMappings"/>). SUPUESTO: even a stored procedure that declares the schema of the module is reported: the schema of
    /// its name says nothing about the tables its body touches. Not covered: the fragments of a split entity mapped with <c>SplitToSqlQuery</c> or a function (only the
    /// primary query or function is reviewed), and a context type that lives outside the module and is closed over the entities of the module (the module declares no <c>DbContext</c> type for the
    /// rule to find), and what a context does through reflection or after the model is built.
    /// </summary>
    /// <param name="subject">The assemblies to inspect.</param>
    /// <param name="createContext">
    /// How to build a context (default: the constructor that takes the options, with <c>null</c> for any other parameter). A context on
    /// <c>TenantDbContext</c> (BLK-F0-004) also takes an <c>ITenantContext</c>, which refuses <c>null</c>: the real solution passes
    /// <c>TenantContexts.Create</c> (a tenant double) instead of weakening the rule.
    /// </param>
    /// <param name="reviewedQueryMappings">The reviewed list of query, function and stored-procedure mappings (default: <see cref="ReviewedQueryMappings.Official"/>).</param>
    public static IReadOnlyList<string> SchemaOwnership(
        ArchitectureSubject subject,
        Func<Type, DbContextOptions, DbContext>? createContext = null,
        IReadOnlyList<ReviewedQueryMapping>? reviewedQueryMappings = null)
    {
        var reviewed = reviewedQueryMappings ?? ReviewedQueryMappings.Official;
        var violations = new List<string>();
        foreach (var assembly in subject.Assemblies)
        {
            var name = ArchitectureSubject.NameOf(assembly);
            if (!ModuleAssemblyName.TryParse(name, out var module) || module.IsContracts)
            {
                continue;
            }

            var declaredContexts = assembly.GetTypes()
                .Where(t => typeof(DbContext).IsAssignableFrom(t))
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToList();

            // A generic definition cannot be built here (it has no instance to build) and its closed forms are not types of the assembly: fail closed instead of skipping it.
            foreach (var generic in declaredContexts.Where(t => t.IsGenericTypeDefinition))
            {
                violations.Add(
                    $"R3 {generic.FullName} (module {module.Module}) is a generic DbContext definition: it cannot be built here to read its EF model, and its closed forms "
                    + "(AddDbContext<Ctx<Foo>>, typeof(Ctx<Foo>)) are not types of the assembly, so the schema of the tables it maps would never be checked; declare the DbContext of a "
                    + "module as a non-generic class (a generic base belongs in a building block) (05 §3.2, §3.4 rule 3).");
            }

            var contextTypes = declaredContexts.Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false }).ToList();
            if (contextTypes.Count == 0)
            {
                continue;
            }

            var schema = ReadModuleSchema(assembly, module);
            if (schema is null)
            {
                violations.Add($"R3 {name} has DbContexts but no constant {name}.{module.Module}Module.Schema to compare their schema with (05 §3.2).");
                continue;
            }

            foreach (var contextType in contextTypes)
            {
                violations.AddRange(SchemaViolationsOf(contextType, module.Module, schema, createContext ?? CreateWithOptions, reviewed));
            }
        }

        return Normalize(violations);
    }

    private static List<string> SchemaViolationsOf(
        Type contextType,
        string moduleName,
        string schema,
        Func<Type, DbContextOptions, DbContext> createContext,
        IReadOnlyList<ReviewedQueryMapping> reviewed)
    {
        var violations = new List<string>();
        try
        {
            var options = BuildOptions(contextType);
            using var context = createContext(contextType, options);
            var model = context.GetService<IDesignTimeModel>().Model;
            foreach (var entityType in model.GetEntityTypes())
            {
                CheckMapping(entityType, "table", entityType.GetTableName(), entityType.GetSchema());
                CheckMapping(entityType, "view", entityType.GetViewName(), entityType.GetViewSchema());

                // The other store objects of the entity: the fragments of a split entity (the primary one was checked above) and the
                // history table of a temporal one, which is not in the relational model as a table of its own.
                foreach (var mapping in entityType.GetTableMappings().Where(m => !IsPrimary(m.Table.Name, m.Table.Schema, entityType.GetTableName(), entityType.GetSchema())))
                {
                    CheckMapping(entityType, "split table", mapping.Table.Name, mapping.Table.Schema);
                }

                foreach (var mapping in entityType.GetViewMappings().Where(m => !IsPrimary(m.View.Name, m.View.Schema, entityType.GetViewName(), entityType.GetViewSchema())))
                {
                    CheckMapping(entityType, "split view", mapping.View.Name, mapping.View.Schema);
                }

                if (entityType.IsTemporal())
                {
                    CheckMapping(entityType, "temporal history table", entityType.GetHistoryTableName(), entityType.GetHistoryTableSchema());
                }

                CheckQueryMapping(entityType, ReviewedQueryMappings.ToSqlQuery, entityType.GetSqlQuery());
                CheckQueryMapping(entityType, ReviewedQueryMappings.ToFunction, entityType.GetFunctionName());
                CheckQueryMapping(entityType, ReviewedQueryMappings.InsertStoredProcedure, entityType.GetInsertStoredProcedure()?.Name);
                CheckQueryMapping(entityType, ReviewedQueryMappings.UpdateStoredProcedure, entityType.GetUpdateStoredProcedure()?.Name);
                CheckQueryMapping(entityType, ReviewedQueryMappings.DeleteStoredProcedure, entityType.GetDeleteStoredProcedure()?.Name);
            }

            // The objects that no entity maps. A sequence lives in a schema (HasSequence, and what UseHiLo and UseSequence add), and so does a database function
            // (HasDbFunction, [DbFunction]); a built-in function (IsBuiltIn) is part of the server and names no schema.
            foreach (var sequence in model.GetSequences())
            {
                CheckDeclared("sequence", sequence.Name, sequence.Schema);
            }

            // The function an entity is mapped to with ToFunction is also a model function, created from its name (it has no CLR method): the entity check above already
            // reports it (or finds it in the reviewed list), so it is not reported a second time here.
            var entityFunctions = model.GetEntityTypes().Select(entityType => entityType.GetFunctionName()).OfType<string>().ToHashSet(StringComparer.Ordinal);
            foreach (var function in model.GetDbFunctions().Where(function => !(function.MethodInfo is null && entityFunctions.Contains(function.Name))))
            {
                // HasTranslation: EF writes the expression the translation returns and never uses the schema of the function, so the schema says nothing about the SQL
                // behind it (as with ToSqlQuery, ToFunction and stored procedures): it needs a review. The review names the function by its model name, unique in the model:
                // the store name is shared by overloads and by functions of different classes, each with its own translation.
                if (function.Translation is not null)
                {
                    if (!reviewed.Any(r => r.Context == contextType.FullName && r.Entity == function.ModelName && r.Kind == ReviewedQueryMappings.Translation))
                    {
                        violations.Add(
                            $"R3 {contextType.FullName} (module {moduleName}, schema '{schema}') declares database function '{function.Name}' (model name '{function.ModelName}') "
                            + "with HasTranslation: EF writes the "
                            + "expression the translation returns, not a call in the schema of the function, so the SQL behind it cannot be compared with the schema of the module; "
                            + "list it in ReviewedQueryMappings with the reason (05 §3.2, §3.4 rule 3).");
                    }

                    continue;
                }

                if (!function.IsBuiltIn)
                {
                    CheckDeclared("database function", function.Name, function.Schema);
                }
                else if (!IsSimpleIdentifier(function.Name))
                {
                    // EF writes the name of a built-in function exactly as given (HasName("org.fn_people").IsBuiltIn() renders org.fn_people(...)): "built-in" only means that EF adds no
                    // schema of its own, not that the name cannot carry one, so a built-in function is skipped only when its name is a plain identifier.
                    violations.Add(
                        $"R3 {contextType.FullName} (module {moduleName}, schema '{schema}') declares built-in database function '{function.Name}' whose name is not a simple identifier: "
                        + "EF writes the name of a built-in function as is, so a name that carries a schema ('org.fn', '[org].[fn]') calls a function of that schema; a built-in function "
                        + "of the server has a plain name such as LEN (05 §3.2, §3.4 rule 3).");
                }
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or TargetInvocationException or NotSupportedException or MissingMethodException)
        {
            violations.Add($"R3 {contextType.FullName} (module {moduleName}) could not be built to read its EF model: {exception.GetType().Name}: {exception.Message}");
        }

        return violations;

        void CheckQueryMapping(IEntityType entityType, string kind, string? value)
        {
            if (value is null
                || reviewed.Any(r => r.Context == contextType.FullName && r.Entity == entityType.DisplayName() && r.Kind == kind))
            {
                return;
            }

            var shown = value.Length <= 60 ? value : value[..60] + "...";
            violations.Add(
                $"R3 {contextType.FullName} (module {moduleName}, schema '{schema}') maps {entityType.DisplayName()} with {kind} ({shown}): "
                + "the SQL behind it cannot be compared with the schema of the module, so it needs a review; list it in ReviewedQueryMappings with the reason (05 §3.2, §3.4 rule 3).");
        }

        void CheckDeclared(string kind, string objectName, string? objectSchema)
        {
            if (string.Equals(objectSchema, schema, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            violations.Add(
                $"R3 {contextType.FullName} (module {moduleName}, schema '{schema}') declares {kind} '{objectName}' in schema "
                + $"{(objectSchema is null ? "'dbo' (no schema configured)" : $"'{objectSchema}'")}{CatalogOwnerText(objectSchema)} (05 §3.2, §3.4 rule 3).");
        }

        void CheckMapping(IEntityType entityType, string kind, string? objectName, string? objectSchema)
        {
            if (objectName is null || string.Equals(objectSchema, schema, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var owner = CatalogOwnerText(objectSchema);
            violations.Add(
                $"R3 {contextType.FullName} (module {moduleName}, schema '{schema}') maps {entityType.DisplayName()} to {kind} '{objectName}' in schema "
                + $"{(objectSchema is null ? "'dbo' (no schema configured)" : $"'{objectSchema}'")}{owner} (05 §3.2, §3.4 rule 3).");
        }
    }

    /// <summary>True for a plain identifier (<c>LEN</c>, <c>JSON_VALUE</c>): ASCII letters, digits and underscores, not starting with a digit; no dot, bracket, quote or space.</summary>
    internal static bool IsSimpleIdentifier(string? name) =>
        !string.IsNullOrEmpty(name)
        && (char.IsAsciiLetter(name[0]) || name[0] == '_')
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static bool IsPrimary(string name, string? schema, string? primaryName, string? primarySchema) =>
        string.Equals(name, primaryName, StringComparison.Ordinal) && string.Equals(schema, primarySchema, StringComparison.Ordinal);

    private static string CatalogOwnerText(string? schema) =>
        ModuleCatalog.OwnerOfSchema(schema) is { } owner ? $", owned by module {owner}" : string.Empty;

    private static string? ReadModuleSchema(Assembly assembly, ModuleAssemblyName module)
    {
        var moduleType = assembly.GetType($"{module.ImplementationName}.{module.Module}Module");
        var field = moduleType?.GetField("Schema", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        return field is { IsLiteral: true } ? field.GetRawConstantValue() as string : null;
    }

    private static DbContextOptions BuildOptions(Type contextType)
    {
        var builderType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
        var builder = (DbContextOptionsBuilder)(Activator.CreateInstance(builderType) ?? throw new InvalidOperationException($"Cannot create {builderType}."));
        builder.UseSqlServer(FictionalConnectionString);
        return builder.Options;
    }

    private static DbContext CreateWithOptions(Type contextType, DbContextOptions options)
    {
        var constructor = contextType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .OrderBy(c => c.GetParameters().Length)
            .FirstOrDefault(c => c.GetParameters().Any(p => p.ParameterType.IsAssignableFrom(options.GetType())))
            ?? throw new InvalidOperationException($"{contextType.FullName} has no constructor that takes DbContextOptions.");
        var arguments = constructor.GetParameters()
            .Select(p => p.ParameterType.IsAssignableFrom(options.GetType()) ? options : null)
            .ToArray();
        return (DbContext)constructor.Invoke(arguments);
    }
}
