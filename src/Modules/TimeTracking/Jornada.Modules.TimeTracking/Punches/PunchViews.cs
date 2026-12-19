using System.Text.Json.Nodes;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Geography;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// How a stored punch is answered (07 <c>PunchSummary</c>): the instants of 07 (RFC 3339 UTC with milliseconds), the wall clock of the zones of reference
/// and of capture (NodaTime, TZDB), the status in force of its <c>PunchView</c>, the name of its work site (Organization), the legible reference of its
/// municipality (Platform, RF-VER-003) and the fingerprint of its entry of the chain (Integrity).
/// </summary>
/// <remarks>
/// Only a canonical punch is answered (BLK-F1-006 part 6d onwards): the provisional rows of the walking skeleton (10 BLK-F0-012) have no folio, no
/// verification, no entry of the chain and no view. <c>SUPUESTO:</c> no environment holds them (the skeleton was never deployed), so the reads, which go
/// through <c>PunchView</c>, leave them out.
/// </remarks>
internal static class PunchViews
{
    /// <summary>07 <c>Instant</c>: <c>2027-01-15T15:02:11.482Z</c>.</summary>
    public static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>07 <c>OffsetDateTime</c> as the server writes it: <c>2027-01-15T09:02:11.482-06:00</c>.</summary>
    public static readonly OffsetDateTimePattern OffsetText = OffsetDateTimePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fffo<+HH:mm>");

    /// <summary>The web never sends a selfie (07 §4.1, "Web").</summary>
    private static readonly EvidenceUpload NoEvidence = new(SelfieRequired: false, UploadPath: null);

    /// <summary>
    /// The summaries of <paramref name="rows"/>, in their order: the names of their work sites, their municipalities and the fingerprints of their entries
    /// are read in one query per kind (and per worker for the fingerprints).
    /// </summary>
    /// <exception cref="InvalidOperationException">A work site or an entry of the chain of a punch is missing: the data of the tenant is inconsistent.</exception>
    public static async Task<IReadOnlyList<PunchSummary>> ReadAsync(
        IReadOnlyList<StoredPunch> rows,
        IOrganizationQueries organization,
        IMunicipalityLocator municipalities,
        IIntegrityLedger ledger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(municipalities);
        ArgumentNullException.ThrowIfNull(ledger);
        if (rows.Count == 0)
        {
            return [];
        }

        var names = await organization.GetWorkSiteNamesAsync([.. rows.Select(static row => WorkSiteOf(row.Punch)).Distinct()], cancellationToken)
            .ConfigureAwait(false);
        var places = await municipalities.FindAsync(
            [.. rows.Select(static row => row.Punch.MunicipalityCode).OfType<string>().Distinct(StringComparer.Ordinal)], cancellationToken).ConfigureAwait(false);
        Dictionary<(EmployeeId Employee, long Seq), string> fingerprints = [];
        foreach (var worker in rows.GroupBy(static row => row.Punch.EmployeeId))
        {
            var read = await ledger.GetFingerprintsAsync(worker.Key, [.. worker.Select(static row => SeqOf(row.Punch))], cancellationToken).ConfigureAwait(false);
            foreach (var (seq, fingerprint) in read)
            {
                fingerprints[(worker.Key, seq)] = fingerprint;
            }
        }

        return
        [
            .. rows.Select(row => Summary(
                row,
                names.TryGetValue(WorkSiteOf(row.Punch), out var name)
                    ? name
                    : throw new InvalidOperationException("The work site of a punch is not a work site of its tenant."),
                fingerprints.TryGetValue((row.Punch.EmployeeId, SeqOf(row.Punch)), out var fingerprint)
                    ? fingerprint
                    : throw new InvalidOperationException("The entry of the chain of a punch is missing: an integrity incident (SEC-006)."),
                LabelOf(row.Punch, places)))
        ];
    }

    /// <summary>
    /// The summary of one punch and the fact its entry of the chain holds (<c>PunchRecorded</c>, with its signals): what the detail and the receipt read.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Its work site is missing, or its entry of the chain is missing or is not the <c>PunchRecorded</c> of this punch: an integrity incident (SEC-006).
    /// </exception>
    public static async Task<(PunchSummary Summary, ChainedFact Fact)> ReadOneAsync(
        StoredPunch row, IOrganizationQueries organization, IMunicipalityLocator municipalities, IIntegrityLedger ledger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(municipalities);
        ArgumentNullException.ThrowIfNull(ledger);
        var workSite = WorkSiteOf(row.Punch);
        var names = await organization.GetWorkSiteNamesAsync([workSite], cancellationToken).ConfigureAwait(false);
        var name = names.TryGetValue(workSite, out var found)
            ? found
            : throw new InvalidOperationException("The work site of a punch is not a work site of its tenant.");
        var fact = await ledger.GetFactAsync(row.Punch.EmployeeId, SeqOf(row.Punch), cancellationToken).ConfigureAwait(false);
        if (fact is null || fact.Type != LedgerEntryTypes.PunchRecorded || fact.SourceId != row.Punch.Id)
        {
            throw new InvalidOperationException("The entry of the chain of a punch is missing or is not its PunchRecorded: an integrity incident (SEC-006).");
        }

        var places = row.Punch.MunicipalityCode is { } code
            ? await municipalities.FindAsync([code], cancellationToken).ConfigureAwait(false)
            : null;
        return (Summary(row, name, fact.Fingerprint, LabelOf(row.Punch, places)), fact);
    }

