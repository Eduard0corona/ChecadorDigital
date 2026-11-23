using System.Reflection;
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
        violations.Count(v => v.Contains($"{caller}.CountAsync", StringComparison.Ordinal)).ShouldBe(3, "three calls in the async method (the state machine is attributed to the method)");
        violations.Count(v => v.Contains($"{caller}.Run ", StringComparison.Ordinal)).ShouldBe(2);
        violations.Count(v => v.Contains($"{caller}.Read ", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public void R5_reports_each_member_of_ado_net_that_runs_or_builds_sql_in_its_own_method_so_that_no_entry_of_the_list_can_be_dropped_unnoticed()
    {
        var violations = ArchitectureRules.RawSql(Fixtures.Subject(Fixtures.R5Ado));

        const string caller = "Jornada.Modules.FxR5Ado.AdoRawCaller";
        violations.ShouldReport($"{caller}.Scalar calls DbCommand.ExecuteScalar ", "hand-written ADO.NET SQL");
        violations.ShouldReport($"{caller}.ReadAsync calls DbCommand.ExecuteReaderAsync", "hand-written ADO.NET SQL");
        violations.ShouldReport($"{caller}.RunAsync calls DbCommand.ExecuteNonQueryAsync", "hand-written ADO.NET SQL");
        violations.ShouldReport($"{caller}.NewBatch calls DbConnection.CreateBatch", "hand-written ADO.NET SQL");
        violations.ShouldReport($"{caller}.NewBatchCommand calls DbBatch.CreateBatchCommand", "hand-written ADO.NET SQL");

        // A data adapter runs the commands it holds (the compiler binds the calls to the DataAdapter class of System.Data.Common, which DbDataAdapter derives from).
        violations.ShouldReport($"{caller}.FillAll calls DataAdapter.Fill", "hand-written ADO.NET SQL");
        violations.ShouldReport($"{caller}.FillShape calls DataAdapter.FillSchema", "hand-written ADO.NET SQL");
        violations.ShouldReport($"{caller}.Save calls DataAdapter.Update", "hand-written ADO.NET SQL");
    }

    [Fact]
    public void R5_exempts_only_a_class_whose_name_ends_in_exactly_Reader_not_one_that_contains_it_or_ends_in_reader_in_another_case()
    {
        // The two classes make a call of the list and are not a reviewed place: a name that merely contains "Reader" (ThreadReaderHelper) or ends in "reader" (Datareader) is no exemption.
        var subject = Fixtures.Subject(Fixtures.R5Ado);
        var violations = ArchitectureRules.RawSql(subject);

        // The exempt class is real and in the same assembly as the violators, so the absence of its calls below is not vacuous.
        subject.TypesOf(Fixtures.R5Ado).ShouldContain(t => t.FullName == "Jornada.Modules.FxR5Ado.AdoReader");

        violations.ShouldReport("Jornada.Modules.FxR5Ado.ThreadReaderHelper.Run calls DbCommand.ExecuteNonQuery", "hand-written ADO.NET SQL");
        violations.ShouldReport("Jornada.Modules.FxR5Ado.Datareader.Run calls DbCommand.ExecuteNonQuery", "hand-written ADO.NET SQL");
        violations.ShouldNotReport("AdoReader");
    }

    [Fact]
    public void R5_does_not_report_members_that_only_share_a_name_with_the_ones_of_ado_net()
    {
        // Fill, FillSchema and Update of a type of our own, of a type that is in a System.Data namespace but is not a data adapter (Grid), and a DataSet, are not the members of a data adapter.
        var violations = ArchitectureRules.RawSql(Fixtures.Subject(Fixtures.R5Ado));

        violations.ShouldNotReport("AdoLookalikes");
        violations.ShouldNotReport("Table.Fill");
        violations.ShouldNotReport("Table.Update");
        violations.ShouldNotReport("Grid.");
        violations.ShouldNotReport("CommandLog");
        violations.ShouldNotReport("Textcommand");
        violations.ShouldNotReport("DataAdapterInfo");
        violations.ShouldNotReport("Textdataadapter");
        violations.Count.ShouldBe(16, "the six of CountAsync, Run and Read, the five single members, the three adapter members and the two classes that only look like a Reader");
    }

    [Fact]
    public void R5_reports_the_sql_that_a_provider_of_ado_net_runs_through_the_begin_end_model_the_xml_reader_and_the_constructors_with_the_text()
    {
        var subject = Fixtures.Subject(Fixtures.R5Provider);

        // The provider is a stand-in in the namespace of the real one (the package cannot be referenced by a fixture): the types are in the fixture assembly, in Microsoft.Data.SqlClient.
        subject.Assemblies.Single().GetTypes().Where(t => t.Namespace == "Microsoft.Data.SqlClient").Select(t => t.Name)
            .ShouldBe(["SqlCommand", "SqlConnection", "SqlDataAdapter"], ignoreOrder: true);

        var violations = ArchitectureRules.RawSql(subject);

        const string caller = "Jornada.Modules.FxR5Provider.ProviderCaller";
        violations.ShouldReport($"{caller}.BeginReader calls SqlCommand.BeginExecuteReader", "hand-written ADO.NET SQL", "*Reader class");
        violations.ShouldReport($"{caller}.BeginNonQuery calls SqlCommand.BeginExecuteNonQuery");
        violations.ShouldReport($"{caller}.BeginXmlReader calls SqlCommand.BeginExecuteXmlReader");
        violations.ShouldReport($"{caller}.EndAll calls SqlCommand.EndExecuteReader");
        violations.ShouldReport($"{caller}.EndAll calls SqlCommand.EndExecuteNonQuery");
        violations.ShouldReport($"{caller}.EndAll calls SqlCommand.EndExecuteXmlReader");
        violations.ShouldReport($"{caller}.Xml calls SqlCommand.ExecuteXmlReader ");
        violations.ShouldReport($"{caller}.XmlAsync calls SqlCommand.ExecuteXmlReaderAsync");
        violations.ShouldReport($"{caller}.SetText calls SqlCommand.set_CommandText");

        // The text goes in through the constructor of a command or an adapter (nothing else in these methods touches CommandText or runs anything).
        violations.ShouldReport($"{caller}.CommandFromText builds SqlCommand with its SQL text", "hand-written ADO.NET SQL");
        violations.ShouldReport($"{caller}.CommandFromTextOnly builds SqlCommand with its SQL text");
        violations.ShouldReport($"{caller}.AdapterFromText builds SqlDataAdapter with its SQL text");
        violations.ShouldReport($"{caller}.AdapterFromTextAndConnectionString builds SqlDataAdapter with its SQL text");

        // The adapter of the provider inherits Fill and Update from the data adapter classes of System.Data.Common.
        violations.ShouldReport($"{caller}.Fill calls DataAdapter.Fill");
        violations.ShouldReport($"{caller}.Save calls DataAdapter.Update");
        violations.Count.ShouldBe(15);
    }

    [Fact]
    public void R5_accepts_the_provider_types_in_a_reader_class_and_without_sql_text()
    {
        var violations = ArchitectureRules.RawSql(Fixtures.Subject(Fixtures.R5Provider));

        // The *Reader class builds commands and adapters with text and runs them: the reviewed place.
        violations.ShouldNotReport("ProviderReader");

        // A connection built from a connection string, a command or an adapter built without text, and an adapter that wraps a command are not hand-written SQL.
        violations.ShouldNotReport("ProviderQuiet");
        violations.ShouldNotReport("builds SqlConnection");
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
        violations.ShouldNotReport("DapperishCaller");
        violations.ShouldNotReport("Helper.Count");

        // A type of the library used in a signature is a dependency, not a call: it is reported as such (any type of the assembly or the namespace counts, not only SqlMapper).
        violations.ShouldReport($"{caller} depends on the Dapper type Dapper.DynamicParameters", "(Dapper)");
        violations.ShouldReport($"{caller}.Count calls DynamicParameters.get_Count", "(Dapper)");
        violations.ShouldNotReport("DapperReader");
        violations.ShouldNotReport("DbCommand");
        violations.Count(v => !v.Contains("DapperByAssemblyCaller", StringComparison.Ordinal)).ShouldBe(4, "the two calls through SqlMapper, the call to the stand-in's property and the dependency on its type; the type parameters of the stand-in's own generic method are not a use of Dapper, and the *Reader class is exempt");
    }

    [Fact]
    public void R5_recognises_dapper_by_the_name_of_the_assembly_when_its_types_are_in_another_namespace_and_not_a_namespace_that_only_starts_like_dapper()
    {
        var subject = Fixtures.Subject(Fixtures.R5Dapper);

        // The extension library is an assembly named Dapper.FxContrib whose type is in FxContrib.Extensions: the namespace says nothing, the assembly name does.
        var contrib = Assembly.Load(new AssemblyName("Dapper.FxContrib"));
        contrib.GetTypes().Select(t => t.Namespace).Distinct().ShouldBe(["FxContrib.Extensions"]);

        var violations = ArchitectureRules.RawSql(subject);

        violations.ShouldReport("Jornada.Modules.FxR5Dapper.DapperByAssemblyCaller.Add calls ContribMapper.Insert", "(Dapper)", "only for *Reader classes");

        // The namespace Dapperish.Tools starts with the letters of Dapper without being Dapper (the rule compares whole segments, not a prefix): not reported.
        violations.ShouldNotReport("Dapperish");
        violations.ShouldNotReport("DapperishCaller");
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

        // A type of our own with methods called FromSqlRaw and ExecuteSqlRaw is called from a class that is not a Reader: the rule recognises EF Core by its namespace, not by the name of a method.
        subject.TypesOf(Fixtures.Clean)
            .Where(t => t.FullName.EndsWith("NotEfCaller", StringComparison.Ordinal))
            .SelectMany(t => t.Dependencies.OfType<MethodCallDependency>())
            .Select(c => c.TargetMember.Name)
            .ShouldContain(name => name.StartsWith("ExecuteSqlRaw(", StringComparison.Ordinal));

        ArchitectureRules.RawSql(subject).ShouldBeNone("Rule 5 on the clean fixture, with ADO.NET inside a *Reader class, FromSql interpolated and methods that only look like the raw ones of EF Core");
    }
}
