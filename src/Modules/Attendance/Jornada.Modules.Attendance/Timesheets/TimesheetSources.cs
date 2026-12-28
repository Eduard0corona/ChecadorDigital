using System.Buffers.Text;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>
/// What the issuing of a weekly summary reads of the other modules, turned into the inputs of the core of part 28a (BLK-F1-028 part 28d-1): without input
/// or output, so the unit tests reach every rule. <see cref="IssueTimesheetHandler"/> does the reads.
/// </summary>
internal static class TimesheetSources
{
    /// <summary>
    /// The last date of <paramref name="week"/> on which the worker is placed (a labour relation and an adscription in force); null without any.
    /// <c>SUPUESTO:</c> its zone and its policies are those of the week (PA-028-2): the last date when the worker is placed on it, the last one on which they
    /// are when they left or moved before it (PA-028-20).
    /// </summary>
    public static LocalDate? LastPlacedDate(TimesheetWeek week, EmployeePlacements placements)
    {
        ArgumentNullException.ThrowIfNull(week);
        ArgumentNullException.ThrowIfNull(placements);
        return week.Dates.Where(date => placements.EmploymentOn(date) is not null && placements.AdscriptionOn(date) is not null)
            .Select(static date => (LocalDate?)date)
            .LastOrDefault();
    }

    /// <summary>The IANA zone of the adscription of the worker on <paramref name="date"/> (RN-002: the zone of reference while no trip moves it).</summary>
    public static DateTimeZone ZoneOn(EmployeePlacements placements, LocalDate date)
    {
        ArgumentNullException.ThrowIfNull(placements);
        var adscription = placements.AdscriptionOn(date) ?? throw new ArgumentException("The worker has no adscription on that date.", nameof(date));
        return JornadaTzdb.Provider.GetZoneOrNull(adscription.TimeZone)
            ?? throw new InvalidOperationException("The zone of a work site is not in the TZDB: Organization validates it when it is saved.");
    }

    /// <summary>
    /// What RN-241 needs of the worker on <paramref name="date"/>, from what Organization answers. <c>SUPUESTO:</c> the contracts of Organization give
    /// neither the SCIAN of the employer nor the position, so an exemption of the instrument by sector or by position does not reach the summary yet
    /// (PA-028-21): the summary is issued, which loses nothing.
    /// </summary>
    public static EmployeeRegistrationProfile Profile(EmployeeId employee, EmployeePlacements placements, LocalDate date)
    {
        ArgumentNullException.ThrowIfNull(placements);
        var employment = placements.EmploymentOn(date) ?? throw new ArgumentException("The worker has no labour relation on that date.", nameof(date));
        return new EmployeeRegistrationProfile(
            employee.Value,
            employment.EmployerId,
            EmployerScianCode: null,
            placements.AdscriptionOn(date)?.WorkSiteId,
            [.. placements.PolicyGroupsOn(date).Select(static group => group.PolicyGroupId)],
            Position: null);
    }

    /// <summary><c>L.week_start_day</c> (RN-006) from its value in the catalogue: the English name of a day (<c>"Monday"</c>).</summary>
    /// <exception cref="InvalidOperationException">The value is not the name of a day of the week.</exception>
    public static IsoDayOfWeek WeekStartDay(LegalParameterValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var name = value.Value.ValueKind == JsonValueKind.String ? value.Value.GetString() : null;
        return Enum.TryParse<IsoDayOfWeek>(name, ignoreCase: false, out var day) && day != IsoDayOfWeek.None && day.ToString() == name
            ? day
            : throw new InvalidOperationException($"The legal parameter {value.Key} is not the name of a day of the week: the catalogue is wrong.");
    }

    /// <summary>
    /// The content of the week (RF-COR-009, RN-169) from its calculated workdays (<c>att.WorkdayRecord</c>) and what TimeTracking keeps of each of its seven
    /// dates (<see cref="ITimeTrackingQueries.GetDayRecordAsync"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The punches of a workday are those its calculation holds (<see cref="WorkdayViews.AllPunchesOf"/>), with their values in force now (RN-162), except the
    /// invalidated ones, which are no longer in force (RN-180). <c>isEstimated</c> is that of the views of the workday (07 §4.7): a time the server did not
    /// observe, or one a correction declared, is never shown as certified (D50). The flags are those of RN-031 and the incidents the codes of the anomalies
    /// and alerts of the calculation.
    /// </para>
    /// <para>
    /// <c>SUPUESTO:</c> a correction belongs to the date of the workday it corrects (<c>WorkdayDate</c>); one of a workday outside the week is not in it,
    /// even if it proposes a date of the week or touches one of its punches (PA-028-22).
    /// </para>
    /// </remarks>
    /// <param name="employee">The worker.</param>
    /// <param name="week">The week.</param>
    /// <param name="rows">The calculated workdays of the worker in the week.</param>
    /// <param name="records">What TimeTracking keeps of each of the seven dates.</param>
    /// <exception cref="ArgumentException">A date of the week has no record of TimeTracking, or the content breaks a rule of <see cref="TimesheetContent"/>.</exception>
    public static TimesheetContent Content(
        EmployeeId employee, TimesheetWeek week, IReadOnlyList<WorkdayRecord> rows, IReadOnlyDictionary<LocalDate, DayRecord> records)
    {
        ArgumentNullException.ThrowIfNull(week);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(records);
        return new TimesheetContent(employee, week, week.Dates.Select(date =>
        {
            var record = records.GetValueOrDefault(date) ?? throw new ArgumentException($"The record of {date} is missing.", nameof(records));
            var punches = record.Punches.ToDictionary(static punch => punch.Punch.PunchId);
            return new TimesheetDay(
                date,
                [.. rows.Where(row => LocalDate.FromDateOnly(row.WorkdayDate) == date).Select(row => Workday(row, punches))],
                [
                    .. record.Corrections.Where(correction => correction.WorkdayDate == date)
                        .DistinctBy(static correction => correction.CorrectionId)
                        .Select(static correction => new TimesheetCorrection(correction.CorrectionId, Enum.Parse<CorrectionStatusCode>(correction.Status))),
                ]);
        }));
    }

