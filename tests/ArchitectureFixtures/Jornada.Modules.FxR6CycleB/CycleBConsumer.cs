using Jornada.Modules.FxR6CycleA.Contracts.Approvals;

namespace Jornada.Modules.FxR6CycleB;

/// <summary>Uses only a type of the approvals port of A.</summary>
public static class CycleBConsumer
{
    /// <summary>Builds a request of the port of A.</summary>
    public static FxR6CycleAApprovalV1 Approve(Guid subjectId) => new(subjectId);
}
