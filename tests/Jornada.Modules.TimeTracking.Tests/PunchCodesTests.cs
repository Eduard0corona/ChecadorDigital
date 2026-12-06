using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Punches;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>The one place that maps the vocabularies of a punch between the request, the domain, the rule of verification and the events.</summary>
public sealed class PunchCodesTests
{
    [Fact]
    public void Each_type_of_the_request_maps_to_the_type_of_the_same_name_in_the_domain_the_rule_and_the_events()
    {
        foreach (var text in PunchVocabulary.PunchTypes)
        {
            var type = PunchCodes.TypeOf(text);

            type.ToString().ShouldBe(text);
            PunchCodes.RuleTypeOf(type).ToString().ShouldBe(text);
            PunchCodes.CodeOf(type).ToString().ShouldBe(text);
        }

        Enum.GetValues<PunchType>().Select(PunchCodes.CodeOf).Distinct().Count().ShouldBe(Enum.GetValues<PunchTypeCode>().Length);
        Enum.GetValues<PunchType>().Select(PunchCodes.RuleTypeOf).Distinct().Count().ShouldBe(Enum.GetValues<RulePunchType>().Length);
        Should.Throw<ArgumentOutOfRangeException>(() => PunchCodes.TypeOf("1"), "a number is not a type, as Enum.Parse would take it");
    }

    [Fact]
    public void Each_status_maps_to_the_status_of_the_same_name_on_the_wire()
    {
        foreach (var status in Enum.GetValues<PunchStatus>())
        {
            PunchCodes.CodeOf(status).ToString().ShouldBe(status.ToString());
        }

        Enum.GetValues<PunchStatusCode>().Length.ShouldBe(Enum.GetValues<PunchStatus>().Length);
    }

    [Fact]
    public void Each_type_of_break_of_the_column_maps_to_the_type_of_the_same_name_in_the_queries_of_other_modules()
    {
        PunchVocabulary.BreakTypes.Select(static text => PunchCodes.BreakCodeOf(text).ToString()).ShouldBe(PunchVocabulary.BreakTypes);
        PunchVocabulary.BreakTypes.Count.ShouldBe(Enum.GetValues<PunchBreakTypeCode>().Length);
        Should.Throw<ArgumentOutOfRangeException>(() => PunchCodes.BreakCodeOf("meal"), "the column holds the names as they are");
    }

    [Fact]
    public void Each_reason_of_an_attempt_maps_to_the_reason_of_the_same_name_on_the_wire_and_in_the_column()
    {
        foreach (var reason in Enum.GetValues<AttemptReason>())
        {
            PunchCodes.CodeOf(reason).ToString().ShouldBe(reason.ToString());
        }

        Enum.GetValues<PunchAttemptReasonCode>().Length.ShouldBe(Enum.GetValues<AttemptReason>().Length);
        PunchVocabulary.AttemptReasons.ShouldBe(Enum.GetNames<PunchAttemptReasonCode>(), "06 ENT-PunchAttempt Reason, in the CHECK of the column");
    }

    [Fact]
    public void The_options_of_review_min_severity_are_the_severities_of_the_domain()
    {
        RiskSeverities.All.Select(PunchCodes.SeverityOf).ShouldBe(Enum.GetValues<Severity>());
        Should.Throw<ArgumentOutOfRangeException>(() => PunchCodes.SeverityOf("Critical"));
    }
}
