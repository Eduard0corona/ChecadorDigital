namespace Jornada.Modules.FxR6CycleA.Contracts.Approvals;

/// <summary>A type of the approvals port of FxR6CycleA.</summary>
/// <param name="SubjectId">Identifier of the subject to approve.</param>
public sealed record FxR6CycleAApprovalV1(Guid SubjectId);
