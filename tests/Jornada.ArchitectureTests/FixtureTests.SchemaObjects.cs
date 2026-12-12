using System.Reflection;
using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>
/// Rule 3 (05 §3.4) beyond the tables of the entities (ronda 3, V2-ARCH 1): a DbContext that is a generic definition is not skipped, and the objects that no entity maps
/// (the sequences of the model and its database functions) are read from the EF model like the tables are.
/// </summary>
public partial class FixtureTests
{
    [Fact]
    public void R3_reports_a_generic_dbcontext_definition_instead_of_skipping_it_and_still_checks_the_closed_subclass_of_a_generic_base()
    {
        var subject = Fixtures.Subject(Fixtures.R3Generic);

        // The evasion is real: the assembly declares the open definitions and no closed form of them (the closed form is only named with typeof), so a rule
        // that builds the concrete non-generic contexts it finds sees ClosedCtx and nothing else.
        var contexts = subject.Assemblies.Single().GetTypes().Where(t => typeof(DbContext).IsAssignableFrom(t)).ToList();
        contexts.Where(t => t.IsGenericTypeDefinition).Select(t => t.Name).ShouldBe(["AbstractGenericCtx`1", "GenericCtx`1"], ignoreOrder: true);
        contexts.Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false }).Select(t => t.Name).ShouldBe(["ClosedCtx"]);

        var violations = ArchitectureRules.SchemaOwnership(subject);

        violations.ShouldReport("R3", "FxR3Generic.GenericCtx`1", "is a generic DbContext definition", "cannot be built here", "closed forms", "non-generic class");
        violations.ShouldReport("R3", "FxR3Generic.AbstractGenericCtx`1", "is a generic DbContext definition");
        violations.ShouldReport("FxR3Generic.ClosedCtx", "maps ClosedRow to table 'closed_rows' in schema 'org'", "owned by module Organization");
        violations.Count.ShouldBe(3, "the two generic definitions and the table of the closed subclass; neither generic definition is built, so no other message");
        violations.ShouldNotReport("could not be built");
    }

    [Fact]
    public void R3_reports_sequences_and_database_functions_in_another_schema_that_no_entity_maps_and_not_the_ones_of_its_own_schema()
    {
        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3Objects));

        violations.ShouldReport("R3", "FxR3ObjectsDbContext", "declares sequence 'seq_other' in schema 'org'", "owned by module Organization");
        violations.ShouldReport("declares sequence 'seq_unscoped' in schema 'dbo' (no schema configured)");
        violations.ShouldReport("declares database function 'OtherSchemaFunction' in schema 'org'", "owned by module Organization");
        violations.ShouldReport("declares database function 'fn_attribute' in schema 'org'", "owned by module Organization");
        violations.ShouldNotReport("seq_own");
        violations.ShouldNotReport("OwnSchemaFunction");
        violations.ShouldNotReport("'LEN'");
        violations.ShouldNotReport("own_rows");
        violations.Count.ShouldBe(9, "the table of the entity is in the schema of the module: two sequences, two functions, three built-in functions with a qualified name and the two translated overloads are reported; LEN names no schema");
    }

    [Fact]
    public void R3_builds_a_context_on_tenant_db_context_with_the_tenant_double_and_reports_its_table_in_another_schema()
    {
        var withDouble = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3Tenant), TenantContexts.Create);
        withDouble.ShouldReport("R3", "FxR3TenantDbContext", "maps ForeignTenantRow to table 'people' in schema 'org'", "owned by module Organization");
        withDouble.ShouldNotReport("own_rows");
        withDouble.Count.ShouldBe(1);

        // The default factory passes null for the tenant context, the constructor of TenantDbContext refuses it, and the rule reports instead of skipping.
        ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3Tenant)).ShouldReport("R3", "FxR3TenantDbContext", "could not be built");
    }

    [Fact]
    public void R3_asks_a_review_for_a_database_function_with_a_translation_even_when_its_schema_is_the_one_of_the_module()
    {
        // The evasion is real: the schema of the two overloads is the one of the module, and their translations call org.fn_translated and org.fn_people.
        var model = ModelOf(Fixtures.R3Objects, "Jornada.Modules.FxR3Objects.FxR3ObjectsDbContext");
        var translated = model.GetDbFunctions().Where(f => f.Translation is not null).OrderBy(f => f.ModelName, StringComparer.Ordinal).ToList();
        translated.Count.ShouldBe(2);
        translated.ShouldAllBe(f => f.Schema == "fxr3o" && f.Name == "TranslatedFunction", "the overloads share the store name and the schema");
        translated[0].ModelName.ShouldNotBe(translated[1].ModelName, "the model name tells them apart");

        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3Objects));
        foreach (var function in translated)
        {
            violations.ShouldReport("R3", "FxR3ObjectsDbContext", $"declares database function 'TranslatedFunction' (model name '{function.ModelName}') with HasTranslation", "list it in ReviewedQueryMappings");
        }

        // A reviewed entry for one overload (by context, model name and kind) accepts that one only.
        foreach (var (accepted, other) in new[] { (translated[0], translated[1]), (translated[1], translated[0]) })
        {
            var reviewed = ArchitectureRules.SchemaOwnership(
                Fixtures.Subject(Fixtures.R3Objects),
                reviewedQueryMappings: [new ReviewedQueryMapping("Jornada.Modules.FxR3Objects.FxR3ObjectsDbContext", accepted.ModelName, ReviewedQueryMappings.Translation, "fixture: reviewed")]);
            reviewed.ShouldNotReport($"(model name '{accepted.ModelName}')");
            reviewed.ShouldReport($"(model name '{other.ModelName}') with HasTranslation");
        }

        // The store name, shared by both, is not an entry that accepts either.
        ArchitectureRules.SchemaOwnership(
                Fixtures.Subject(Fixtures.R3Objects),
                reviewedQueryMappings: [new ReviewedQueryMapping("Jornada.Modules.FxR3Objects.FxR3ObjectsDbContext", "TranslatedFunction", ReviewedQueryMappings.Translation, "fixture: reviewed")])
            .Count(violation => violation.Contains("HasTranslation", StringComparison.Ordinal)).ShouldBe(2);
    }

    [Fact]
    public void R3_reports_a_built_in_database_function_whose_name_carries_a_schema_because_ef_writes_the_name_as_given()
    {
        // The evasion is real: the three functions are IsBuiltIn (EF adds no schema), and their names are written into the query as they are, so the call goes to the schema "org".
        var model = ModelOf(Fixtures.R3Objects, "Jornada.Modules.FxR3Objects.FxR3ObjectsDbContext");
        model.GetDbFunctions().Where(f => f.IsBuiltIn).Select(f => f.Name)
            .ShouldBe(["LEN", "org.fn_people", "[org].[fn_other]", "[fn_bracketed]"], ignoreOrder: true);

        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3Objects));

        violations.ShouldReport("R3", "FxR3ObjectsDbContext", "declares built-in database function 'org.fn_people' whose name is not a simple identifier", "EF writes the name of a built-in function as is", "calls a function of that schema");
        violations.ShouldReport("declares built-in database function '[org].[fn_other]' whose name is not a simple identifier");
        violations.ShouldReport("declares built-in database function '[fn_bracketed]' whose name is not a simple identifier");
        violations.ShouldNotReport("built-in database function 'LEN'");
        violations.Count(v => v.Contains("built-in database function", StringComparison.Ordinal)).ShouldBe(3);
    }

    [Theory]
    [InlineData("LEN", true)]
    [InlineData("JSON_VALUE", true)]
    [InlineData("_private1", true)]
    [InlineData("a", true)]
    [InlineData("org.fn_people", false)]
    [InlineData("[fn_people]", false)]
    [InlineData("\"fn_people\"", false)]
    [InlineData("fn people", false)]
    [InlineData("fn-people", false)]
    [InlineData("1fn", false)]
    [InlineData("fn_é", false)]
    [InlineData("éfn", false)]
    [InlineData("fn[1]", false)]
    [InlineData("fn]", false)]
    [InlineData("fn.x", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void R3_tells_a_simple_identifier_from_a_name_that_carries_a_schema_or_any_other_syntax(string? name, bool expected)
    {
        ArchitectureRules.IsSimpleIdentifier(name).ShouldBe(expected);
    }

    [Fact]
    public void R3_accepts_sequences_and_database_functions_inside_the_schema_of_the_module_with_or_without_an_explicit_schema()
    {
        // The clean fixture really declares them (the rule is not vacuous on it): three sequences (one with no schema, which takes the default schema of the model, and one with the
        // schema of the module written in capitals: the same schema, schema names are not case sensitive in the default collation of SQL Server) and
        // four database functions (own schema, default schema and two built-in ones with a simple name: letters, and letters with an underscore).
        var model = ModelOf(Fixtures.Clean, "Jornada.Modules.FxClean.Infrastructure.FxCleanDbContext");
        model.GetSequences().Select(s => $"{s.Schema}.{s.Name}").ShouldBe(["fxclean.gadget_numbers", "fxclean.widget_numbers", "FXCLEAN.upper_numbers"], ignoreOrder: true);
        model.GetDbFunctions().Where(f => !f.IsBuiltIn).Select(f => $"{f.Schema}.{f.Name}").ShouldBe(["fxclean.Rank", "fxclean.Score", "FXCLEAN.Upper"], ignoreOrder: true);
        model.GetDbFunctions().Where(f => f.IsBuiltIn).Select(f => f.Name).ShouldBe(["LEN", "JSON_VALUE"], ignoreOrder: true);

        ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.Clean)).ShouldBeNone("Rule 3 on the clean fixture, with its sequences and functions");
    }

    [Fact]
    public void R3_reports_the_function_of_an_entity_mapped_with_to_function_once_and_not_again_as_a_database_function()
    {
        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3QueryViolator));

        // ToFunction registers a model function made from the name: the entity check reports it (or the reviewed list accepts it) and the function check leaves it alone.
        violations.ShouldReport("FunctionRow", "ToFunction", "fn_people_of_other_schema");
        violations.ShouldNotReport("declares database function");
        violations.Count.ShouldBe(5, "the query, the function and the three stored procedures");
    }

    private static IModel ModelOf(string assemblyName, string contextTypeName)
    {
        var contextType = Assembly.Load(new AssemblyName(assemblyName)).GetType(contextTypeName, throwOnError: true)!;
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType))!;
        builder.UseSqlServer("Server=tcp:architecture-tests.invalid,1433;Database=architecture_tests;User Id=none;Password=none;Encrypt=True");
        using var context = (DbContext)Activator.CreateInstance(contextType, builder.Options)!;
        return context.GetService<IDesignTimeModel>().Model;
    }
}
