using Jornada.Modules.Requests.Domain.Approvals;
using NodaTime;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The canonical texts of <c>LevelsJson</c> and <c>EscalationJson</c> (06 ENT-ApprovalRoute; BLK-F2-004 part 4h-1): what is written reads back as the same
/// route, the texts are those of 06, and only the canonical text is read.
/// </summary>
public sealed class RouteJsonTests
{
    [Fact]
    public void RN_200_the_levels_of_06_are_written_and_read_back_with_a_threshold_a_specific_user_and_the_reference_of_PunchCorrection()
    {
        ConfiguredLevel[] levels =
        [
            new(1, LevelAssignee.DirectManager),
            new(2, LevelAssignee.HrOfScope, when: new RouteThreshold("days", 10)),
        ];
        var text = RouteJson.WriteLevels(levels);

        text.ShouldBe("""[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10}}}]""", "the example of 06");
        var read = RouteJson.ReadLevels(text).ShouldNotBeNull();
        read.Select(static level => (level.Level, level.Assignee, level.When)).ShouldBe(levels.Select(static level => (level.Level, level.Assignee, level.When)));

        var user = User(7);
        var named = RouteJson.WriteLevels([new(1, LevelAssignee.DirectManager), new(2, LevelAssignee.SpecificUser, user, when: new RouteThreshold("minutes", 120))]);
        named.ShouldBe("[{\"level\":1,\"assignee\":\"DirectManager\"},{\"level\":2,\"assignee\":\"SpecificUser\",\"userId\":\"" + user.Value + "\",\"when\":{\"minutes\":{\"gt\":120}}}]");
        RouteJson.ReadLevels(named).ShouldNotBeNull()[1].User.ShouldBe(user);

        var reference = RouteJson.WriteLevels(RouteRules.MandatoryLevels(RouteSubjectKind.PunchCorrection));
        reference.ShouldBe("""[{"level":1,"assignee":"PolicyReference","policy":"Correction.employee_request_approver"}]""", "06, PA-F2-004-43 (c)");
        RouteJson.ReadLevels(reference).ShouldNotBeNull().Single().Policy.ShouldBe(RouteRules.CorrectionApproverPolicy);
    }

    [Fact]
    public void RN_203_both_forms_of_EscalationJson_are_the_texts_of_06_and_read_back_as_the_same_rule()
    {
        var escalation = new EscalationRule(Duration.FromHours(48), EscalationClock.Business, [Spec(ApproverKind.ManagerOfManager), Spec(ApproverKind.HrOfScope)]);
        var text = RouteJson.WriteEscalation(escalation);
        text.ShouldBe("""{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":null}""");
        var read = RouteJson.ReadEscalation(text).ShouldNotBeNull();
        (read.Mode, read.Window, read.Clock, read.LeadBeforeStart).ShouldBe((EscalationMode.Escalation, Duration.FromHours(48), EscalationClock.Business, (Duration?)null));
        read.Destinations.Select(static destination => destination.Kind).ShouldBe([ApproverKind.ManagerOfManager, ApproverKind.HrOfScope]);

        var permission = new EscalationRule(Duration.FromHours(2), EscalationClock.Natural, [Spec(ApproverKind.ManagerOfManager)], Duration.FromMinutes(60));
        RouteJson.WriteEscalation(permission).ShouldBe("""{"mode":"Escalation","window":"PT2H","clock":"Natural","destinations":["ManagerOfManager"],"leadBeforeStart":"PT60M"}""");
        RouteJson.ReadEscalation(RouteJson.WriteEscalation(permission)).ShouldNotBeNull().LeadBeforeStart.ShouldBe(Duration.FromMinutes(60));

        var notice = RouteJson.WriteEscalation(EscalationRule.NoticeOnly(Spec(ApproverKind.HrOfScope)));
        notice.ShouldBe("""{"mode":"NoticeOnly","notify":"HrOfScope"}""", "06: no window, clock, destinations nor lead");
        var readNotice = RouteJson.ReadEscalation(notice).ShouldNotBeNull();
        (readNotice.Mode, readNotice.Notify!.Kind, readNotice.Destinations.Count).ShouldBe((EscalationMode.NoticeOnly, ApproverKind.HrOfScope, 0));
        readNotice.DueAfter(Local(MexicoCity, 2027, 1, 8, 17), []).ShouldBeNull("a notice is never due: its step has no DueAtUtc (06 ENT-ApprovalStep)");
    }

    [Fact]
    public void The_literal_examples_of_06_are_read_as_they_are_written()
    {
        // 06 ENT-ApprovalRoute: the escalation of a permission, with the lead of RN-203 written as 06 writes it.
        const string permission = """{"mode":"Escalation","window":"PT2H","clock":"Natural","destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":"PT60M"}""";
        var read = RouteJson.ReadEscalation(permission).ShouldNotBeNull();
        read.LeadBeforeStart.ShouldBe(Duration.FromMinutes(60));
        RouteJson.WriteEscalation(read).ShouldBe(permission);

        // 06 ENT-ApprovalRoute: the literal example of EscalationJson.
        const string example = """{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":null}""";
        RouteJson.WriteEscalation(RouteJson.ReadEscalation(example).ShouldNotBeNull()).ShouldBe(example);
    }

