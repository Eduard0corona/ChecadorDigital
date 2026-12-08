namespace Jornada.Modules.Compliance.Contracts.IntegrationEvents;

/// <summary>
/// The version in force of the agreement of an employer was retired without a successor (RN-189, BLK-F1-020 part 20d-2): from now on that employer has no
/// version to accept, and the acceptances already given stay as the evidence of the records made under them. Only ids (05 §3.5, PRV-002).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 20d-2): 07 §5.2 has no event for it. The standing of the workers changes when the version in force goes away (whoever had it
/// pending has nothing pending), so the projection of 06 ENT-EmployeeAgreementStatus follows it as it follows <see cref="AgreementVersionPublishedV1"/>.
/// </remarks>
/// <param name="AgreementVersionId">The version retired (06 ENT-TimeRecordingAgreementVersion).</param>
/// <param name="AgreementId">Its agreement (06 ENT-TimeRecordingAgreement).</param>
/// <param name="EmployerId">The employer of the agreement (06 ENT-Employer).</param>
public sealed record AgreementVersionRetiredV1(Guid AgreementVersionId, Guid AgreementId, Guid EmployerId);
