using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Timesheets.TimesheetFixtures;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>The counts of conformity of 04 MET-046 (the percentage of RF-REP-010 and the progress of 07 <c>GET /timesheets</c>), by the latest version.</summary>
public sealed class TimesheetConformityTests
{
    private static readonly Instant Now = Utc("2027-02-15T12:00:00Z");

    private static readonly Instant Past = Now - Duration.FromDays(3);

    private static readonly Instant Future = Now + Duration.FromDays(3);

    private static EmployeeId Employee(int n) => EmployeeId.From(Guid.Parse($"0193f1a0-0000-7000-8000-{n:x12}"));

    private static TimesheetWeekState State(
        int employee, TimesheetStatus status, Instant due, bool anyAcknowledged = false, int objectedDates = 0, string week = "2027-02-01") =>
        new(Employee(employee), Date(week), status, due, anyAcknowledged || status == TimesheetStatus.Acknowledged, objectedDates);

    [Fact]
    public void The_example_of_the_metric_gives_its_counts()
    {
        // 04 MET-046: 4 weeks × 85 workers = 340: 290 acknowledged, 12 objected, 38 without an answer.
        var weeks = new List<TimesheetWeekState>();
        var n = 0;
        foreach (var week in new[] { "2027-01-11", "2027-01-18", "2027-01-25", "2027-02-01" })
        {
            for (var worker = 1; worker <= 85; worker++, n++)
            {
                var status = n < 290 ? TimesheetStatus.Acknowledged : n < 302 ? TimesheetStatus.Objected : TimesheetStatus.NoResponse;
                weeks.Add(State(worker, status, Past, objectedDates: status == TimesheetStatus.Objected ? 2 : 0, week: week));
            }
        }

        var counts = TimesheetConformity.Of(weeks, Now);

        counts.ShouldBe(new TimesheetConformityCounts(Issued: 340, Pending: 0, Acknowledged: 290, Objected: 12, NoResponse: 38, AcknowledgedAnyVersion: 290, ObjectedDates: 24));
        counts.Closed.ShouldBe(340);
        Math.Round(100m * counts.Acknowledged / counts.Closed, 1).ShouldBe(85.3m);
        Math.Round(100m * counts.Objected / counts.Closed, 1).ShouldBe(3.5m);
        Math.Round(100m * counts.NoResponse / counts.Closed, 1).ShouldBe(11.2m);
    }

    [Fact]
    public void A_version_still_pending_after_its_term_counts_as_without_an_answer_never_as_acknowledged()
    {
        var weeks = new[]
        {
            State(1, TimesheetStatus.Pending, Future),
            State(2, TimesheetStatus.Pending, Now),
            State(3, TimesheetStatus.Pending, Now - Duration.FromMilliseconds(1)),
            State(4, TimesheetStatus.Pending, Past),
        };

        var counts = TimesheetConformity.Of(weeks, Now);

        counts.ShouldBe(new TimesheetConformityCounts(Issued: 4, Pending: 2, Acknowledged: 0, Objected: 0, NoResponse: 2, AcknowledgedAnyVersion: 0, ObjectedDates: 0));
        counts.Closed.ShouldBe(2);
    }

    [Fact]
    public void The_count_follows_the_latest_version_and_keeps_an_earlier_acknowledgement_apart()
    {
        // Worker 1 acknowledged version 1 and version 2 expired; worker 2 acknowledged version 1 and version 2 waits; worker 3 objected to version 2.
        var weeks = new[]
        {
            State(1, TimesheetStatus.NoResponse, Past, anyAcknowledged: true),
            State(2, TimesheetStatus.Pending, Future, anyAcknowledged: true),
            State(3, TimesheetStatus.Objected, Past, anyAcknowledged: true, objectedDates: 3),
            State(1, TimesheetStatus.Acknowledged, Past, week: "2027-02-08"),
        };

        var counts = TimesheetConformity.Of(weeks, Now);

        counts.ShouldBe(new TimesheetConformityCounts(Issued: 4, Pending: 1, Acknowledged: 1, Objected: 1, NoResponse: 1, AcknowledgedAnyVersion: 4, ObjectedDates: 3));
        counts.Closed.ShouldBe(3);
    }

    [Fact]
    public void No_week_gives_empty_counts()
    {
        TimesheetConformity.Of([], Now).ShouldBe(new TimesheetConformityCounts(0, 0, 0, 0, 0, 0, 0));
    }

    [Fact]
    public void A_set_that_is_not_one_latest_version_per_worker_and_week_is_refused()
    {
        var invalid = new[]
        {
            new[] { State(1, TimesheetStatus.Acknowledged, Past), State(1, TimesheetStatus.Pending, Future) },
            new[] { State(1, TimesheetStatus.Superseded, Past) },
            new[] { State(1, (TimesheetStatus)42, Past) },
            new[] { State(1, TimesheetStatus.Objected, Past, objectedDates: -1) },
            new[] { State(1, TimesheetStatus.Acknowledged, Past, objectedDates: 1) },
            new[] { State(1, TimesheetStatus.Pending, Future, objectedDates: 2) },
        };

        foreach (var weeks in invalid)
        {
            Should.Throw<ArgumentException>(() => TimesheetConformity.Of(weeks, Now));
        }
    }
}
