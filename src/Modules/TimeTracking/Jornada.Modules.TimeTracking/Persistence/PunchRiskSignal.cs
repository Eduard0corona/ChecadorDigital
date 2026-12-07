using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.RiskSignal</c> (06 ENT-RiskSignal, RN-143, D35): one signal of a punch with the severity and the weight it was given, which add to the
/// score of the punch and never sanction (PRV-022). Append-only (06 §5.1); the retention deletes it after a year unless the punch was reviewed, corrected or
/// disputed (06 §5.2, <c>Jornada.PurgeMode = 'Retention'</c>), and the fact that names it stays in the chain: the entry <c>PunchRecorded</c> of its punch for
/// a signal of the punch path (its field <c>signals</c>), its own <c>PunchSignalAdded</c> for one added after the punch.
/// </summary>
internal sealed class PunchRiskSignal : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The punch of the signal (a canonical one).</summary>
    public Guid PunchId { get; set; }

    /// <summary>The worker of the punch.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The signal: a name of the catalogue of 06 §3.6.1 (<see cref="Domain.RiskSignalCode"/>), which the database checks.</summary>
    public string SignalCode { get; set; } = string.Empty;

    /// <summary><c>Info</c>, <c>Low</c>, <c>Medium</c> or <c>High</c> (<see cref="Domain.Severity"/>): the severity it was given when it was recorded.</summary>
    public string Severity { get; set; } = string.Empty;

    /// <summary>The weight of its severity when it was recorded (RN-143), which the score of the punch adds.</summary>
    public short Weight { get; set; }

    /// <summary><c>Sync</c> for a signal of the punch path, <c>Async</c> for one added after the punch (<see cref="Domain.SignalDetection"/>).</summary>
    public string DetectedBy { get; set; } = string.Empty;

    /// <summary>What the detector measured, without coordinates or addresses (06: <c>{"skewSeconds":1800}</c>); null when it says nothing more.</summary>
    public string? DetailJson { get; set; }

    /// <summary>
    /// The <c>seq</c> of its own entry <c>PunchSignalAdded</c> in the chain of the worker; null for a signal of the punch path, which the entry
    /// <c>PunchRecorded</c> of its punch already names.
    /// </summary>
    public long? LedgerSeq { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the authenticated person who made it; null when the system did, which detects every signal.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <c>System</c>, the only one that detects a signal.</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: the person the actor acted for, under a delegation; null otherwise.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
