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
/// <item>An open row whose missing punch no longer stands is <c>ResolvedByPunch</c> when the punch it is about is still in a workday of the date that is no
/// longer open: a punch filled it (a late one that synced, or one of a correction). Otherwise the row is deleted: its punch left the date (another date
/// took it, or it no longer counts) or its workday is open again, so nothing is missing and nothing was resolved.</item>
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
    /// Opens, resolves, deletes or opens again the rows of <paramref name="stored"/> (those of the date) as the anomalies of the workdays say, adds the rows
    /// that are new to <paramref name="context"/> and the events to <paramref name="outbox"/>. Returns whether something changed; it does not save.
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

        foreach (var row in byId.Values.Where(static row => row.Status == AttendanceVocabulary.Open))
        {
            if (Filled(date, row))
            {
                row.Status = AttendanceVocabulary.ResolvedByPunch;
                row.UpdatedAtUtc = at;
            }
            else
            {
                context.MissingPunches.Remove(row);
            }

            changed = true;
        }

        return changed;
    }

    /// <summary>The missing punches that stand in the workdays of the date, with their identifiers, in the order of the workdays and of their anomalies.</summary>
    public static IReadOnlyList<(Guid Id, PunchTypeCode Missing)> Standing(MissingPunchesOfDate date)
    {
        ArgumentNullException.ThrowIfNull(date);
        return [.. date.Workdays
            .SelectMany(static workday => workday.Anomalies.OfType<MissingPunch>())
            .Select(missing => (date.IdOf(missing.Missing, missing.RelatedPunchId), missing.Missing))];
    }

    /// <summary>
    /// Whether a punch filled the missing punch of the row: it no longer stands, and the punch it is about is still in a workday of the date that is not
    /// open (the row does not keep its punch; the identifier names it: that of the row with one of the punches of such a workday).
    /// </summary>
    public static bool Filled(MissingPunchesOfDate date, MissingPunchRecord row)
    {
        ArgumentNullException.ThrowIfNull(date);
        ArgumentNullException.ThrowIfNull(row);
        var type = Enum.Parse<PunchTypeCode>(row.MissingType);
        return Standing(date).All(standing => standing.Id != row.Id) && date.Workdays
            .Where(static workday => !workday.Flags.HasFlag(WorkdayFlags.Open))
            .SelectMany(static workday => workday.Punches)
            .Any(punch => date.IdOf(type, punch.PunchId) == row.Id);
    }
}
