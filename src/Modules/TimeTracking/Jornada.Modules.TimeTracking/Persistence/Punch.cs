using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of the provisional <c>time.Punch</c> of the walking skeleton (10 BLK-F0-012): an online web punch, without verification and without the hash
/// chain. Append-only (06 §5.1): never updated nor deleted. The columns keep the names and the meaning of 06 ENT-Punch, but only those the skeleton can
/// fill; the rest (employer, work site, folio, verification, ledger) needs BLK-F1-002, BLK-F1-003 and BLK-F1-005, and BLK-F1-006 replaces this table.
/// </summary>
internal sealed class Punch : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>
    /// The worker. SUPUESTO (until BLK-F1-002 brings <c>org.Employee</c>): the person who records the punch is the worker, and this holds the value of
    /// their <c>UserId</c>.
    /// </summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>UUIDv7 of the client; the key of idempotency, unique per tenant (RN-023).</summary>
    public Guid ClientPunchId { get; set; }

    /// <summary><c>ClockIn</c>, <c>ClockOut</c>, <c>BreakStart</c>, <c>BreakEnd</c>.</summary>
    public string PunchType { get; set; } = string.Empty;

    /// <summary>Only with <c>BreakStart</c> (RN-026).</summary>
    public string? BreakType { get; set; }

    /// <summary>Always <c>Web</c> in the skeleton.</summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary>Always false: the skeleton only records online punches.</summary>
    public bool CapturedOffline { get; set; }

    /// <summary>The official time (RN-007): online, the receipt by the server.</summary>
    public DateTime TrustedOccurredAtUtc { get; set; }

    /// <summary>Always <c>ServerReceipt</c> in the skeleton.</summary>
    public string TrustedTimeSource { get; set; } = string.Empty;

    /// <summary>The receipt by the server (<c>ServerReceivedAt</c>).</summary>
    public DateTime ReceivedAtUtc { get; set; }

    /// <summary>The time of the device with its offset, as the client sent it; always kept (NRM-004) and never used as the official time.</summary>
    public DateTimeOffset? DeviceWallClock { get; set; }

    /// <summary>Always <c>ServerObserved</c> in the skeleton: an online punch is observed by the server, never estimated (RN-007).</summary>
    public string TimeEvidenceStatus { get; set; } = string.Empty;

    /// <summary>The IANA zone of the place of capture, as the client declared it.</summary>
    public string CaptureTimeZone { get; set; } = string.Empty;

    /// <summary>The authenticated person who recorded it.</summary>
    public UserId? RecordedByUserId { get; set; }

    /// <summary>The version of the client.</summary>
    public string? AppVersion { get; set; }

    /// <summary>When it was saved.</summary>
    public DateTime RecordedAtUtc { get; set; }
}
