namespace Jornada.Modules.Platform.Contracts.Exports;

/// <summary>The kind of value of a field of an export: it decides how the generator writes it and which column formats it admits.</summary>
public enum ExportFieldType
{
    /// <summary>A text.</summary>
    Text,

    /// <summary>A whole number.</summary>
    WholeNumber,

    /// <summary>A decimal number (the coordinates), written with the invariant culture.</summary>
    DecimalNumber,

    /// <summary>A duration in whole minutes, never rounded (RN-034).</summary>
    Minutes,

    /// <summary>A calendar date.</summary>
    Date,

    /// <summary>An instant, always ISO 8601 with its offset (RF-AUT-002 CA1).</summary>
    Instant,

    /// <summary>A yes or no.</summary>
    Boolean,

    /// <summary>The flags of a workday (RN-031), which are always exported.</summary>
    Flags,

    /// <summary>
    /// The <c>entryHash</c> of an entry of the chain of the worker (04 REP-028, 05 §5.3): 32 bytes, written in lowercase hexadecimal, as the
    /// <c>*_entry_hash</c> of <c>datos/correcciones.csv</c> (BLK-F1-031 part 31c-1).
    /// </summary>
    EntryHash,

    /// <summary>
    /// The <c>entryHash</c> of several entries of the chain of the worker, in ascending <c>seq</c> and without repeating one, each in lowercase hexadecimal
    /// and joined like the flags (BLK-F1-031 part 31c-1).
    /// </summary>
    EntryHashes,
}

/// <summary>A field the generator knows how to fill, with its kind and whether it is minimised by default (PRV-035, RF-AUT-002).</summary>
/// <param name="Key">
/// The key a template names (<c>workday.start</c>). An instant renders in the reference zone of its row; one ending in <c>Local</c> renders in the zone
/// where its punch was captured (RF-AUT-002: "hora local y de referencia con desplazamiento").
/// </param>
/// <param name="Type">The kind of value.</param>
/// <param name="Sensitive">
/// True for the exact coordinates: the generator leaves them empty unless the request includes them with a justification (RF-AUT-002 CA2).
/// </param>
public sealed record ExportField(string Key, ExportFieldType Type, bool Sensitive = false);

/// <summary>
/// The fields of each data set an export template can name (RN-242: "columnas, orden, nombres y formato" without code per format; RF-AUT-006).
/// The catalogue of the platform validates a template against this vocabulary before saving it, and the generator of Reporting fills these
/// keys and no other. It lives in the contract because both modules read it, and the platform consumes no business module (05 §3.4).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-029 part 29a): the first version covers what the code already records. The corrections, the answers to the weekly
/// summary, the absences and incidences, the agreement with its evidence and the identity of the worker (CURP) join when their sources reach
/// Reporting (block note §1).
/// </para>
/// <para>
/// The vocabulary only grows: a template saved with the fields of today stays valid, and <c>jornada-export-template/v1</c> keeps its shape. The references
/// to the chain (<see cref="PunchEntryHash"/>, <see cref="WorkdayEntryHashes"/>; BLK-F1-031 part 31c-1) go into a file only when its template names them
/// (<c>SUPUESTO</c> 12 and 58 of the BLK-F1-031 note).
/// </para>
/// </remarks>
public static class ExportVocabulary
{
    /// <summary>One row per worker and workday (<c>att.WorkdayRecord</c>).</summary>
    public const string Workdays = "workdays";

    /// <summary>One row per punch in force (<c>time.Punch</c>).</summary>
    public const string Punches = "punches";

    /// <summary>One row per employment and assignment that touches the period, the workers who left included (RF-AUT-001 CA1).</summary>
    public const string Employees = "employees";

    /// <summary>
    /// The <c>entryHash</c> of the entry that recorded a punch (its <c>LedgerSeq</c>): the reference of its row to the chain of the worker (04 REP-028:
    /// "<c>datos/marcajes.csv</c> … <c>entryHash</c>"; BLK-F1-031 part 31c-1).
    /// </summary>
    public const string PunchEntryHash = "punch.entryHash";

    /// <summary>
    /// The <c>entryHash</c> of the entries that recorded the punches of a workday, the invalidated ones included (04 REP-028: "<c>datos/jornadas.csv</c>
    /// con … <c>entryHash</c> de los marcajes que la componen"; BLK-F1-031 part 31c-1).
    /// </summary>
    public const string WorkdayEntryHashes = "workday.entryHashes";

    private static readonly ExportField[] Common =
    [
        new("employer.legalName", ExportFieldType.Text),
        new("employer.rfc", ExportFieldType.Text),
        new("employer.registrationNumber", ExportFieldType.Text),
        new("workSite.code", ExportFieldType.Text),
        new("workSite.name", ExportFieldType.Text),
        new("employee.number", ExportFieldType.Text),
        new("employee.name", ExportFieldType.Text),
    ];

