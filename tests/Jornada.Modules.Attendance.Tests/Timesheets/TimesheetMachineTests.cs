using Jornada.Modules.Attendance.Domain.Timesheets;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Timesheets.TimesheetFixtures;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>
/// The life of a version (RN-188, D14, D21, D29): only the worker answers, once, within the term and over the version shown; the term ending is
/// <c>NoResponse</c>, never an acceptance.
/// </summary>
public sealed class TimesheetMachineTests
{
    private static readonly TimesheetWeek January = Week("2027-01-11");

    private static readonly byte[] Shown = Hash(0x5A);

    // Delivered on Tuesday 19 January 2027 at 00:00 in Mexico City: may be answered until Sunday 24 at 23:59:59.999.
    private static readonly Instant Due = TimesheetDeadline.ResponseDue(At("2027-01-19T00:00", MexicoCity), MexicoCity, 5);

    private static readonly TimesheetVersionState Waiting = Pending(January, Shown, Due);

    private static readonly Instant Wednesday = At("2027-01-20T10:00", MexicoCity);

    [Fact]
    public void The_worker_agrees_with_the_version_shown_within_its_term()
    {
        var decision = TimesheetMachine.Acknowledge(Waiting, TimesheetActors.Employee, Shown, Wednesday);

        decision.Verdict.ShouldBe(TimesheetVerdict.Allowed);
        decision.Transition.ShouldBe(
            new TimesheetTransition(TimesheetStatus.Pending, TimesheetAct.Acknowledge, TimesheetActors.Employee, TimesheetStatus.Acknowledged, TimesheetResponse.Acknowledged));
        decision.ObjectedDates.ShouldBeEmpty();
    }

    [Fact]
    public void An_objection_names_each_date_once_and_in_order_however_it_was_sent()
    {
        var sent = new[] { Date("2027-01-15"), Date("2027-01-11"), Date("2027-01-15"), Date("2027-01-12"), Date("2027-01-11") };

        var decision = TimesheetMachine.Object(Waiting, TimesheetActors.Employee, Shown, sent, Wednesday);

        decision.Verdict.ShouldBe(TimesheetVerdict.Allowed);
        decision.Transition!.To.ShouldBe(TimesheetStatus.Objected);
        decision.Transition.Response.ShouldBe(TimesheetResponse.Objected);
        decision.ObjectedDates.ShouldBe([Date("2027-01-11"), Date("2027-01-12"), Date("2027-01-15")]);
    }

    [Fact]
    public void An_objection_without_dates_or_with_a_date_of_another_week_is_refused()
    {
        TimesheetMachine.Object(Waiting, TimesheetActors.Employee, Shown, [], Wednesday).Verdict.ShouldBe(TimesheetVerdict.NoDateObjected);
        TimesheetMachine.Object(Waiting, TimesheetActors.Employee, Shown, [Date("2027-01-17"), Date("2027-01-18")], Wednesday).Verdict
            .ShouldBe(TimesheetVerdict.DateOutsideWeek);
        TimesheetMachine.Object(Waiting, TimesheetActors.Employee, Shown, [Date("2027-01-10")], Wednesday).Verdict.ShouldBe(TimesheetVerdict.DateOutsideWeek);
        TimesheetMachine.Object(Waiting, TimesheetActors.Employee, Shown, [Date("2027-01-17")], Wednesday).Verdict.ShouldBe(TimesheetVerdict.Allowed);
    }

    [Theory]
    [InlineData(nameof(TimesheetActors.None))]
    [InlineData(nameof(TimesheetActors.System))]
    public void Nobody_answers_for_the_worker(string parts)
    {
        var actors = Enum.Parse<TimesheetActors>(parts);
        TimesheetMachine.Acknowledge(Waiting, actors, Shown, Wednesday).Verdict.ShouldBe(TimesheetVerdict.Forbidden);
        TimesheetMachine.Object(Waiting, actors, Shown, [Date("2027-01-11")], Wednesday).Verdict.ShouldBe(TimesheetVerdict.Forbidden);
    }

    [Theory]
    [InlineData(nameof(TimesheetStatus.Acknowledged))]
    [InlineData(nameof(TimesheetStatus.Objected))]
    [InlineData(nameof(TimesheetStatus.NoResponse))]
    public void A_version_is_answered_once(string status)
    {
        var answered = Waiting with { Status = Enum.Parse<TimesheetStatus>(status) };

        TimesheetMachine.Acknowledge(answered, TimesheetActors.Employee, Shown, Wednesday).Verdict.ShouldBe(TimesheetVerdict.InvalidStateTransition);
        TimesheetMachine.Object(answered, TimesheetActors.Employee, Shown, [Date("2027-01-11")], Wednesday).Verdict
            .ShouldBe(TimesheetVerdict.InvalidStateTransition);
    }

    [Fact]
    public void An_answer_over_a_version_superseded_or_another_hash_is_a_content_mismatch()
    {
        var superseded = Waiting with { Status = TimesheetStatus.Superseded };

        TimesheetMachine.Acknowledge(superseded, TimesheetActors.Employee, Shown, Wednesday).Verdict.ShouldBe(TimesheetVerdict.ContentMismatch);
        TimesheetMachine.Acknowledge(Waiting, TimesheetActors.Employee, Hash(0x5B), Wednesday).Verdict.ShouldBe(TimesheetVerdict.ContentMismatch);
        TimesheetMachine.Acknowledge(Waiting, TimesheetActors.Employee, Shown.AsSpan(0, 31), Wednesday).Verdict.ShouldBe(TimesheetVerdict.ContentMismatch);
        TimesheetMachine.Object(Waiting, TimesheetActors.Employee, Hash(0x5B), [Date("2027-01-11")], Wednesday).Verdict
            .ShouldBe(TimesheetVerdict.ContentMismatch);
    }

