using System.Reflection;
using System.Text.RegularExpressions;
using Jornada.SharedKernel.Telemetry;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

/// <summary>
/// The telemetry vocabulary is the single source that the emitters (Jornada.Application, the modules) and the filter of the host
/// pipeline (Jornada.ServiceDefaults) share (review findings 5.1, 6.3, 7.0). The privacy review of a new tag name happens in
/// <c>PRV_002_TelemetryEventSchemaHasNoPersonalData</c> (Jornada.ServiceDefaults.Tests), which fixes the whitelist on its own.
/// </summary>
public partial class TelemetryVocabularyTests
{
    [Fact]
    public void The_allowed_list_is_exactly_the_set_of_tag_constants()
    {
        // A tag constant that is not on the list would be dropped by the pipeline (the original defect); a name on the list with
        // no constant would be a tag nobody can emit without a magic string.
        var constants = ConstantsOf(typeof(JornadaTelemetry.Tags));

        JornadaTelemetry.AllowedTagNames.Order(StringComparer.Ordinal).ShouldBe(constants.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Tag_names_are_unique_lower_case_dotted_identifiers()
    {
        var constants = ConstantsOf(typeof(JornadaTelemetry.Tags));

        constants.Distinct(StringComparer.Ordinal).Count().ShouldBe(constants.Count);
        constants.ShouldAllBe(name => TagNameFormat().IsMatch(name));
    }

    [Fact]
    public void The_outcomes_are_the_four_documented_values()
    {
        ConstantsOf(typeof(JornadaTelemetry.Outcomes)).Order(StringComparer.Ordinal).ShouldBe(["canceled", "error", "failure", "success"]);
    }

    [Fact]
    public void There_is_one_meter_and_one_activity_source_both_named_jornada()
    {
        JornadaTelemetry.MeterName.ShouldBe("Jornada");
        JornadaTelemetry.ActivitySourceName.ShouldBe("Jornada");
        JornadaTelemetry.Meter.Name.ShouldBe("Jornada");
        JornadaTelemetry.ActivitySource.Name.ShouldBe("Jornada");
    }

    private static List<string> ConstantsOf(Type type) =>
        [.. type.GetFields(BindingFlags.Public | BindingFlags.Static).Where(field => field.IsLiteral).Select(field => (string)field.GetRawConstantValue()!)];

    [GeneratedRegex("^[a-z]+(\\.[a-z]+)?$")]
    private static partial Regex TagNameFormat();
}
