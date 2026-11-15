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
        violations.ShouldNotReport("LEN");
        violations.ShouldNotReport("own_rows");
        violations.Count.ShouldBe(4, "the table of the entity is in the schema of the module: only two sequences and two functions are reported; the built-in function names no schema");
    }

    [Fact]
    public void R3_accepts_sequences_and_database_functions_inside_the_schema_of_the_module_with_or_without_an_explicit_schema()
    {
        // The clean fixture really declares them (the rule is not vacuous on it): two sequences (one with no schema, which takes the default schema of the model) and
        // three database functions (own schema, default schema and a built-in one).
        var model = ModelOf(Fixtures.Clean, "Jornada.Modules.FxClean.Infrastructure.FxCleanDbContext");
        model.GetSequences().Select(s => $"{s.Schema}.{s.Name}").ShouldBe(["fxclean.gadget_numbers", "fxclean.widget_numbers"], ignoreOrder: true);
        model.GetDbFunctions().Where(f => !f.IsBuiltIn).Select(f => $"{f.Schema}.{f.Name}").ShouldBe(["fxclean.Rank", "fxclean.Score"], ignoreOrder: true);
        model.GetDbFunctions().Count(f => f.IsBuiltIn).ShouldBe(1);

        ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.Clean)).ShouldBeNone("Rule 3 on the clean fixture, with its sequences and functions");
    }

    [Fact]
    public void R3_reports_the_function_of_an_entity_mapped_with_to_function_once_and_not_again_as_a_database_function()
    {
        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3QueryViolator));

        // ToFunction registers a model function made from the name: the entity check reports it (or the reviewed list accepts it) and the function check leaves it alone.
        violations.ShouldReport("FunctionRow", "ToFunction", "fn_people_of_other_schema");
        violations.ShouldNotReport("declares database function");
        violations.Count.ShouldBe(3);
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
