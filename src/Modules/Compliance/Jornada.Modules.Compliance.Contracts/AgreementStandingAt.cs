namespace Jornada.Modules.Compliance.Contracts;

/// <summary>
/// The standing of a worker before the agreement of register of an employer (06 ENT-EmployeeAgreementStatus <c>Status</c>, RN-168), with the names of the
/// daily fact (04 §2.2 <c>AgreementStatus</c>; MET-045).
/// </summary>
public enum AgreementStatus
{
    /// <summary>Never accepted a version, or the employer has no agreement.</summary>
    WithoutAgreement,

    /// <summary>Accepted a version and has nothing pending.</summary>
    Accepted,

    /// <summary>Accepted an earlier version and a substantial one is pending; their records stay tied to the accepted one.</summary>
    PendingReacceptance,

    /// <summary>Declined the version pending with an explicit act; an earlier acceptance stays, and their records stay tied to it.</summary>
    Declined,
}

/// <summary>
/// The standing of a worker before the agreement of register of an employer at a moment (<see cref="IComplianceQueries.GetAgreementStandingsAsync"/>):
/// identifiers and numbers only, never the text of the agreement.
/// </summary>
/// <param name="Status">The standing.</param>
/// <param name="AcceptedVersionId">The last version they accepted by then (06 ENT-TimeRecordingAgreementVersion); null when they had accepted none.</param>
/// <param name="AcceptedVersionNumber">Its number (04 §2.2 <c>AgreementVersion</c>); null with it.</param>
public sealed record AgreementStandingAt(AgreementStatus Status, Guid? AcceptedVersionId, int? AcceptedVersionNumber)
{
    /// <summary>No agreement, or no act and no version by then.</summary>
    public static AgreementStandingAt Without { get; } = new(AgreementStatus.WithoutAgreement, null, null);
}
