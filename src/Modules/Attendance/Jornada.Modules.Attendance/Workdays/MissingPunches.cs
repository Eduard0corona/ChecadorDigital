using Jornada.Application;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>The workdays the engine calculated for a date of a worker of a tenant: what the missing punches of that date are reconciled with.</summary>
/// <param name="Tenant">The tenant (part of the identifier of each row, <see cref="MissingPunchIds"/>).</param>
/// <param name="Employee">The worker.</param>
/// <param name="Date">The date.</param>
/// <param name="Workdays">The workdays of the date, in order; none when the worker is not placed on it.</param>
internal sealed record MissingPunchesOfDate(TenantId Tenant, EmployeeId Employee, LocalDate Date, IReadOnlyList<WorkdayResult> Workdays)
{
    /// <summary>The identifier of the missing punch of type <paramref name="missing"/> about the punch <paramref name="relatedPunchId"/> on this date.</summary>
    public Guid IdOf(PunchTypeCode missing, Guid relatedPunchId) => MissingPunchIds.Of(Tenant, Employee, Date, missing, relatedPunchId);
}

/// <summary>
/// Brings <c>att.MissingPunch</c> of a date in line with the anomalies of its workdays (RN-025, RF-MAR-010; BLK-F1-017 part 17d-1). The engine already
/// leaves out the missing exit (and end of break) of a workday that is still open and every missing punch of an exempt one, so each
/// <see cref="MissingPunch"/> of its workdays stands:
/// <list type="bullet">
/// <item>One without its row opens it (<c>Open</c>, detected now) and publishes <see cref="MissingPunchDetectedV1"/>.</item>
/// <item>One whose row was resolved opens it again, as detected now and not escalated, and publishes the event again: the punch that had filled it no
/// longer counts.</item>
/// <item>An open row whose missing punch no longer stands is <c>ResolvedByPunch</c> only when a punch filled it (<see cref="Filled"/>): its entry now has
/// its exit, its break its end, or its exit its entry (a late punch that synced, or one of a correction).</item>
/// <item>Otherwise, when an earlier punch that synced late took the place of its punch (RN-022 leaves that one out of sequence) and the workday lacks the
/// same punch about the new one, the row moves to it (<see cref="MovedTo"/>): the new row keeps when it was detected and escalated, and the event does not
/// go out again, because it is the same missing punch.</item>
/// <item>Any other open row is deleted: its punch left the date (another date took it, or it no longer counts), its workday is open again, or the date
/// became exempt (RN-241), so nothing is missing and nothing was resolved.</item>
/// <item>A resolved row whose missing punch does not stand stays as it is.</item>
/// </list>
/// The system never creates the punch that is missing (P-2): it only records that it is.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> until the corrections of BLK-F1-019 exist, every resolution is <c>ResolvedByPunch</c>; that block tells a punch of a correction (channel
/// <c>Correction</c>) apart and leaves <c>ResolvedByCorrection</c>, and it also decides what an invalidation that empties a missing punch leaves (today the row
/// is deleted).
/// </remarks>
internal static class MissingPunches
{
    /// <summary>
    /// Opens, resolves, moves, deletes or opens again the rows of <paramref name="stored"/> (those of the date) as the anomalies of the workdays say, adds
    /// the rows that are new to <paramref name="context"/> and the events to <paramref name="outbox"/>. Returns whether something changed; it does not save.
    /// </summary>
    public static bool Reconcile(AttendanceDbContext context, IOutbox outbox, MissingPunchesOfDate date, IReadOnlyList<MissingPunchRecord> stored, Instant now)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(date);
        ArgumentNullException.ThrowIfNull(stored);
        var at = WorkdayRecords.Utc(now);
        var standing = Standing(date);
        var byId = stored.ToDictionary(static row => row.Id);
        var changed = false;

        // First the open rows that no longer stand: resolved, moved to the missing punch of the punch that took the place of theirs, or deleted.
        var moved = new Dictionary<Guid, MissingPunchRecord>();
        foreach (var row in byId.Values.Where(row => row.Status == AttendanceVocabulary.Open && standing.All(missing => missing.Id != row.Id)).ToList())
        {
            if (Filled(date, row))
            {
                row.Status = AttendanceVocabulary.ResolvedByPunch;
                row.UpdatedAtUtc = at;
            }
            else
            {
                // The new row is added below, with the detection of this one; a target that already has its row keeps it.
                if (MovedTo(date, row) is { } target && !byId.ContainsKey(target))
                {
                    moved.TryAdd(target, row);
                }

                context.MissingPunches.Remove(row);
            }

            byId.Remove(row.Id);
            changed = true;
        }

