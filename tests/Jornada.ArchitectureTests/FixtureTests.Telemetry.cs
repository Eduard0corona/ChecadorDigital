using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>
/// Rule R9, a single meter and a single activity source (PRV-002, SEC-047): only <c>Jornada.SharedKernel</c> creates them, so everything that emits metrics
/// or spans goes through the closed list of tags of the pipeline. A SUPUESTO of BLK-F0-003 (it is not one of rules 1 to 5 of 05 §3.4); finding V-PRIV 4b of round 2.
/// </summary>
public partial class FixtureTests
{
    [Fact]
    public void PRV_002_R9_reports_a_meter_and_an_activity_source_created_outside_shared_kernel_in_every_form()
    {
        var violations = ArchitectureRules.TelemetryOwnership(Fixtures.Subject(Fixtures.TelemetryViolator));

        const string owner = "Jornada.FxTelemetryViolator";
        violations.ShouldReport($"{owner}.OwnTelemetry..cctor creates a Meter with Meter..ctor(System.String,System.String)", "one meter and one activity source", "JornadaTelemetry.Meter");
        violations.ShouldReport($"{owner}.OwnTelemetry..cctor creates a Meter with Meter..ctor(System.Diagnostics.Metrics.MeterOptions)");
        violations.ShouldReport($"{owner}.OwnTelemetry..cctor creates an ActivitySource with ActivitySource..ctor(System.String)", "JornadaTelemetry.ActivitySource");
        violations.ShouldReport($"{owner}.DerivedMeter..ctor creates a Meter with Meter..ctor(System.String)");
        violations.ShouldReport($"{owner}.FactoryMeters..ctor creates a Meter with MeterFactoryExtensions.Create(");
        violations.ShouldReport($"{owner}.FactoryMeters..ctor creates a Meter with IMeterFactory.Create(");
        violations.ShouldReport("in Jornada.FxTelemetryViolator:");
    }

    [Fact]
    public void PRV_002_R9_accepts_an_assembly_that_only_uses_the_platform_telemetry_and_a_type_that_is_merely_called_meter()
    {
        var subject = Fixtures.Subject(Fixtures.TelemetryClean);

        // The negative case is real: the clean fixture uses the one meter and the span helper of SharedKernel, creates an instrument on a meter it receives,
        // and instantiates a Meter of its own that is not the one of System.Diagnostics.Metrics.
        var targets = subject.TypesOf(Fixtures.TelemetryClean).SelectMany(t => t.Dependencies).Select(d => d.Target.FullName).ToList();
        targets.ShouldContain("Jornada.SharedKernel.Telemetry.JornadaTelemetry");
        targets.ShouldContain("Jornada.SharedKernel.Telemetry.JornadaSpans");
        targets.ShouldContain("System.Diagnostics.Metrics.Meter");
        targets.ShouldContain("Jornada.FxTelemetryClean.Gauges.Meter");

        ArchitectureRules.TelemetryOwnership(subject).ShouldBeNone("Rule R9 on the clean fixture");
    }

    [Fact]
    public void PRV_002_R9_accepts_the_creation_in_an_assembly_that_is_in_the_allow_list_and_nowhere_else()
    {
        var subject = Fixtures.Subject(Fixtures.TelemetryViolator);

        ArchitectureRules.TelemetryOwnership(subject, [Fixtures.TelemetryViolator]).ShouldBeNone("Rule R9 with the creator in the allow list");
        ArchitectureRules.TelemetryOwnership(subject, ["Jornada.SharedKernel"]).ShouldReport(Fixtures.TelemetryViolator, "creates a Meter");
        ArchitectureRules.TelemetryOwners.ShouldBe(["Jornada.SharedKernel"]);
    }
}
