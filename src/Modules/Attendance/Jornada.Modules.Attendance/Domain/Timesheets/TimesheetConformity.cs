using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Timesheets;

/// <summary>What the progress reads of the summary of a week of a worker: its latest version and whether any version was acknowledged.</summary>
/// <param name="Employee">The worker.</param>
/// <param name="WeekStart">The week.</param>
/// <param name="LatestStatus">The status of its latest version: never <c>Superseded</c>.</param>
/// <param name="LatestResponseDue">The last instant to answer its latest version.</param>
/// <param name="AnyVersionAcknowledged">Whether some version of the week, the latest or an earlier one, was acknowledged (04 MET-046 <c>%ConfirmadoAlguna</c>).</param>
/// <param name="LatestObjectedDates">How many dates the objection of its latest version names; 0 unless it is <c>Objected</c>.</param>
internal sealed record TimesheetWeekState(
    EmployeeId Employee,
    LocalDate WeekStart,
    TimesheetStatus LatestStatus,
    Instant LatestResponseDue,
    bool AnyVersionAcknowledged,
    int LatestObjectedDates);

/// <summary>
/// The progress of conformity of a set of weekly summaries (07 <c>GET /timesheets</c>; 04 MET-046, the percentage of RF-REP-010): how many weeks are
/// acknowledged, objected and without an answer, by the status of their latest version.
/// </summary>
/// <param name="Issued">The weeks with a summary (those disabled, exempt or without a labour relation have none and are not counted: n/a).</param>
/// <param name="Pending">The weeks whose latest version still waits within its term.</param>
/// <param name="Acknowledged">The weeks whose latest version was acknowledged.</param>
/// <param name="Objected">The weeks whose latest version was objected.</param>
/// <param name="NoResponse">The weeks whose latest version had no answer within its term, written by the job or not yet.</param>
/// <param name="AcknowledgedAnyVersion">The weeks with some version acknowledged (<c>%ConfirmadoAlguna</c>).</param>
/// <param name="ObjectedDates">The dates objected in the latest versions objected (<c>DíasObjetados</c>).</param>
internal sealed record TimesheetConformityCounts(
    int Issued,
    int Pending,
    int Acknowledged,
    int Objected,
    int NoResponse,
    int AcknowledgedAnyVersion,
    int ObjectedDates)
{
    /// <summary>The denominator <c>G</c> of MET-046: the weeks answered or whose term ended.</summary>
    public int Closed => Acknowledged + Objected + NoResponse;
}

/// <summary>
/// The counts of 04 MET-046 over the summaries of some weeks, pure: <c>G = |{(e,w) : AckStatus ≠ NotApplicable ∧ plazo vencido o respondido}|</c>, by the
/// status of the latest version ("cuenta el estado de la última versión"). The percentages of the report divide these counts; this never rounds.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> a latest version still <c>Pending</c> after its term is counted as without an answer, never as acknowledged nor as pending, even while
/// <c>TimesheetDeadlineJob</c> has not written its <c>NoResponse</c> (D14): the count depends on the term, not on when the job ran. <c>DíasObjetados</c> adds
/// the dates of the latest versions objected only; a week whose objected version was superseded counts its new version.
/// </remarks>
internal static class TimesheetConformity
{
    /// <summary>The counts of <paramref name="weeks"/> at <paramref name="now"/>.</summary>
    /// <param name="weeks">One state per worker and week.</param>
    /// <param name="now">The instant of the count.</param>
    /// <exception cref="ArgumentException">
    /// A worker and week is twice, a latest version is superseded, or a count of objected dates is negative or given to a version not objected.
    /// </exception>
    public static TimesheetConformityCounts Of(IEnumerable<TimesheetWeekState> weeks, Instant now)
    {
        ArgumentNullException.ThrowIfNull(weeks);
        var seen = new HashSet<(EmployeeId, LocalDate)>();
        var (issued, pending, acknowledged, objected, noResponse, anyAcknowledged, objectedDates) = (0, 0, 0, 0, 0, 0, 0);
        foreach (var week in weeks)
        {
            ArgumentNullException.ThrowIfNull(week);
            if (!seen.Add((week.Employee, week.WeekStart)))
            {
                throw new ArgumentException("One state per worker and week.", nameof(weeks));
            }

            if (week.LatestStatus == TimesheetStatus.Superseded || !Enum.IsDefined(week.LatestStatus))
            {
                throw new ArgumentException("The latest version of a week is never superseded.", nameof(weeks));
            }

            if (week.LatestObjectedDates < 0 || (week.LatestObjectedDates > 0 && week.LatestStatus != TimesheetStatus.Objected))
            {
                throw new ArgumentException("Only a version objected names objected dates.", nameof(weeks));
            }

            issued++;
            anyAcknowledged += week.AnyVersionAcknowledged ? 1 : 0;
            switch (week.LatestStatus)
            {
                case TimesheetStatus.Acknowledged:
                    acknowledged++;
                    break;
                case TimesheetStatus.Objected:
                    objected++;
                    objectedDates += week.LatestObjectedDates;
                    break;
                case TimesheetStatus.NoResponse:
                    noResponse++;
                    break;
                default:
                    if (TimesheetDeadline.IsOpen(week.LatestResponseDue, now))
                    {
                        pending++;
                    }
                    else
                    {
                        noResponse++;
                    }

                    break;
            }
        }

        return new TimesheetConformityCounts(issued, pending, acknowledged, objected, noResponse, anyAcknowledged, objectedDates);
    }
}
