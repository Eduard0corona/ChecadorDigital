using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Schedules;

/// <summary>
/// The decision <c>warn</c> / <c>block</c> of RN-047 (<c>P.Attendance.schedule_excess_action</c>): a rule of minors always blocks (level F); the others
/// follow the policy of the levels an assignment reaches, and a template or a rotation saved on its own always warns (<c>PA-F2-003-10</c>).
/// </summary>
public sealed class ScheduleActionsTests
{
    private static readonly string[] OtherCodes =
    [
        ScheduleWarnings.DailyMaxExceeded, ScheduleWarnings.WeeklyMaxExceeded, ScheduleWarnings.ContinuousShiftWithoutBreak, ScheduleWarnings.NoWeeklyRestDay,
    ];

    public static TheoryData<string> MinorRules() => [.. MinorScheduleRules.Codes.Order(StringComparer.Ordinal)];

    public static TheoryData<string> OtherRules() => [.. OtherCodes];

    [Theory]
    [MemberData(nameof(MinorRules))]
    public void RN_047_a_finding_of_a_minor_always_blocks_whatever_the_policy_says_and_with_no_level_reached(string code)
    {
        ScheduleActions.ActionOf(Finding(code), []).ShouldBe(ScheduleAction.Block);
        ScheduleActions.ActionOf(Finding(code), [ScheduleAction.Warn]).ShouldBe(ScheduleAction.Block);
        ScheduleActions.ActionOf(Finding(code), [ScheduleAction.Block]).ShouldBe(ScheduleAction.Block);
    }

    [Theory]
    [MemberData(nameof(OtherRules))]
    public void RN_047_the_other_findings_follow_schedule_excess_action_at_the_levels_an_assignment_reaches(string code)
    {
        ScheduleActions.ActionOf(Finding(code), [ScheduleAction.Warn]).ShouldBe(ScheduleAction.Warn);
        ScheduleActions.ActionOf(Finding(code), [ScheduleAction.Warn, ScheduleAction.Warn]).ShouldBe(ScheduleAction.Warn);
        ScheduleActions.ActionOf(Finding(code), [ScheduleAction.Block]).ShouldBe(ScheduleAction.Block);
        ScheduleActions.ActionOf(Finding(code), [ScheduleAction.Warn, ScheduleAction.Block]).ShouldBe(ScheduleAction.Block, "block at any level reached");
    }

    [Theory]
    [MemberData(nameof(OtherRules))]
    public void A_template_or_a_rotation_saved_on_its_own_reaches_no_level_and_always_warns(string code) =>
        ScheduleActions.ActionOf(Finding(code), []).ShouldBe(ScheduleAction.Warn);

    [Fact]
    public void The_findings_are_split_by_what_they_do_in_their_order()
    {
        var daily = Finding(ScheduleWarnings.DailyMaxExceeded);
        var sunday = Finding(MinorScheduleRules.MinorSundayScheduled);
        var weekly = Finding(ScheduleWarnings.WeeklyMaxExceeded);
        var period = Finding(MinorScheduleRules.MinorPeriodWithoutRest);

        var decision = ScheduleActions.Decide([daily, sunday, weekly, period], [ScheduleAction.Warn]);
        decision.IsBlocked.ShouldBeTrue();
        decision.Blocking.ShouldBe([sunday, period]);
        decision.Warnings.ShouldBe([daily, weekly]);

        var warned = ScheduleActions.Decide([daily, weekly], [ScheduleAction.Warn]);
        warned.IsBlocked.ShouldBeFalse();
        warned.Warnings.ShouldBe([daily, weekly]);

        ScheduleActions.Decide([daily, weekly], [ScheduleAction.Block]).Blocking.ShouldBe([daily, weekly]);
        ScheduleActions.Decide([], [ScheduleAction.Block]).IsBlocked.ShouldBeFalse();
    }

    [Theory]
    [InlineData("warn", false)]
    [InlineData("block", true)]
    public void The_policy_has_two_values(string value, bool blocks) =>
        ScheduleActions.Parse(value).ShouldBe(blocks ? ScheduleAction.Block : ScheduleAction.Warn);

    [Theory]
    [InlineData("Block")]
    [InlineData("")]
    [InlineData("allow")]
    [InlineData(null)]
    public void Any_other_value_of_the_policy_is_a_wrong_catalogue_and_never_a_default(string? value) =>
        Should.Throw<InvalidOperationException>(() => ScheduleActions.Parse(value));

    private static ScheduleWarning Finding(string code) => new(code, "LFT", null, new LocalDate(2027, 1, 4), code);
}
