using Jornada.Modules.FxR6CycleB.Contracts.Approvals;
using Jornada.Modules.FxR6CycleB.Contracts.Queries;

namespace Jornada.Modules.FxR6CycleA;

/// <summary>Uses a type of the port of B and a type of B outside the port.</summary>
internal sealed class CycleAConsumer(IFxR6CycleBQueries queries)
{
    public int Count() => queries.Count();

    public static FxR6CycleBApprovalV1 Approve(Guid subjectId) => new(subjectId);
}
