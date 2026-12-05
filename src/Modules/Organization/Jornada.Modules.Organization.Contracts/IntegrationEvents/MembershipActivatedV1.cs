using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Contracts.IntegrationEvents;

/// <summary>
/// A worker activated their account with an activation code (07 §5.2 <c>MembershipActivatedV1</c>, RF-ADM-008, 05 §8.4): the identity host published it
/// when it redeemed the code, in the transaction that created the account and its membership of the tenant with the worker. Organization consumes it:
/// the invitation becomes <c>Activated</c> and the person gets the role <c>Employee</c>. Only ids (05 §3.5).
/// </summary>
/// <remarks>
/// SUPUESTO: the record lives in the contracts of Organization, its only consumer: its publisher is a host without a contracts project, and the message is
/// written by <c>[identity].RedeemActivationCode</c> (db/security/057_identity_redeem.sql; ADR-IMP-005 decision 6), which builds the JSON with these
/// names in camelCase. The tenant travels in the envelope.
/// </remarks>
/// <param name="UserId">The account that was created.</param>
/// <param name="EmployeeId">The worker of the code, now linked to the account by its membership.</param>
public sealed record MembershipActivatedV1(UserId UserId, EmployeeId EmployeeId);