    private static readonly ExportField[] WorkdayFields =
    [
        new("workday.date", ExportFieldType.Date),
        new("workday.referenceTimeZone", ExportFieldType.Text),
        new("workday.start", ExportFieldType.Instant),
        new("workday.end", ExportFieldType.Instant),
        new("workday.startLocal", ExportFieldType.Instant),
        new("workday.endLocal", ExportFieldType.Instant),
        new("workday.workMode", ExportFieldType.Text),
        new("workday.dayKind", ExportFieldType.Text),
        new("workday.scheduledMinutes", ExportFieldType.Minutes),
        new("workday.effectiveMinutes", ExportFieldType.Minutes),
        new("workday.computableBreakMinutes", ExportFieldType.Minutes),
        new("workday.nonComputableBreakMinutes", ExportFieldType.Minutes),
        new("workday.ordinaryMinutes", ExportFieldType.Minutes),
        new("workday.excessOverAgreedMinutes", ExportFieldType.Minutes),
        new("workday.excessOverLegalMinutes", ExportFieldType.Minutes),
        new("workday.restDayWorkMinutes", ExportFieldType.Minutes),
        new("workday.holidayWorkMinutes", ExportFieldType.Minutes),
        new("workday.flags", ExportFieldType.Flags),
        new("workday.exempt", ExportFieldType.Boolean),
        new("workday.noAgreement", ExportFieldType.Boolean),

        // RN-026 "Pausa sin clasificar, cálculo provisional" (part 16b of the alignment of BLK-F1-016): the real closed minutes of those breaks and
        // their pending mark, a pending concept, never a definitive payment or deduction, and never their provisional part of W_d (no field yet,
        // MET-018); empty, unknown, for a workday of an older calculation. A published template does not change: a new version names them.
        new("workday.unclassifiedBreakMinutes", ExportFieldType.Minutes),
        new("workday.unclassifiedBreakPending", ExportFieldType.Boolean),
        new(WorkdayEntryHashes, ExportFieldType.EntryHashes),
    ];

    private static readonly ExportField[] PunchFields =
    [
        new("punch.folio", ExportFieldType.Text),
        new("punch.type", ExportFieldType.Text),
        new("punch.breakType", ExportFieldType.Text),
        new("punch.at", ExportFieldType.Instant),
        new("punch.atLocal", ExportFieldType.Instant),
        new("punch.captureTimeZone", ExportFieldType.Text),
        new("punch.deviceClock", ExportFieldType.Text),
        new("punch.receivedAt", ExportFieldType.Instant),
        new("punch.timeSource", ExportFieldType.Text),
        new("punch.timeEvidenceStatus", ExportFieldType.Text),
        new("punch.capturedOffline", ExportFieldType.Boolean),
        new("punch.channel", ExportFieldType.Text),
        new("punch.verificationOutcome", ExportFieldType.Text),
        new("punch.status", ExportFieldType.Text),
        new("punch.corrected", ExportFieldType.Boolean),
        new("punch.disputed", ExportFieldType.Boolean),
        new("punch.workdayDate", ExportFieldType.Date),
        new("punch.municipalityCode", ExportFieldType.Text),
        new("punch.geofenceResult", ExportFieldType.Text),
        new("punch.latitude", ExportFieldType.DecimalNumber, Sensitive: true),
        new("punch.longitude", ExportFieldType.DecimalNumber, Sensitive: true),
        new(PunchEntryHash, ExportFieldType.EntryHash),
    ];

    private static readonly ExportField[] EmployeeFields =
    [
        new("employment.start", ExportFieldType.Date),
        new("employment.end", ExportFieldType.Date),
        new("assignment.start", ExportFieldType.Date),
        new("assignment.end", ExportFieldType.Date),
    ];

    private static readonly Dictionary<string, IReadOnlyDictionary<string, ExportField>> ByDataset = new(StringComparer.Ordinal)
    {
        [Workdays] = Index([.. Common, .. WorkdayFields]),
        [Punches] = Index([.. Common, .. PunchFields]),
        [Employees] = Index([.. Common, .. EmployeeFields]),
    };

    /// <summary>The data sets, in the order of this class.</summary>
    public static IReadOnlyList<string> Datasets { get; } = [Workdays, Punches, Employees];

    /// <summary>The fields of <paramref name="dataset"/>, keyed by their key; null for a data set this vocabulary does not have.</summary>
    /// <param name="dataset">The data set (<see cref="Workdays"/>, <see cref="Punches"/> or <see cref="Employees"/>).</param>
    public static IReadOnlyDictionary<string, ExportField>? FieldsOf(string dataset) => ByDataset.GetValueOrDefault(dataset);

    /// <summary>The field <paramref name="key"/> of <paramref name="dataset"/>; null when the data set does not have it.</summary>
    /// <param name="dataset">The data set.</param>
    /// <param name="key">The key of the field.</param>
    public static ExportField? Field(string dataset, string key) => FieldsOf(dataset)?.GetValueOrDefault(key);

    /// <summary>
    /// Whether a column of kind <paramref name="type"/> can have the format <paramref name="format"/>: any kind the default one, minutes also hours and
    /// minutes, dates also day, month and year, and yes or no also <c>Sí</c> and <c>No</c>.
    /// </summary>
    /// <param name="type">The kind of the field of the column.</param>
    /// <param name="format">The format of the column.</param>
    public static bool Admits(ExportFieldType type, ExportColumnFormat format) => format switch
    {
        ExportColumnFormat.Default => true,
        ExportColumnFormat.HoursAndMinutes => type == ExportFieldType.Minutes,
        ExportColumnFormat.DayMonthYear => type == ExportFieldType.Date,
        ExportColumnFormat.YesNo => type == ExportFieldType.Boolean,
        _ => false,
    };

    private static Dictionary<string, ExportField> Index(ExportField[] fields) => fields.ToDictionary(static field => field.Key, StringComparer.Ordinal);
}
