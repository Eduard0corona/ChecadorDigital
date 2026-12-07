using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The check constraints of <c>time.RiskSignal</c> (06 ENT-RiskSignal), written from the catalogue of the domain (<see cref="RiskSignals.Catalogue"/>), so the
/// database refuses a name outside 06 §3.6.1 (D35, TST-082) whoever writes it, and the rows a punch writes are the ones it reads back.
/// </summary>
internal static class RiskSignalVocabulary
{
    /// <summary>The names of 06 §3.6.1, in its order.</summary>
    public static IReadOnlyList<string> Codes { get; } = [.. RiskSignals.Catalogue.Select(static definition => definition.Code.ToString())];

    /// <summary>06 ENT-RiskSignal <c>Severity</c>.</summary>
    public static IReadOnlyList<string> Severities { get; } = Enum.GetNames<Severity>();

    /// <summary>06 ENT-RiskSignal <c>DetectedBy</c>.</summary>
    public static IReadOnlyList<string> Detections { get; } = Enum.GetNames<SignalDetection>();

    /// <summary>Only the names of the catalogue.</summary>
    public static string CodeCheck { get; } = $"[SignalCode] IN ({Quoted(Codes)})";

    /// <summary>Only the four severities.</summary>
    public static string SeverityCheck { get; } = $"[Severity] IN ({Quoted(Severities)})";

    /// <summary>Only the two detectors.</summary>
    public static string DetectionCheck { get; } = $"[DetectedBy] IN ({Quoted(Detections)})";

    /// <summary>
    /// A signal of the punch path has no entry of its own (its <c>PunchRecorded</c> names it); one added after the punch has its <c>PunchSignalAdded</c>.
    /// The <c>IS NOT NULL</c> is written out because a check constraint takes an UNKNOWN: without it, <c>NULL &gt;= 1</c> would let an asynchronous signal
    /// without its entry in.
    /// </summary>
    public static string LedgerCheck { get; } =
        $"([DetectedBy] = '{SignalDetection.Sync}' AND [LedgerSeq] IS NULL) OR ([DetectedBy] = '{SignalDetection.Async}' AND [LedgerSeq] IS NOT NULL AND [LedgerSeq] >= 1)";

    /// <summary>The system detects every signal (06 §1.4, block <c>[E]</c>), with no person behind it.</summary>
    public static string ActorCheck { get; } = $"[ActorKind] = '{PunchStatusChangeVocabulary.SystemActor}' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL";

    /// <summary>
    /// The row of a signal as the punch path records it: detected on the path, by the system, when the punch is saved, with the weight of its severity
    /// (RN-143) and no entry of its own.
    /// </summary>
    /// <param name="punch">The canonical punch, with its id, its worker and its time of saving (the context stamps the tenant on the row, as on the punch).</param>
    /// <param name="signal">One of its signals.</param>
    /// <param name="id">The id of the row (UUIDv7).</param>
    public static PunchRiskSignal SyncRow(Punch punch, RiskSignal signal, Guid id)
    {
        ArgumentNullException.ThrowIfNull(punch);
        ArgumentNullException.ThrowIfNull(signal);
        return new PunchRiskSignal
        {
            Id = id,
            PunchId = punch.Id,
            EmployeeId = punch.EmployeeId,
            SignalCode = signal.Code.ToString(),
            Severity = signal.Severity.ToString(),
            Weight = checked((short)RiskScore.Weight(signal.Severity)),
            DetectedBy = nameof(SignalDetection.Sync),
            DetailJson = null,
            LedgerSeq = null,
            RecordedAtUtc = punch.RecordedAtUtc,
            ActorUserId = null,
            ActorKind = PunchStatusChangeVocabulary.SystemActor,
            OnBehalfOfUserId = null,
        };
    }

    /// <summary>
    /// The row of a signal added after the punch (BLK-F1-018 part 18b): detected by a job, by the system, when it is saved, with the weight of its
    /// severity (RN-143). Its <see cref="PunchRiskSignal.LedgerSeq"/> is the seq of its own entry <c>PunchSignalAdded</c>, which the caller sets once it
    /// is chained.
    /// </summary>
    /// <param name="punchId">The canonical punch.</param>
    /// <param name="employee">Its worker.</param>
    /// <param name="signal">The signal.</param>
    /// <param name="id">The id of the row (UUIDv7), also the source of its entry.</param>
    /// <param name="recordedAt">When it is saved, to the millisecond.</param>
    public static PunchRiskSignal AsyncRow(Guid punchId, EmployeeId employee, RiskSignal signal, Guid id, DateTime recordedAt)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return new PunchRiskSignal
        {
            Id = id,
            PunchId = punchId,
            EmployeeId = employee,
            SignalCode = signal.Code.ToString(),
            Severity = signal.Severity.ToString(),
            Weight = checked((short)RiskScore.Weight(signal.Severity)),
            DetectedBy = nameof(SignalDetection.Async),
            DetailJson = null,
            LedgerSeq = null,
            RecordedAtUtc = recordedAt,
            ActorUserId = null,
            ActorKind = PunchStatusChangeVocabulary.SystemActor,
            OnBehalfOfUserId = null,
        };
    }

    /// <summary>The signal a row records: its name and its severity, as the domain reads them.</summary>
    /// <exception cref="InvalidOperationException">The row holds a name or a severity the domain does not know (the database refuses them).</exception>
    public static RiskSignal SignalOf(PunchRiskSignal row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new RiskSignal(Parse<RiskSignalCode>(row.SignalCode), Parse<Severity>(row.Severity));
    }

    /// <summary>
    /// The signals of one punch in the order its reads show them: those of the punch path first, in the order of the catalogue (the one of the entry
    /// <c>PunchRecorded</c>), then those added after it, in the order they were added.
    /// </summary>
    public static IReadOnlyList<RiskSignal> Ordered(IEnumerable<PunchRiskSignal> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return
        [
            .. rows.Select(static row => (row.RecordedAtUtc, row.Id, Signal: SignalOf(row)))
                .OrderBy(static row => row.RecordedAtUtc)
                .ThenBy(static row => row.Signal.Code)
                .ThenBy(static row => row.Id)
                .Select(static row => row.Signal),
        ];
    }

    private static TEnum Parse<TEnum>(string value)
        where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(value, ignoreCase: false, out var parsed) && Enum.IsDefined(parsed) && parsed.ToString() == value
            ? parsed
            : throw new InvalidOperationException($"time.RiskSignal holds a {typeof(TEnum).Name} outside its check constraint.");

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
