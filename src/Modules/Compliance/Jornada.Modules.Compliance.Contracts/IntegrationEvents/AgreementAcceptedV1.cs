namespace Jornada.Modules.Compliance.Contracts.IntegrationEvents;

/// <summary>
/// A person accepted or declined the version of the agreement of their employer (07 §5.2 <c>AgreementAcceptedV1</c>, RN-189, D15): their standing before it
/// changed. Whoever consumes it reads that standing (Notifications alerts HR of a decline, Attendance the <c>NoAgreement</c> flag). Only ids and the action
/// (05 §3.5, PRV-002).
/// </summary>
/// <param name="AgreementVersionId">The version answered (06 ENT-TimeRecordingAgreementVersion).</param>
/// <param name="AgreementId">Its agreement (06 ENT-TimeRecordingAgreement).</param>
/// <param name="EmployerId">The employer of the agreement (06 ENT-Employer).</param>
/// <param name="EmployeeId">The person (06 ENT-Employee).</param>
/// <param name="Action">What they did.</param>
public sealed record AgreementAcceptedV1(Guid AgreementVersionId, Guid AgreementId, Guid EmployerId, Guid EmployeeId, AgreementActionCode Action);

/// <summary>What a person did with a version of the agreement (06 ENT-AgreementAcceptance <c>Action</c>).</summary>
public enum AgreementActionCode
{
    /// <summary>Accepted it.</summary>
    Accepted,

    /// <summary>Declined it; it never blocks the punch (D15).</summary>
    Declined,
}
