namespace Jornada.Modules.Compliance.Domain.Retention;

/// <summary>
/// The state of a run of the retention of a tenant (06 ENT-RetentionRun <c>Status</c> vc(16); 05 §9.2 <c>RetentionJob</c>, one per tenant and day).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-033 part 33b-1): 06 gives the column and no values. A run is open while it works and closed when it ends, well or not; a closed
/// run says when it ended. Whether a failed run of a day is retried on its own row is for the pipeline of part 33c and BLK-F2-001 to decide; the schema
/// only keeps that the end of a run comes with its status.
/// </remarks>
internal enum RetentionRunStatus
{
    /// <summary>Working: it has no end yet. The only open status.</summary>
    Running,

    /// <summary>Ended with every category and store done.</summary>
    Completed,

    /// <summary>Ended without finishing: what it did is in its purge log, what it did not stays for the next run.</summary>
    Failed,
}

/// <summary>Where the data a purge touched lives (06 ENT-PurgeLogEntry <c>Store</c> vc(8)).</summary>
/// <remarks>
/// Exactly the two values of 06. 05 §9.2 also names the cache and the device (through the sync) as stores of the retention handlers; logging them is a
/// change of 06 first (BLK-F1-033 note §9, proposed changes to docs), then of this type and its check constraint.
/// </remarks>
internal enum PurgeLogStore
{
    /// <summary>A table of the database.</summary>
    Sql,

    /// <summary>A blob of the storage account (a selfie, a document).</summary>
    Blob,
}

/// <summary>What a purge did to the data of a category in a store (06 ENT-PurgeLogEntry <c>Action</c> vc(16)).</summary>
/// <remarks>
/// Exactly the values of 06, in its order. <see cref="HeldSkipped"/> is what a legal hold kept (D28: every handler asks <c>IsHeld()</c> and skips).
/// <see cref="Truncated"/> stays because 06 lists it, although 06 ENT-RetentionPolicy leaves no truncation as the final action of a category (D34); what
/// it means, or its removal, is a proposed change to 06 (BLK-F1-033 note §9).
/// </remarks>
internal enum PurgeLogAction
{
    /// <summary>Part of the data was cut and the rest kept.</summary>
    Truncated,

    /// <summary>The data was deleted.</summary>
    Deleted,

    /// <summary>The personal data was deleted and the pseudonymous rows kept (06 §8).</summary>
    Dissociated,

    /// <summary>The data was blocked: kept for its legal obligation, readable only with a grant (PRV-020, PRV-024).</summary>
    Blocked,

    /// <summary>Nothing was done because a legal hold covers the data (D28, <see cref="LegalHolds.IsHeld"/>).</summary>
    HeldSkipped,
}
