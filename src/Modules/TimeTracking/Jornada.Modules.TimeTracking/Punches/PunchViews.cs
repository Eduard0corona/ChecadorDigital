using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>How a stored punch is answered: the instants of 07 (RFC 3339 UTC with milliseconds) and the wall clock of the zone of capture (NodaTime, TZDB).</summary>
internal static class PunchViews
{
    /// <summary>07 <c>Instant</c>: <c>2027-01-15T15:02:11.482Z</c>.</summary>
    public static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>07 <c>OffsetDateTime</c> as the server writes it: <c>2027-01-15T09:02:11.482-06:00</c>.</summary>
    private static readonly OffsetDateTimePattern OffsetText = OffsetDateTimePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fffo<+HH:mm>");

    public static PunchSummary Summary(Punch punch)
    {
        ArgumentNullException.ThrowIfNull(punch);
        var occurredAt = Instant.FromDateTimeUtc(DateTime.SpecifyKind(punch.TrustedOccurredAtUtc, DateTimeKind.Utc));
        var receivedAt = InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(punch.ReceivedAtUtc, DateTimeKind.Utc)));
        var zone = JornadaTzdb.Provider.GetZoneOrNull(punch.CaptureTimeZone)
            ?? throw new InvalidOperationException("The zone of capture of a stored punch is not in the TZDB: it was validated when the punch was recorded.");
        return new PunchSummary(
            PunchId: punch.Id,
            ClientPunchId: punch.ClientPunchId,
            Type: punch.PunchType,
            BreakType: punch.BreakType,
            OccurredAt: InstantText.Format(occurredAt),
            OccurredAtSource: punch.TrustedTimeSource,
            TimeEvidenceStatus: punch.TimeEvidenceStatus,
            IsEstimated: punch.TimeEvidenceStatus != PunchVocabulary.ServerObserved,

            // 07 §4.7: online, both ends of the window are the receipt; an estimate would carry its anchor (or none) and is not recorded here.
            TimeBound: new TimeBound(NotBefore: receivedAt, NotAfter: receivedAt),
            Local: new LocalTimes(OffsetText.Format(occurredAt.InZone(zone).ToOffsetDateTime()), punch.CaptureTimeZone));
    }
}