    [Fact]
    public void The_worker_answers_up_to_the_last_millisecond_of_the_term_and_not_after_even_before_the_job_runs()
    {
        TimesheetMachine.Acknowledge(Waiting, TimesheetActors.Employee, Shown, Due).Verdict.ShouldBe(TimesheetVerdict.Allowed);
        TimesheetMachine.Object(Waiting, TimesheetActors.Employee, Shown, [Date("2027-01-11")], Due).Verdict.ShouldBe(TimesheetVerdict.Allowed);

        var late = Due + Duration.FromMilliseconds(1);
        TimesheetMachine.Acknowledge(Waiting, TimesheetActors.Employee, Shown, late).Verdict.ShouldBe(TimesheetVerdict.InvalidStateTransition);
        TimesheetMachine.Object(Waiting, TimesheetActors.Employee, Shown, [Date("2027-01-11")], late).Verdict.ShouldBe(TimesheetVerdict.InvalidStateTransition);
    }

    [Fact]
    public void The_term_ending_without_an_answer_is_no_response_never_an_acceptance()
    {
        var clock = new FakeClock(At("2027-01-19T00:00", MexicoCity));
        var verdicts = new List<TimesheetVerdict>();
        foreach (var step in new[] { Duration.FromDays(5), Due - clock.GetCurrentInstant() - Duration.FromDays(5), Duration.FromMilliseconds(1) })
        {
            clock.Advance(step);
            verdicts.Add(TimesheetMachine.Expire(Waiting, clock.GetCurrentInstant()).Verdict);
        }

        verdicts.ShouldBe([TimesheetVerdict.NotDue, TimesheetVerdict.NotDue, TimesheetVerdict.Allowed]);
        var expired = TimesheetMachine.Expire(Waiting, clock.GetCurrentInstant());
        expired.Transition!.To.ShouldBe(TimesheetStatus.NoResponse);
        expired.Transition.Response.ShouldBe(TimesheetResponse.NoResponse);
        expired.Transition.Actor.ShouldBe(TimesheetActors.System);
        clock.GetCurrentInstant().InZone(MexicoCity).LocalDateTime.ShouldBe(new LocalDateTime(2027, 1, 25, 0, 0));

        // Long after the term, still no response: the job running late does not turn the silence into an acceptance.
        clock.Advance(Duration.FromDays(30));
        TimesheetMachine.Expire(Waiting, clock.GetCurrentInstant()).Transition!.To.ShouldBe(TimesheetStatus.NoResponse);
    }

    [Theory]
    [InlineData(nameof(TimesheetStatus.Acknowledged))]
    [InlineData(nameof(TimesheetStatus.Objected))]
    [InlineData(nameof(TimesheetStatus.NoResponse))]
    [InlineData(nameof(TimesheetStatus.Superseded))]
    public void Only_a_version_that_waits_expires(string status)
    {
        TimesheetMachine.Expire(Waiting with { Status = Enum.Parse<TimesheetStatus>(status) }, Due + Duration.FromDays(1)).Verdict.ShouldBe(TimesheetVerdict.InvalidStateTransition);
    }

    [Fact]
    public void A_version_superseded_is_not_superseded_again()
    {
        TimesheetMachine.Supersede(Waiting with { Status = TimesheetStatus.Superseded }).Verdict.ShouldBe(TimesheetVerdict.InvalidStateTransition);
    }

    [Fact]
    public void No_row_of_the_machine_leaves_an_acceptance_that_the_worker_did_not_give()
    {
        TimesheetMachine.Transitions.Where(static row => row.To is TimesheetStatus.Acknowledged or TimesheetStatus.Objected)
            .ShouldAllBe(static row => row.Actor == TimesheetActors.Employee && row.From == TimesheetStatus.Pending);
        TimesheetMachine.Transitions.Where(static row => row.Actor == TimesheetActors.System)
            .ShouldAllBe(static row => row.To == TimesheetStatus.NoResponse || row.To == TimesheetStatus.Superseded);
        TimesheetMachine.Transitions.Where(static row => row.Act == TimesheetAct.Expire)
            .ShouldAllBe(static row => row.To == TimesheetStatus.NoResponse && row.Response == TimesheetResponse.NoResponse);
        TimesheetMachine.Transitions.Where(static row => row.Response == TimesheetResponse.Acknowledged)
            .ShouldAllBe(static row => row.Act == TimesheetAct.Acknowledge);
    }

    [Fact]
    public void Every_status_and_instant_around_the_term_keeps_the_silence_away_from_an_acceptance()
    {
        // For each status and each instant around the term, expiring never leaves Acknowledged, and answering for the worker never succeeds.
        var instants = new[] { Due - Duration.FromDays(5), Due - Duration.FromMilliseconds(1), Due, Due + Duration.FromMilliseconds(1), Due + Duration.FromDays(40) };
        foreach (var status in Enum.GetValues<TimesheetStatus>())
        {
            foreach (var now in instants)
            {
                var version = Waiting with { Status = status };
                var expired = TimesheetMachine.Expire(version, now);
                (expired.Transition?.To).ShouldNotBe(TimesheetStatus.Acknowledged);
                (expired.Transition?.Response).ShouldNotBe(TimesheetResponse.Acknowledged);
                TimesheetMachine.Acknowledge(version, TimesheetActors.System, Shown, now).Verdict.ShouldBe(TimesheetVerdict.Forbidden);

                var answer = TimesheetMachine.Acknowledge(version, TimesheetActors.Employee, Shown, now);
                (answer.Verdict == TimesheetVerdict.Allowed).ShouldBe(status == TimesheetStatus.Pending && now <= Due);
            }
        }
    }
}