        foreach (var (id, missing) in standing)
        {
            if (byId.Remove(id, out var row))
            {
                if (row.Status == AttendanceVocabulary.Open)
                {
                    continue;
                }

                row.Status = AttendanceVocabulary.Open;
                row.DetectedAtUtc = at;
                row.EscalatedAtUtc = null;
                row.UpdatedAtUtc = at;
            }
            else if (moved.Remove(id, out var previous))
            {
                context.MissingPunches.Add(new MissingPunchRecord
                {
                    Id = id,
                    EmployeeId = date.Employee,
                    WorkdayDate = date.Date.ToDateOnly(),
                    MissingType = missing.ToString(),
                    DetectedAtUtc = previous.DetectedAtUtc,
                    EscalatedAtUtc = previous.EscalatedAtUtc,
                    Status = AttendanceVocabulary.Open,
                    UpdatedAtUtc = at,
                });
                changed = true;
                continue;
            }
            else
            {
                context.MissingPunches.Add(new MissingPunchRecord
                {
                    Id = id,
                    EmployeeId = date.Employee,
                    WorkdayDate = date.Date.ToDateOnly(),
                    MissingType = missing.ToString(),
                    DetectedAtUtc = at,
                    Status = AttendanceVocabulary.Open,
                });
            }

            outbox.Add(new MissingPunchDetectedV1(date.Employee, date.Date, id, (MissingPunchKind)(int)missing));
            changed = true;
        }

        return changed;
    }

    /// <summary>The missing punches that stand in the workdays of the date, with their identifiers, in the order of the workdays and of their anomalies.</summary>
    public static IReadOnlyList<(Guid Id, PunchTypeCode Missing)> Standing(MissingPunchesOfDate date)
    {
        ArgumentNullException.ThrowIfNull(date);
        return [.. date.Workdays.SelectMany(workday => StandingIn(date, workday)).Select(static missing => (missing.Id, missing.Missing))];
    }

    /// <summary>
    /// Whether a punch filled the missing punch of the row: it no longer stands, and the punch it is about now has what it lacked in a workday of the date.
    /// An entry (<c>ClockOut</c> missing) starts a segment that has its exit, a start of break (<c>BreakEnd</c> missing) starts a break that has its end
    /// (its <c>BreakEnd</c>, or the <c>ClockOut</c> that closed it, RN-022 <c>ClosedByClockOut</c>), and an exit (<c>ClockIn</c> missing) ends a segment.
    /// The row does not keep its punch: the identifier names it (that of the row with the punch).
    /// </summary>
    public static bool Filled(MissingPunchesOfDate date, MissingPunchRecord row)
    {
        ArgumentNullException.ThrowIfNull(date);
        ArgumentNullException.ThrowIfNull(row);
        var type = Enum.Parse<PunchTypeCode>(row.MissingType);
        if (Standing(date).Any(standing => standing.Id == row.Id))
        {
            return false;
        }

        var segments = date.Workdays.SelectMany(static workday => workday.Segments).ToList();
        return type switch
        {
            PunchTypeCode.ClockOut => segments.Any(segment => segment.End is not null && date.IdOf(type, segment.Start.PunchId) == row.Id),
            PunchTypeCode.BreakEnd => segments.SelectMany(static segment => segment.Breaks)
                .Any(taken => taken.End is not null && date.IdOf(type, taken.Start.PunchId) == row.Id),
            PunchTypeCode.ClockIn => segments.Any(segment => segment.End is { } end && date.IdOf(type, end.PunchId) == row.Id),
            _ => false,
        };
    }

    /// <summary>
    /// The identifier of the missing punch the row moves to, when an earlier punch that synced late took the place of its punch (RN-022): its punch is still
    /// in a workday of the date, and that workday lacks the same type of punch about another punch. Null otherwise.
    /// </summary>
    public static Guid? MovedTo(MissingPunchesOfDate date, MissingPunchRecord row)
    {
        ArgumentNullException.ThrowIfNull(date);
        ArgumentNullException.ThrowIfNull(row);
        var type = Enum.Parse<PunchTypeCode>(row.MissingType);
        var workday = date.Workdays.FirstOrDefault(workday => workday.Punches.Any(punch => date.IdOf(type, punch.PunchId) == row.Id));
        return workday is null
            ? null
            : StandingIn(date, workday).Where(missing => missing.Missing == type && missing.Id != row.Id).Select(static missing => (Guid?)missing.Id).FirstOrDefault();
    }

    private static IEnumerable<(Guid Id, PunchTypeCode Missing)> StandingIn(MissingPunchesOfDate date, WorkdayResult workday) =>
        workday.Anomalies.OfType<MissingPunch>().Select(missing => (date.IdOf(missing.Missing, missing.RelatedPunchId), missing.Missing));
}