    [Theory]
    [InlineData(1, "PT1M")]
    [InlineData(60, "PT1H")]
    [InlineData(90, "PT1H30M")]
    [InlineData(2880, "PT48H")]
    [InlineData(0, "PT0M")]
    public void A_window_is_written_in_hours_and_the_minutes_left_after_them(int minutes, string text) =>
        RouteJson.WriteWindow(Duration.FromMinutes(minutes)).ShouldBe(text);

    [Theory]
    [InlineData(60, "PT60M")]
    [InlineData(90, "PT90M")]
    [InlineData(1, "PT1M")]
    [InlineData(0, "PT0M")]
    public void A_lead_is_written_in_whole_minutes_as_06_writes_it(int minutes, string text) =>
        RouteJson.WriteLead(Duration.FromMinutes(minutes)).ShouldBe(text);

    [Theory]
    [InlineData("""[{"level":1, "assignee":"DirectManager"}]""")]
    [InlineData("""[{"assignee":"DirectManager","level":1}]""")]
    [InlineData("""[{"level":1,"assignee":"directManager"}]""")]
    [InlineData("""[{"level":1,"assignee":"Director"}]""")]
    [InlineData("""[{"level":1,"assignee":"DirectManager","extra":true}]""")]
    [InlineData("""[{"level":"1","assignee":"DirectManager"}]""")]
    [InlineData("""[{"level":1,"assignee":"SpecificUser"}]""")]
    [InlineData("""[{"level":1,"assignee":"DirectManager","userId":"00000000-0000-7000-9000-000000000007"}]""")]
    [InlineData("""[{"level":1,"assignee":"SpecificUser","userId":"00000000-0000-7000-9000-00000000000A"}]""")]
    [InlineData("""[{"level":1,"assignee":"PolicyReference"}]""")]
    [InlineData("""[{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10.5}}}]""")]
    [InlineData("""[{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":-1}}}]""")]
    [InlineData("""[{"level":2,"assignee":"HrOfScope","when":{"days":{"gte":10}}}]""")]
    [InlineData("""[{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10},"minutes":{"gt":1}}}]""")]
    [InlineData("""[]""")]
    [InlineData("""{"level":1,"assignee":"DirectManager"}""")]
    [InlineData("""not json""")]
    public void Only_the_canonical_text_of_the_levels_is_read(string text) => RouteJson.ReadLevels(text).ShouldBeNull();

    [Theory]
    [InlineData("""{"mode":"Escalation","window":"PT60M","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""")]
    [InlineData("""{"mode":"Escalation","window":"PT0M","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""")]
    [InlineData("""{"mode":"Escalation","window":"PT2H","clock":"Natural","destinations":["HrOfScope"],"leadBeforeStart":"PT1H"}""")]
    [InlineData("""{"mode":"Escalation","window":"PT2H","clock":"Natural","destinations":["HrOfScope"],"leadBeforeStart":"PT0H60M"}""")]
    [InlineData("""{"mode":"Escalation","window":"P2D","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""")]
    [InlineData("""{"mode":"Escalation","window":"PT48H","clock":"business","destinations":["HrOfScope"],"leadBeforeStart":null}""")]
    [InlineData("""{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["SpecificUser"],"leadBeforeStart":null}""")]
    [InlineData("""{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"]}""")]
    [InlineData("""{"window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""")]
    [InlineData("""{"mode":"NoticeOnly","notify":"HrOfScope","window":"PT48H"}""")]
    [InlineData("""{"mode":"NoticeOnly","notify":"DirectManager"}""")]
    [InlineData("""{"mode":"NoticeOnly"}""")]
    [InlineData("""{"mode":"Notice","notify":"HrOfScope"}""")]
    [InlineData("""[]""")]
    public void Only_the_canonical_text_of_the_escalation_is_read(string text) => RouteJson.ReadEscalation(text).ShouldBeNull();

    [Fact]
    public void A_threshold_that_is_not_a_whole_number_nor_a_destination_the_text_cannot_name_is_ever_written()
    {
        Should.Throw<ArgumentException>(() => RouteJson.WriteLevels([new(1, LevelAssignee.DirectManager), new(2, LevelAssignee.HrOfScope, when: new RouteThreshold("days", 1.5m))]));
        Should.Throw<ArgumentException>(() => RouteJson.WriteLevels([]));
        Should.Throw<ArgumentException>(() => RouteJson.WriteEscalation(new EscalationRule(Duration.FromHours(4), EscalationClock.Business, [new ApproverSpec(ApproverKind.SpecificUser, S)])));
        Should.Throw<ArgumentException>(() => RouteJson.WriteWindow(Duration.FromSeconds(30)));
        Should.Throw<ArgumentException>(() => RouteJson.WriteLead(Duration.FromMinutes(-1)));
        Should.Throw<ArgumentException>(() => new ConfiguredLevel(1, LevelAssignee.SpecificUser));
        Should.Throw<ArgumentException>(() => new ConfiguredLevel(1, LevelAssignee.PolicyReference));
        Should.Throw<ArgumentException>(() => new ConfiguredLevel(1, LevelAssignee.DirectManager, policy: RouteRules.CorrectionApproverPolicy));
    }
}
