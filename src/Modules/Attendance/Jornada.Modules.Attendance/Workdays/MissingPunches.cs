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
/// <item>One without its row opens it (<c>Open</c>, detected now, a new occurrence) and publishes <see cref="MissingPunchDetectedV1"/>. That is also the
/// row that was deleted because it no longer stood and that a later fact brings back with the same <c>Id</c>: another occurrence.</item>
/// <item>One whose row was resolved opens it again, as detected now, not escalated and a new occurrence, and publishes the event again: the punch that had
/// filled it no longer counts.</item>
/// <item>An open row whose missing punch no longer stands is resolved only when a punch filled it (<see cref="FilledBy"/>): its entry now has its exit,
/// its break its end, or its exit its entry. RN-025 names the two ways: a late punch that synced leaves it <c>ResolvedByPunch</c>, and a punch that a
/// correction added or whose value in force a correction gave (its flag <c>Corrected</c>, RN-162) leaves it <c>ResolvedByCorrection</c>.</item>
/// <item>Otherwise, when an earlier punch that synced late took the place of its punch (RN-022 leaves that one out of sequence) and the workday lacks the
/// same punch about the new one, the row moves to it (<see cref="MovedTo"/>): the new row keeps its occurrence and when it was detected and escalated, and
/// the event does not go out again, because it is the same missing punch.</item>
/// <item>Any other open row is deleted: its punch left the date (another date took it, or it no longer counts), its workday is open again, or the date
/// became exempt (RN-241), so nothing is missing and nothing was resolved.</item>
/// <item>A resolved row whose missing punch does not stand stays as it is.</item>
/// </list>
/// The system never creates the punch that is missing (P-2): it only records that it is.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-019 part 19j): a correction that empties a missing punch without filling it (it invalidates the punch the missing one was about, the
/// entry that lacked its exit or the exit that lacked its entry, or takes it to another date) leaves no resolution: the row is deleted like any other whose
/// punch left the date, because RN-025 resolves a missing punch only by an accepted <c>AddPunch</c> or a late punch, and the punch it was about no longer
/// counts (RN-020). The detection stays in the outbox (<see cref="MissingPunchDetectedV1"/>) and the correction in the chain of the worker.
/// <para>The occurrence (06 ENT-MissingPunch, RN-025, D59; BLK-F1-017 part 17d-3a) is the key of the escalation notice: one notice per occurrence. A
/// recalculation with the same facts, a retry or a move is not a new occurrence; a row that opens again, or that comes back with the same <c>Id</c> after it
/// was deleted, is. A new occurrence is a UUIDv7 of the instant of the recalculation (<see cref="NewOccurrence"/>, as the rest of the identifiers of the
/// repository), never the <c>Id</c>: the backfill of the migrator gave <c>OccurrenceId = Id</c> to the rows written before the column, so a row that comes
/// back with that <c>Id</c> would take the occurrence of its first life. A UUIDv7 never equals a UUIDv5 (<see cref="MissingPunchIds"/>): the version
/// differs. A row the code of the previous version moved has no occurrence yet; the row that replaces it takes the one the backfill would give it, its
/// <c>Id</c>, so the order of the backfill and the move does not matter.</para>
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
            if (FilledBy(date, row) is { } punch)
            {
                row.Status = punch.Corrected ? AttendanceVocabulary.ResolvedByCorrection : AttendanceVocabulary.ResolvedByPunch;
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

                // Opens again: another occurrence, with its own detection and its own deadline (RN-025).
                row.Status = AttendanceVocabulary.Open;
                row.OccurrenceId = NewOccurrence(now);
                row.DetectedAtUtc = at;
                row.EscalatedAtUtc = null;
                row.UpdatedAtUtc = at;
            }
            else if (moved.Remove(id, out var previous))
            {
                // The same occurrence on another punch: it keeps its key, its detection and its escalation. A row without an occurrence (the code of the
                // previous version wrote it) gets the one the backfill would give it.
                context.MissingPunches.Add(new MissingPunchRecord
                {
                    Id = id,
                    EmployeeId = date.Employee,
                    WorkdayDate = date.Date.ToDateOnly(),
                    MissingType = missing.ToString(),
                    OccurrenceId = previous.OccurrenceId ?? previous.Id,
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
                // New, or back with the same Id after it was deleted: a new occurrence either way.
                context.MissingPunches.Add(new MissingPunchRecord
                {
                    Id = id,
                    EmployeeId = date.Employee,
                    WorkdayDate = date.Date.ToDateOnly(),
                    MissingType = missing.ToString(),
                    OccurrenceId = NewOccurrence(now),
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
    /// The punch that filled the missing punch of the row, or null: it no longer stands, and the punch it is about now has what it lacked in a workday of
    /// the date. An entry (<c>ClockOut</c> missing) starts a segment that has its exit, a start of break (<c>BreakEnd</c> missing) starts a break that has
    /// its end (its <c>BreakEnd</c>, or the <c>ClockOut</c> that closed it, RN-022 <c>ClosedByClockOut</c>), and an exit (<c>ClockIn</c> missing) ends a
    /// segment that has its entry; the punch returned is that exit, that end or that entry. The row does not keep its punch: the identifier names it (that
    /// of the row with the punch).
    /// </summary>
    public static WorkdayPunch? FilledBy(MissingPunchesOfDate date, MissingPunchRecord row)
    {
        ArgumentNullException.ThrowIfNull(date);
        ArgumentNullException.ThrowIfNull(row);
        var type = Enum.Parse<PunchTypeCode>(row.MissingType);
        if (Standing(date).Any(standing => standing.Id == row.Id))
        {
            return null;
        }

        var segments = date.Workdays.SelectMany(static workday => workday.Segments).ToList();
        return type switch
        {
            PunchTypeCode.ClockOut => segments.Where(segment => date.IdOf(type, segment.Start.PunchId) == row.Id)
                .Select(static segment => segment.End).FirstOrDefault(static end => end is not null),
            PunchTypeCode.BreakEnd => segments.SelectMany(static segment => segment.Breaks).Where(taken => date.IdOf(type, taken.Start.PunchId) == row.Id)
                .Select(static taken => taken.End).FirstOrDefault(static end => end is not null),
            PunchTypeCode.ClockIn => segments.Where(segment => segment.End is { } end && date.IdOf(type, end.PunchId) == row.Id)
                .Select(static segment => segment.Start).FirstOrDefault(),
            _ => null,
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

    /// <summary>
    /// A new occurrence: a UUIDv7 of <paramref name="now"/> (RFC 9562 §5.7), as the other identifiers of the repository (<c>Guid.CreateVersion7</c> of the
    /// clock). Its random bits tell apart two occurrences of the same instant, and its version never matches the UUIDv5 of an <c>Id</c>.
    /// </summary>
    internal static Guid NewOccurrence(Instant now) => Guid.CreateVersion7(now.ToDateTimeOffset());

    private static IEnumerable<(Guid Id, PunchTypeCode Missing)> StandingIn(MissingPunchesOfDate date, WorkdayResult workday) =>
        workday.Anomalies.OfType<MissingPunch>().Select(missing => (date.IdOf(missing.Missing, missing.RelatedPunchId), missing.Missing));
}