    /// <summary>
    /// <c>ChainHeadsJson</c> (06 ENT-Timesheet; resolution of the owner of PA-028-8 and PA-028-14): the head of the chain of the worker as an object
    /// <c>{"seq":…,"entryHash":"…"}</c>, with the hash in base64url as the document writes it, or <c>{}</c> when the worker has no chain yet.
    /// </summary>
    /// <exception cref="ArgumentException">The head has a seq below 1 or a hash that is not 32 bytes.</exception>
    public static string ChainHeadsJson(ChainCut? head)
    {
        if (head is null)
        {
            return "{}";
        }

        if (head.LastSeq < 1 || head.LastEntryHash.Length != 32)
        {
            throw new ArgumentException("The head of a chain has a seq from 1 and a SHA-256 of 32 bytes.", nameof(head));
        }

        return new JsonObject { ["seq"] = head.LastSeq, ["entryHash"] = Base64Url.EncodeToString(head.LastEntryHash.Span) }.ToJsonString();
    }

    /// <summary>The gzip of <paramref name="bytes"/>, which SQL Server's <c>DECOMPRESS</c> undoes (<c>CK_Timesheet_ContentJson</c>).</summary>
    public static byte[] Compress(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(bytes);
        }

        return output.ToArray();
    }

    /// <summary>The bytes of a <c>ContentJson</c> (the gzip of <c>COMPRESS</c> or of <see cref="Compress"/>).</summary>
    public static byte[] Decompress(byte[] stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(new MemoryStream(stored, writable: false), CompressionMode.Decompress))
        {
            gzip.CopyTo(output);
        }

        return output.ToArray();
    }

    /// <remarks>
    /// <c>SUPUESTO</c> (part 16b of the alignment of BLK-F1-016; review of PR #568): form 1 of the summary (<see cref="TimesheetCanonical.FormVersion"/>)
    /// keeps the flags it was issued with; the cause <c>UnclassifiedBreakPending</c>, with the real minutes, the closed intervals and the candidate windows,
    /// goes to a form 2 that is not built yet. A workday with a break without its type still says <c>Provisional</c>, a value form 1 already had.
    /// </remarks>
    private static TimesheetWorkday Workday(WorkdayRecord row, Dictionary<Guid, PunchOfDay> punches)
    {
        using var segments = JsonDocument.Parse(row.SegmentsJson);
        var incidents = segments.RootElement.GetProperty("anomalies").EnumerateArray()
            .Concat(segments.RootElement.GetProperty("alerts").EnumerateArray())
            .Select(static incident => incident.GetProperty("code").GetString()!)
            .ToList();
        return new TimesheetWorkday(
            row.Ordinal,
            row.DayKind,
            row.IsHoliday,
            [
                .. WorkdayViews.AllPunchesOf(row)
                    .Select(id => punches.GetValueOrDefault(id))
                    .OfType<PunchOfDay>()
                    .Where(static punch => punch.Punch.Status != PunchStatusCode.Invalidated)
                    .Select(static punch => new TimesheetPunch(
                        punch.Punch.PunchId,
                        punch.Punch.Type.ToString(),
                        punch.Punch.At,
                        punch.Punch.Status.ToString(),
                        WorkdayViews.IsEstimated(WorkdayViews.EvidenceOf(punch.Evidence, punch.Punch.At))))
                    .OrderBy(static punch => punch.OccurredAt)
                    .ThenBy(static punch => punch.PunchId),
            ],
            row.ScheduledMinutes,
            row.EffectiveMinutes,
            row.ProvisionalMinutes,
            row.DisputedMinutes,
            WorkdayViews.Flags(WorkdayRecords.StatusOf(row) & ~WorkdayStates.UnclassifiedBreakPending),
            incidents);
    }
}
