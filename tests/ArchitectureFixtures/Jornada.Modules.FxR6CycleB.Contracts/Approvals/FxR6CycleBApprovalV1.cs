namespace Jornada.Modules.FxR6CycleB.Contracts.Approvals;

/// <summary>A type of the approvals port of FxR6CycleB.</summary>
/// <param name="SubjectId">Identifier of the subject to approve.</param>
public sealed record FxR6CycleBApprovalV1(Guid SubjectId);
