using ArchUnitNET.Domain.Dependencies;
using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>
/// Rule 5 (05 §3.4) beyond the raw methods of EF Core (ronda 3, V2-ARCH 3): "SQL crudo solo con <c>FromSql($"...")</c> parametrizado o Dapper en clases <c>*Reader</c>
/// revisadas" also rules out hand-written ADO.NET and Dapper anywhere else.
/// </summary>
public partial class FixtureTests
{
    [Fact]
    public void R5_reports_hand_written_ado_net_sql_outside_a_reader_class_the_command_its_text_and_its_execution()
    {
        var violations = ArchitectureRules.RawSql(Fixtures.Subject(Fixtures.R5Ado));

        const string caller = "Jornada.Modules.FxR5Ado.AdoRawCaller";
        violations.ShouldReport($"{caller}.CountAsync calls DbConnection.CreateCommand", "hand-written ADO.NET SQL", "*Reader class");
        violations.ShouldReport($"{caller}.CountAsync calls DbCommand.set_CommandText", "hand-written ADO.NET SQL");
        violations.ShouldReport($"{caller}.CountAsync calls DbCommand.ExecuteScalarAsync", "hand-written ADO.NET SQL");
        violations.ShouldReport($"{caller}.Run calls DbCommand.set_CommandText");
        violations.ShouldReport($"{caller}.Run calls DbCommand.ExecuteNonQuery");
        violations.ShouldReport($"{caller}.Read calls DbCommand.ExecuteReader");
        violations.ShouldNotReport("(EF Core raw SQL)");
        violations.ShouldNotReport("AdoReader");
        violations.Count.ShouldBe(6, "three calls in the async method (the state machine is attributed to the method), two in Run and one in Read; the *Reader class makes the same calls and is exempt");
    }

    [Fact]
    public void R5_reports_dapper_outside_a_reader_class_by_its_namespace_because_the_package_is_not_in_the_repository()
    {
        var subject = Fixtures.Subject(Fixtures.R5Dapper);

        // Dapper is not referenced by this repository: the fixture declares a local type in the Dapper namespace, and the assembly is not named Dapper.
        subject.AssemblyNames.ShouldBe([Fixtures.R5Dapper]);
        subject.Assemblies.Single().GetTypes().Select(t => t.FullName).ShouldContain("Dapper.SqlMapper");

        var violations = ArchitectureRules.RawSql(subject);

        const string caller = "Jornada.Modules.FxR5Dapper.DapperCaller";
        violations.ShouldReport($"{caller}.Ids calls SqlMapper.Query", "(Dapper)", "only for *Reader classes");
        violations.ShouldReport($"{caller}.Touch calls SqlMapper.Execute", "(Dapper)");

        // A type of the library used in a signature is a dependency, not a call: it is reported as such (any type of the assembly or the namespace counts, not only SqlMapper).
        violations.ShouldReport($"{caller} depends on the Dapper type Dapper.DynamicParameters", "(Dapper)");
        violations.ShouldReport($"{caller}.Count calls DynamicParameters.get_Count", "(Dapper)");
        violations.ShouldNotReport("DapperReader");
        violations.ShouldNotReport("DbCommand");
        violations.Count.ShouldBe(4, "the two calls through SqlMapper, the call to the stand-in's property and the dependency on its type; the type parameters of the stand-in's own generic method are not a use of Dapper, and the *Reader class is exempt");
    }

    [Fact]
    public void R5_accepts_ado_net_and_dapper_inside_a_reader_class_and_parametrized_from_sql_everywhere()
    {
        var subject = Fixtures.Subject(Fixtures.Clean);

        // The exemption is exercised: the Reader of the clean fixture really creates a command, sets its text and executes it, and another class uses the parametrized FromSql.
        var adoCalls = subject.TypesOf(Fixtures.Clean)
            .Where(t => t.FullName.StartsWith("Jornada.Modules.FxClean.Infrastructure.FxCleanAdoReader", StringComparison.Ordinal))
            .SelectMany(t => t.Dependencies.OfType<MethodCallDependency>())
            .Select(c => c.TargetMember.Name)
            .ToList();
        adoCalls.ShouldContain(name => name.StartsWith("CreateCommand", StringComparison.Ordinal));
        adoCalls.ShouldContain(name => name.StartsWith("set_CommandText", StringComparison.Ordinal));
        adoCalls.ShouldContain(name => name.StartsWith("ExecuteScalarAsync", StringComparison.Ordinal));
        subject.TypesOf(Fixtures.Clean)
            .Where(t => t.FullName.EndsWith("WidgetQueries", StringComparison.Ordinal))
            .SelectMany(t => t.Dependencies.OfType<MethodCallDependency>())
            .ShouldContain(call => call.TargetMember.Name.StartsWith("FromSql(", StringComparison.Ordinal));

        ArchitectureRules.RawSql(subject).ShouldBeNone("Rule 5 on the clean fixture, with ADO.NET inside a *Reader class and FromSql interpolated");
    }
}
