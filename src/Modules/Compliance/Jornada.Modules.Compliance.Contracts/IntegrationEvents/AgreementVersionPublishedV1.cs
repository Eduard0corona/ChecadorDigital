namespace Jornada.Modules.Compliance.Contracts.IntegrationEvents;

/// <summary>
/// A version of the agreement of the electronic record of an employer was published (07 §5.2 <c>AgreementVersionPublishedV1</c>, RN-189): it is the version
/// in force of that employer from now on, and the one before it, if any, was superseded. Whoever consumes it reads the standing of the workers of the employer
/// (Notifications, the <c>NoAgreement</c> flag of Attendance). Only ids, the number and whether it is substantial (05 §3.5, PRV-002).
/// </summary>
/// <param name="AgreementVersionId">The version published (06 ENT-TimeRecordingAgreementVersion).</param>
/// <param name="AgreementId">Its agreement (06 ENT-TimeRecordingAgreement).</param>
/// <param name="EmployerId">The employer of the agreement (06 ENT-Employer).</param>
/// <param name="VersionNumber">Its number within the agreement, from 1.</param>
/// <param name="IsSubstantial">Whether those who accepted an earlier version must accept this one (PRV-007); the first version always is.</param>
public sealed record AgreementVersionPublishedV1(Guid AgreementVersionId, Guid AgreementId, Guid EmployerId, int VersionNumber, bool IsSubstantial);
