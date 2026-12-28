using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The row of <c>att.WorkdayRecord</c> of a workday the engine calculated (06 ENT-WorkdayRecord, BLK-F1-017 part 17c-1): pure, without I/O or clock. The
/// columns of the blocks to come (lateness, permissions, absences, overtime, emergency, period and its close) are not written: they keep their value,
/// zero, false or null until those blocks write them. The version of the agreement it is tied to is written since BLK-F1-020 part 20h, and the flags of
/// Sunday, rest day and holiday of RN-049 since BLK-F2-003 part 3j.
/// </summary>
internal static class WorkdayRecords
{
    /// <summary>
    /// The version of the calculation (06 <c>CalculationVersion</c>): it grows when the engine changes what it calculates from the same inputs, so a row of
    /// an older version can be told apart and recalculated. 2 since BLK-F1-020 part 20h: a row of version 1 carries <c>NoAgreement</c> whatever the worker
    /// accepted, and no <c>AgreementVersionId</c>. 3 since BLK-F2-003 part 3j: a row of an older version has <c>IsSundayWork</c> false and
    /// <c>RestDayWorkMinutes</c> and <c>HolidayWorkMinutes</c> zero, whatever the day (RN-049). 4 since the part 16a of the alignment of BLK-F1-016 with
    /// RN-026 "Pausa sin clasificar" (owner decision of 28-Dec-2026, docs PR #563): a row of an older version took a break without its type as the break of
    /// the schedule it overlapped (credited, deducted, with its <c>BreakOverrun</c>), deducted it when it overlapped none, and has neither
    /// <c>unclassifiedBreaks</c> nor <c>pendingBreaks</c> in <c>SegmentsJson</c>. <c>SUPUESTO:</c> no sweep recalculates the rows of an older version
    /// (there are no productive data yet, and the owner forbids recalculating the history in bulk without authorization): each one is fixed by the next
    /// recalculation of its date (<c>SUPUESTO</c> 104 of BLK-F2-003); nothing compares this version to queue one. 5 since part 16b of that alignment:
    /// a row of an older version has no <c>UnclassifiedBreakMinutes</c> and no <c>UnclassifiedBreakPending</c> (<see cref="UnclassifiedBreaksSince"/>).
    /// </summary>
    public const int CalculationVersion = 5;

    /// <summary>
    /// The first <see cref="CalculationVersion"/> that writes <c>UnclassifiedBreakMinutes</c> and <c>IsUnclassifiedBreakPending</c> (RN-026 "Pausa sin
    /// clasificar"; part 16b of the alignment of BLK-F1-016): in a row of an older one those minutes are unknown and it never carries
    /// <c>UnclassifiedBreakPending</c>, whatever the columns keep. The code of a previous version (part 16a included, version 4) rewrites a row without
    /// touching them (expand, or after a rollback), and writes its own version: that is how a stale value is told apart.
    /// </summary>
    public const int UnclassifiedBreaksSince = 5;

    /// <summary>The length of <c>RuleSetVersion</c> (06: <c>vc(32)</c>): the first 128 bits of the SHA-256 of <c>PolicyVersionsJson</c>, in hexadecimal.</summary>
    public const int RuleSetVersionLength = 32;

    private static readonly InstantPattern InstantFormat = InstantPattern.ExtendedIso;

    private static readonly LocalDatePattern DateFormat = LocalDatePattern.Iso;

    private static readonly JsonWriterOptions WriterOptions = new() { Indented = false };

    /// <summary>A new row for <paramref name="workday"/> of <paramref name="employee"/>, with its key and its values (see <see cref="Fill"/>).</summary>
    public static WorkdayRecord New(EmployeeId employee, WorkdayResult workday, WorkdayPlacement placement, WorkdayRuleSetSources sources)
    {
        ArgumentNullException.ThrowIfNull(workday);
        var record = new WorkdayRecord { EmployeeId = employee, WorkdayDate = workday.WorkdayDate.ToDateOnly(), Ordinal = workday.Ordinal };
        Fill(record, workday, placement, sources);
        return record;
    }