    /// <summary>
    /// The start of the window of the recorded time of a punch (07 §4.7 <c>timeBound.notBefore</c>, RN-007): online, both ends of the window are the
    /// receipt; an estimate without an anchor (the punch of a correction) has no start, and ends at its receipt. An anchored estimate would carry its
    /// anchor, and none is recorded yet (BLK-F1-013). The summary of a punch and the detail of the day (<c>ITimeTrackingQueries.GetDayRecordAsync</c>)
    /// read it here.
    /// </summary>
    /// <param name="timeEvidenceStatus">How certain the recorded time is (06 <c>TimeEvidenceStatus</c>).</param>
    /// <param name="receivedAt">When the server received the punch.</param>
    public static Instant? NotBefore(string timeEvidenceStatus, Instant receivedAt) =>
        timeEvidenceStatus == PunchVocabulary.ServerObserved ? receivedAt : null;

    /// <summary>
    /// The summary of a canonical punch with its view, the name of its work site, the fingerprint of its entry and the legible reference of its municipality
    /// ("Culiacán, Sin.", RF-VER-003), or null when no reading located it.
    /// </summary>
    public static PunchSummary Summary(StoredPunch row, string workSiteName, string fingerprint, string? municipality)
    {
        ArgumentNullException.ThrowIfNull(row);
        var (punch, view) = row;
        var occurredAt = Instant.FromDateTimeUtc(DateTime.SpecifyKind(punch.TrustedOccurredAtUtc, DateTimeKind.Utc));
        var receivedAt = InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(punch.ReceivedAtUtc, DateTimeKind.Utc)));
        var reference = Canonical(punch.ReferenceTimeZone);
        return new PunchSummary(
            PunchId: punch.Id,
            ClientPunchId: punch.ClientPunchId,
            Folio: Canonical(punch.Folio),
            Type: punch.PunchType,
            BreakType: punch.BreakType,
            OccurredAt: InstantText.Format(occurredAt),
            OccurredAtSource: punch.TrustedTimeSource,
            TimeEvidenceStatus: punch.TimeEvidenceStatus,
            IsEstimated: punch.TimeEvidenceStatus != PunchVocabulary.ServerObserved,

            TimeBound: new TimeBound(
                NotBefore: NotBefore(punch.TimeEvidenceStatus, Instant.FromDateTimeUtc(DateTime.SpecifyKind(punch.ReceivedAtUtc, DateTimeKind.Utc))) is { } start
                    ? InstantText.Format(start)
                    : null,
                NotAfter: receivedAt),
            TimeUncertaintyReason: null,
            Local: new LocalTimes(Wall(occurredAt, reference), reference, Wall(occurredAt, punch.CaptureTimeZone), punch.CaptureTimeZone),
            Status: view.CurrentStatus,
            StatusReasonCategory: view.CurrentStatus == nameof(Domain.PunchStatus.UnderReview) ? view.StatusReasonCode : null,
            Verification: new VerificationSummary(Canonical(punch.VerificationOutcome), MethodsOf(Canonical(punch.MethodResultsJson))),
            WorkSite: new WorkSiteRef(WorkSiteOf(punch), workSiteName),
            Municipality: municipality,
            Fingerprint: fingerprint,
            EvidenceUpload: NoEvidence);
    }

    /// <summary>The legible reference of the municipality of a punch; null without one, or with a code the local base no longer has.</summary>
    private static string? LabelOf(Punch punch, IReadOnlyDictionary<string, MunicipalityReference>? places) =>
        punch.MunicipalityCode is { } code && places is not null && places.TryGetValue(code, out var place) ? place.Label : null;

    /// <summary><c>MethodResultsJson</c> (06 ENT-Punch, <c>[{"m":"WebIp","r":"Indeterminate"}]</c>) as 07 <c>MethodResult</c>, in its order.</summary>
    private static IReadOnlyList<MethodResult> MethodsOf(string json) =>
    [
        .. (JsonNode.Parse(json) as JsonArray ?? throw new InvalidOperationException("MethodResultsJson is an array (CK of time.Punch)."))
            .Select(static item => new MethodResult((string)item!["m"]!, (string)item["r"]!)),
    ];

    private static string Wall(Instant instant, string zone) =>
        OffsetText.Format(instant.InZone(JornadaTzdb.Provider.GetZoneOrNull(zone)
            ?? throw new InvalidOperationException("The zone of a stored punch is not in the TZDB: it was validated when the punch was recorded.")).ToOffsetDateTime());

    private static Guid WorkSiteOf(Punch punch) => punch.WorkSiteId ?? throw NotCanonical();

    private static long SeqOf(Punch punch) => punch.LedgerSeq ?? throw NotCanonical();

    private static T Canonical<T>(T? value)
        where T : class => value ?? throw NotCanonical();

    private static InvalidOperationException NotCanonical() =>
        new("Only a canonical punch is answered: CK_Punch_Canonical makes its columns all filled, and a provisional row has no view.");
}

/// <summary>A canonical punch with its view (06 ENT-Punch and ENT-PunchView): what a read answers.</summary>
/// <param name="Punch">The punch, as it was recorded.</param>
/// <param name="View">Its status in force.</param>
internal sealed record StoredPunch(Punch Punch, PunchView View);
