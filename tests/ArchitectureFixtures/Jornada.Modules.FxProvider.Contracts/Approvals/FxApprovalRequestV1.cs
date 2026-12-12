namespace Jornada.Modules.FxProvider.Contracts.Approvals;

/// <summary>A type of the approvals port of the provider (the only part some consumers may reference).</summary>
/// <param name="SubjectId">Identifier of the subject to approve.</param>
public sealed record FxApprovalRequestV1(Guid SubjectId);