    /// <summary>
    /// Writes into <paramref name="record"/> the values of <paramref name="workday"/>, of the structure of the worker and of the values the calculation
    /// used. It never touches the key, the revision, the reason, the instant of the calculation, the row version or the columns of the blocks to come, so a
    /// row whose values did not change stays unchanged for EF Core: the recalculation compares that way (RN-223, idempotent).
    /// </summary>
    public static void Fill(WorkdayRecord record, WorkdayResult workday, WorkdayPlacement placement, WorkdayRuleSetSources sources)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(workday);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(sources);
        var time = workday.Time;
        record.EmployerId = placement.EmployerId;
        record.WorkSiteId = placement.WorkSiteId;
        record.DepartmentId = placement.DepartmentId;
        record.ReferenceTimeZone = workday.ReferenceZone.Id;
        record.WorkMode = workday.WorkMode.ToString();
        record.DayKind = workday.DayKind.ToString();
        record.IsHoliday = workday.IsHoliday;
        record.IsDesignatedToWork = workday.IsDesignatedToWork;
        record.WorkdayType = workday.WorkdayType.ToString();
        record.ActualWorkdayType = workday.ActualWorkdayType.ToString();
        record.ScheduleVersionId = workday.ScheduleVersionId;
        record.ExpectedStartUtc = Utc(workday.ExpectedStart);
        record.ExpectedEndOrdinaryUtc = Utc(workday.ExpectedEndOrdinary);
        record.FirstClockInUtc = Utc(workday.FirstClockIn);
        record.LastClockOutUtc = Utc(workday.LastClockOut);
        record.ScheduledMinutes = workday.ScheduledMinutes;
        record.GrossMinutes = time.GrossMinutes;
        record.ComputableBreakMinutes = time.ComputableBreakMinutes;
        record.NonComputableBreakMinutes = time.NonComputableBreakMinutes;
        record.EarlyArrivalExcludedMinutes = time.EarlyArrivalExcludedMinutes;
        record.EffectiveMinutes = time.EffectiveMinutes;
        record.ProvisionalMinutes = time.ProvisionalMinutes;
        record.DisputedMinutes = time.DisputedMinutes;
        record.UnclassifiedBreakMinutes = time.UnclassifiedBreakMinutes;
        record.RestDayWorkMinutes = workday.RestDayWorkMinutes;
        record.HolidayWorkMinutes = workday.HolidayWorkMinutes;
        record.IsSundayWork = workday.IsSundayWork;
        record.IsOpen = workday.Flags.HasFlag(WorkdayFlags.Open);
        record.OpenUntilUtc = Utc(workday.OpenUntil);
        record.IsIncomplete = workday.Flags.HasFlag(WorkdayFlags.Incomplete);
        record.IsProvisional = workday.Flags.HasFlag(WorkdayFlags.Provisional);
        record.IsCorrected = workday.Flags.HasFlag(WorkdayFlags.Corrected);
        record.IsDisputed = workday.Flags.HasFlag(WorkdayFlags.Disputed);
        record.HasNoAgreement = workday.Flags.HasFlag(WorkdayFlags.NoAgreement);
        record.AgreementVersionId = workday.AgreementVersionId;
        record.IsExempt = workday.Flags.HasFlag(WorkdayFlags.Exempt);
        record.IsUnclassifiedBreakPending = workday.Flags.HasFlag(WorkdayFlags.UnclassifiedBreakPending);
        record.SegmentsJson = SegmentsJson(workday);
        record.CalendarSplitJson = CalendarSplitJson(workday);
        record.PolicyVersionsJson = PolicyVersionsJson(sources);
        record.RuleSetVersion = RuleSetVersion(record.PolicyVersionsJson);
        record.CalculationVersion = CalculationVersion;
    }

    /// <summary>The flags of a row (RN-031) as the event carries them (<see cref="WorkdayRecalculatedV1"/>).</summary>
    public static WorkdayStates StatusOf(WorkdayRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var flags = WorkdayStates.None;
        flags |= record.IsOpen ? WorkdayStates.Open : WorkdayStates.None;
        flags |= record.IsIncomplete ? WorkdayStates.Incomplete : WorkdayStates.None;
        flags |= record.IsProvisional ? WorkdayStates.Provisional : WorkdayStates.None;
        flags |= record.IsCorrected ? WorkdayStates.Corrected : WorkdayStates.None;
        flags |= record.IsDisputed ? WorkdayStates.Disputed : WorkdayStates.None;
        flags |= record.IsPostClose ? WorkdayStates.PostClose : WorkdayStates.None;
        flags |= record.HasNoAgreement ? WorkdayStates.NoAgreement : WorkdayStates.None;
        flags |= record.IsExempt ? WorkdayStates.Exempt : WorkdayStates.None;
        flags |= record.IsUnclassifiedBreakPending && record.CalculationVersion >= UnclassifiedBreaksSince
            ? WorkdayStates.UnclassifiedBreakPending
            : WorkdayStates.None;
        return flags;
    }

    /// <summary>
    /// The minutes of the breaks without their type of a row (RN-026 "Pausa sin clasificar"): null, unknown, for a row of a version before
    /// <see cref="UnclassifiedBreaksSince"/> whatever the column keeps; never zero for lack of evidence. <c>SUPUESTO:</c> a row of version 4 (part 16a
    /// alone) keeps them in <c>SegmentsJson</c>, but its column may be stale, so the column says unknown until its next recalculation.
    /// </summary>
    public static int? UnclassifiedBreakMinutesOf(WorkdayRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return record.CalculationVersion >= UnclassifiedBreaksSince ? record.UnclassifiedBreakMinutes : null;
    }

    /// <summary>An instant as the columns keep it: UTC, to the millisecond (06 §1, <c>datetime2(3)</c>), so that reading it back compares equal.</summary>
    public static DateTime Utc(Instant at)
    {
        var utc = at.ToDateTimeUtc();
        return utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMillisecond));
    }

    /// <summary>
    /// The time of the effective intervals by local date of <paramref name="zone"/> (RN-049: "reparto por fecha calendario"), in the order of the dates; a
    /// date without effective time is not listed.
    /// </summary>
    public static IReadOnlyList<(LocalDate Date, Duration Time)> CalendarSplit(IEnumerable<Interval> intervals, DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(intervals);
        ArgumentNullException.ThrowIfNull(zone);
        var split = new SortedDictionary<LocalDate, Duration>();
        foreach (var interval in intervals)
        {
            var start = interval.Start;
            while (start < interval.End)
            {
                var date = start.InZone(zone).Date;
                var end = Instant.Min(interval.End, date.PlusDays(1).AtStartOfDayInZone(zone).ToInstant());
                split[date] = split.GetValueOrDefault(date) + (end - start);
                start = end;
            }
        }

        return [.. split.Select(static pair => (pair.Key, pair.Value))];
    }

    /// <summary>The first 128 bits of the SHA-256 of the values used, in lowercase hexadecimal: the same values give the same version.</summary>
    public static string RuleSetVersion(string policyVersionsJson) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(policyVersionsJson)))[..RuleSetVersionLength];

    private static DateTime? Utc(Instant? at) => at is { } instant ? Utc(instant) : null;

    /// <summary>
    /// The segments with their breaks and punches, the breaks of the schedule deducted, the breaks without their type with their minutes and the breaks of
    /// the schedule pending their classification (RN-026 "Pausa sin clasificar", since part 16a of the alignment of BLK-F1-016), the alerts of the breaks,
    /// the anomalies, the punches of the workday (to link them, P-4) and the invalidated ones, and the night time of the real classification (INV-07).
    /// Identifiers, types, instants and minutes only, and the marks of each punch (since BLK-F1-022 part 22a-2).
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (BLK-F1-022 part 22a-2): the marks <c>corrected</c> and <c>disputed</c> do not change <see cref="CalculationVersion"/>: the engine
    /// calculates the same from the same inputs, and a row written before them answers the marks of TimeTracking until its date is recalculated
    /// (<see cref="WorkdayViews"/>). The first recalculation of such a row rewrites this JSON, and so writes a new revision with its event, as any change.
    /// </remarks>
    private static string SegmentsJson(WorkdayResult workday) => Json(writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartArray("segments");
        foreach (var segment in workday.Segments)
        {
            writer.WriteStartObject();
            WritePunch(writer, "start", segment.Start);
            WritePunch(writer, "end", segment.End);
            writer.WriteStartArray("breaks");
            foreach (var taken in segment.Breaks)
            {
                writer.WriteStartObject();
                WritePunch(writer, "start", taken.Start);
                WritePunch(writer, "end", taken.End);
                writer.WriteBoolean("closedByClockOut", taken.ClosedByClockOut);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("deductedBreaks");
        foreach (var deducted in workday.Time.DeductedBreaks)
        {
            writer.WriteStartObject();
            WritePlannedBreak(writer, deducted.Break);
            writer.WriteNumber("deductedMinutes", WorkdayMinutes.Of(deducted.Duration));
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        // RN-026 "Pausa sin clasificar": kept apart from the breaks deducted, with the floor of their total once (03 §0.1, INV-06), and each break of the
        // schedule pending with its ordinal in the plan of the schedule version and the BreakStart that reserve it (many to many), so the link is never
        // rebuilt from instants or from another schedule. SUPUESTO: no column until part 16b (UnclassifiedBreakMinutes in 06), so the API does not show
        // them yet; a row written before has neither array, or no link (WorkdayViews).
        writer.WriteStartArray("unclassifiedBreaks");
        foreach (var unclassified in workday.Time.Unclassified)
        {
            writer.WriteStartObject();
            writer.WriteString("breakStartPunchId", unclassified.BreakStartPunchId);
            writer.WriteString("start", InstantFormat.Format(unclassified.Taken.Start));
            writer.WriteString("end", InstantFormat.Format(unclassified.Taken.End));
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteNumber("unclassifiedBreakMinutes", workday.Time.UnclassifiedBreakMinutes);
        writer.WriteStartArray("pendingBreaks");
        foreach (var pending in workday.Time.PendingBreaks)
        {
            writer.WriteStartObject();
            WritePlannedBreak(writer, pending.Break);
            writer.WriteNumber("ordinal", pending.Ordinal);
            writer.WriteStartArray("reservedBy");
            foreach (var breakStart in pending.ReservedBy)
            {
                writer.WriteStringValue(breakStart);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("alerts");
        foreach (var alert in workday.Time.Alerts)
        {
            writer.WriteStartObject();
            switch (alert)
            {
                case BreakNotRecorded notRecorded:
                    writer.WriteString("code", nameof(BreakNotRecorded));
                    WritePlannedBreak(writer, notRecorded.Break);
                    break;
                case BreakOverrun overrun:
                    writer.WriteString("code", nameof(BreakOverrun));
                    writer.WriteString("breakStartPunchId", overrun.BreakStartPunchId);
                    WritePlannedBreak(writer, overrun.Break);
                    writer.WriteNumber("overMinutes", WorkdayMinutes.Of(overrun.Over));
                    break;
                default:
                    throw new InvalidOperationException($"An alert of the breaks without a form in SegmentsJson: {alert.GetType().Name}.");
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("anomalies");
        foreach (var anomaly in workday.Anomalies)
        {
            writer.WriteStartObject();
            switch (anomaly)
            {
                case MissingPunch missing:
                    writer.WriteString("code", nameof(MissingPunch));
                    writer.WriteString("missing", missing.Missing.ToString());
                    writer.WriteString("relatedPunchId", missing.RelatedPunchId);
                    break;
                case OutOfSequence outOfSequence:
                    writer.WriteString("code", nameof(OutOfSequence));
                    writer.WriteString("punchId", outOfSequence.PunchId);
                    break;
                default:
                    throw new InvalidOperationException($"An anomaly without a form in SegmentsJson: {anomaly.GetType().Name}.");
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        WritePunchIds(writer, "punches", workday.Punches);
        WritePunchIds(writer, "invalidated", workday.Invalidated);
        writer.WriteNumber("nightMinutes", WorkdayMinutes.Of(workday.Actual.Night));
        writer.WriteEndObject();
    });

    /// <summary>The minutes of <see cref="CalendarSplit"/> by date, each the floor of its own time (03 §0.1).</summary>
    private static string CalendarSplitJson(WorkdayResult workday) => Json(writer =>
    {
        writer.WriteStartArray();
        foreach (var (date, time) in CalendarSplit(workday.Time.EffectiveIntervals, workday.ReferenceZone))
        {
            writer.WriteStartObject();
            writer.WriteString("date", DateFormat.Format(date));
            writer.WriteNumber("minutes", WorkdayMinutes.Of(time));
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    });

    /// <summary>
    /// The values the calculation used (RN-222): the seven <c>Attendance</c> policies of the worker in the unit of their key (03 §12.3), and each legal
    /// parameter with the id of its version, its set and its value.
    /// </summary>
    private static string PolicyVersionsJson(WorkdayRuleSetSources sources) => Json(writer =>
    {
        var policies = sources.Policies;
        writer.WriteStartObject();
        writer.WriteStartObject("policies");
        writer.WriteNumber("Attendance.workday_association_window_minutes", policies.AssociationWindow.BclCompatibleTicks / TimeSpan.TicksPerMinute);
        writer.WriteNumber("Attendance.segment_merge_gap_hours", policies.MergeGap.BclCompatibleTicks / TimeSpan.TicksPerHour);
        writer.WriteNumber("Attendance.missing_clockout_grace_hours", policies.MissingClockOutGrace.BclCompatibleTicks / TimeSpan.TicksPerHour);
        writer.WriteNumber("Attendance.open_workday_max_hours", policies.OpenWorkdayMax.BclCompatibleTicks / TimeSpan.TicksPerHour);
        writer.WriteNumber("Attendance.duplicate_window_seconds", policies.DuplicateWindow.BclCompatibleTicks / TimeSpan.TicksPerSecond);
        writer.WriteNumber("Attendance.break_overrun_grace_minutes", policies.BreakOverrunGrace.BclCompatibleTicks / TimeSpan.TicksPerMinute);
        writer.WriteBoolean("Attendance.early_arrival_counts", policies.EarlyArrivalCounts);
        writer.WriteEndObject();
        writer.WriteStartArray("legal");
        foreach (var value in sources.Legal)
        {
            writer.WriteStartObject();
            writer.WriteString("key", value.Key);
            writer.WriteString("parameterId", value.ParameterId);
            writer.WriteString("parameterSet", value.ParameterSetCode);
            writer.WritePropertyName("value");
            value.Value.WriteTo(writer);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    private static void WritePunch(Utf8JsonWriter writer, string name, WorkdayPunch? punch)
    {
        if (punch is null)
        {
            writer.WriteNull(name);
            return;
        }

        writer.WriteStartObject(name);
        writer.WriteString("punchId", punch.PunchId);
        writer.WriteString("type", punch.Type.ToString());
        writer.WriteString("at", InstantFormat.Format(punch.At));
        writer.WriteString("status", punch.Status.ToString());

        // The marks the calculation read with the time and the status (RN-162, RN-164; BLK-F1-022 part 22a-2): the workday answers them as calculated, so
        // a punch never contradicts the times it gave while a recalculation is pending.
        writer.WriteBoolean("corrected", punch.Corrected);
        writer.WriteBoolean("disputed", punch.Disputed);
        if (punch.BreakType is { } breakType)
        {
            writer.WriteString("breakType", breakType.ToString());
        }

        writer.WriteEndObject();
    }

    private static void WritePlannedBreak(Utf8JsonWriter writer, PlannedBreak planned)
    {
        writer.WriteString("type", planned.Type.ToString());
        writer.WriteString("windowStart", InstantFormat.Format(planned.Window.Start));
        writer.WriteString("windowEnd", InstantFormat.Format(planned.Window.End));
        writer.WriteNumber("expectedMinutes", WorkdayMinutes.Of(planned.Expected));
    }

    private static void WritePunchIds(Utf8JsonWriter writer, string name, IEnumerable<WorkdayPunch> punches)
    {
        writer.WriteStartArray(name);
        foreach (var punch in punches)
        {
            writer.WriteStringValue(punch.PunchId);
        }

        writer.WriteEndArray();
    }

    private static string Json(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
