using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using static Jornada.Modules.Attendance.Tests.Timesheets.TimesheetFixtures;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>The versions of the summary of a week (RN-169, RN-188): a change of the content is a new version; the answer of the earlier one stays.</summary>
public sealed class TimesheetVersionsTests
{
    private static readonly Guid FirstId = Guid.Parse("0193f1a0-0000-7000-8000-0000000000f1");

    private static byte[] WeekHash(TimesheetContent content) => TimesheetCanonical.Sha256(TimesheetCanonical.Week(content), Canonical);

    private static byte[] StoredWeekHash(TimesheetContent content, int version, ChainCut? head) =>
        TimesheetCanonical.Sha256(TimesheetCanonical.WeekOf(TimesheetCanonical.Document(content, version, head)), Canonical);

    private static TimesheetContent Corrected()
    {
        var content = TwoDays();
        var monday = content.Days[0];
        return Content(
            content.Week,
            monday with { Corrections = [new TimesheetCorrection(Guid.Parse("0193f1a0-0000-7000-8000-0000000000c1"), CorrectionStatusCode.Accepted)] },
            content.Days[1]);
    }

    [Fact]
    public void A_week_without_a_version_gets_version_one()
    {
        TimesheetVersions.Plan(null, WeekHash(TwoDays())).ShouldBe(new TimesheetVersionPlan(TimesheetVersionStep.First, 1, null));
    }

    [Fact]
    public void The_same_content_with_another_head_of_the_chain_issues_nothing()
    {
        // A fact of another week moved the head of the chain; the content of this week did not change.
        var latest = new TimesheetLatestVersion(FirstId, 1, TimesheetStatus.Pending, StoredWeekHash(TwoDays(), 1, new ChainCut(41, Hash(0x41))));

        TimesheetVersions.Plan(latest, StoredWeekHash(TwoDays(), 2, new ChainCut(57, Hash(0x57))))
            .ShouldBe(new TimesheetVersionPlan(TimesheetVersionStep.Unchanged, 1, null));
    }

    [Theory]
    [InlineData(nameof(TimesheetStatus.Pending))]
    [InlineData(nameof(TimesheetStatus.Acknowledged))]
    [InlineData(nameof(TimesheetStatus.Objected))]
    [InlineData(nameof(TimesheetStatus.NoResponse))]
    public void A_change_of_the_content_issues_the_next_version_and_supersedes_the_latest_whatever_it_had(string answered)
    {
        var status = Enum.Parse<TimesheetStatus>(answered);
        var latest = new TimesheetLatestVersion(FirstId, 3, status, WeekHash(TwoDays()));

        var plan = TimesheetVersions.Plan(latest, WeekHash(Corrected()));

        plan.ShouldBe(new TimesheetVersionPlan(TimesheetVersionStep.Next, 4, FirstId));
        var supersede = TimesheetMachine.Supersede(new TimesheetVersionState(TwoDays().Week, status, WeekHash(TwoDays()), Utc("2027-01-23T05:59:59.999Z")));
        supersede.Verdict.ShouldBe(TimesheetVerdict.Allowed);
        supersede.Transition!.To.ShouldBe(TimesheetStatus.Superseded);
        supersede.Transition.Response.ShouldBeNull();
    }

    [Fact]
    public void A_version_answered_stays_as_evidence_and_the_new_one_has_its_own_whole_term()
    {
        var week = TwoDays().Week;
        var firstDelivery = At("2027-01-19T00:05", MexicoCity);
        var v1Hash = TimesheetCanonical.Sha256(TimesheetCanonical.Document(TwoDays(), 1, new ChainCut(41, Hash(0x41))), Canonical);
        var v1 = Pending(week, v1Hash, TimesheetDeadline.ResponseDue(firstDelivery, MexicoCity, Defaults.ResponseDays));
        var clock = new FakeClock(At("2027-01-20T10:00", MexicoCity));

        // The worker agrees with version 1 on Wednesday.
        var acknowledged = TimesheetMachine.Acknowledge(v1, TimesheetActors.Employee, v1Hash, clock.GetCurrentInstant());
        acknowledged.Transition!.To.ShouldBe(TimesheetStatus.Acknowledged);
        v1 = v1 with { Status = TimesheetStatus.Acknowledged };

        // On Friday a correction is accepted: version 2 is delivered with its own term, to Wednesday 27.
        clock.Set(At("2027-01-22T12:00", MexicoCity));
        var plan = TimesheetVersions.Plan(new TimesheetLatestVersion(FirstId, 1, v1.Status, WeekHash(TwoDays())), WeekHash(Corrected()));
        plan.Step.ShouldBe(TimesheetVersionStep.Next);
        v1 = v1 with { Status = TimesheetMachine.Supersede(v1).Transition!.To };
        var v2Hash = TimesheetCanonical.Sha256(TimesheetCanonical.Document(Corrected(), plan.Version, new ChainCut(44, Hash(0x44))), Canonical);
        var v2 = Pending(week, v2Hash, TimesheetDeadline.ResponseDue(clock.GetCurrentInstant(), MexicoCity, Defaults.ResponseDays));
        v2.ResponseDue.ShouldBe(At("2027-01-27T23:59:59.999", MexicoCity));
        v2.ResponseDue.ShouldBeGreaterThan(v1.ResponseDue);

        // Version 1 can no longer be answered; version 2 can, after the term of version 1 ended.
        clock.Set(At("2027-01-25T09:00", MexicoCity));
        TimesheetMachine.Acknowledge(v1, TimesheetActors.Employee, v1Hash, clock.GetCurrentInstant()).Verdict.ShouldBe(TimesheetVerdict.ContentMismatch);
        TimesheetMachine.Acknowledge(v2, TimesheetActors.Employee, v1Hash, clock.GetCurrentInstant()).Verdict.ShouldBe(TimesheetVerdict.ContentMismatch);
        TimesheetMachine.Object(v2, TimesheetActors.Employee, v2Hash, [Date("2027-01-11")], clock.GetCurrentInstant()).Verdict
            .ShouldBe(TimesheetVerdict.Allowed);
    }

    [Fact]
    public void A_latest_version_that_is_superseded_or_malformed_is_refused()
    {
        var hash = WeekHash(TwoDays());

        Should.Throw<ArgumentException>(() => TimesheetVersions.Plan(new TimesheetLatestVersion(FirstId, 1, TimesheetStatus.Superseded, hash), hash));
        Should.Throw<ArgumentException>(() => TimesheetVersions.Plan(new TimesheetLatestVersion(FirstId, 0, TimesheetStatus.Pending, hash), hash));
        Should.Throw<ArgumentException>(() => TimesheetVersions.Plan(new TimesheetLatestVersion(FirstId, 1, TimesheetStatus.Pending, new byte[31]), hash));
        Should.Throw<ArgumentException>(() => TimesheetVersions.Plan(null, new byte[33]));
    }

    [Fact]
    public void Each_change_adds_one_to_the_number_and_never_reuses_it()
    {
        var contents = new[] { TwoDays(), Corrected(), TwoDays() };
        TimesheetLatestVersion? latest = null;
        var numbers = new List<int>();
        var id = 0;
        foreach (var content in contents)
        {
            var plan = TimesheetVersions.Plan(latest, WeekHash(content));
            numbers.Add(plan.Version);
            latest = new TimesheetLatestVersion(Guid.Parse($"0193f1a0-0000-7000-8000-0000000000{++id:x2}"), plan.Version, TimesheetStatus.Pending, WeekHash(content));
        }

        // Going back to the first content is still a change from the latest one: version 3, never version 1 again.
        numbers.ShouldBe([1, 2, 3]);
    }
}
