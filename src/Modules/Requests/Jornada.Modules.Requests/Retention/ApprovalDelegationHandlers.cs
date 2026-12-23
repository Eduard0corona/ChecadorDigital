using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Requests.Retention;

/// <summary>
/// <c>Requests</c> in <c>req.ApprovalDelegation</c> (part 33i-1e-3): the delegations where the worker delegates or is the delegate (RN-202, A-3), whatever
/// their status, in the order they start, each with the role of the titular and their counterpart
/// (<see cref="RequestsAccess.Record(ApprovalDelegationRecord, EmployeeId, IReadOnlyCollection{UserId})"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1e-3): a delegation is mutable (06 §5.1, "Configuración y solicitudes"; ended early, never deleted: BLK-F2-004 part 4b,
/// <c>SUPUESTO</c> 34) and holds no free text: its personal data are the ids of the two people and of who created or changed it, and it supports who could
/// decide each step "por delegación de X" (RN-202). So it is kept as the step (part 33i-1e-2b; <see cref="PseudonymousRequestsStoreHandler"/>). Kinds
/// that are not in their canonical form (<c>Domain.Approvals.SubjectKindsJson</c>) make the access fail closed, before anything is written.
/// </remarks>
internal sealed class ApprovalDelegationHandler(RequestsDbContext context, IEmployeeAccounts accounts) : PseudonymousRequestsStoreHandler(context, accounts)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("req.ApprovalDelegation");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The kinds of a delegation of the worker are not in their canonical form.</exception>
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(
        EmployeeId worker, IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
    {
        var rows = await Context.ApprovalDelegations.AsNoTracking()
            .Where(row => row.DelegatorEmployeeId == worker || row.DelegateEmployeeId == worker)
            .OrderBy(static row => row.StartDate)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(row => RequestsAccess.Record(row, worker, users))];
    }
}

/// <summary>
/// <c>Requests</c> in <c>req.ApprovalEscalation</c> (part 33i-1e-3): the escalations of the steps of the subjects of the worker (RN-203), in the order
/// they were recorded, without where they went (<see cref="RequestsAccess.Record(ApprovalEscalationRecord)"/>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1e-3): the titular of an escalation is the worker of its step (<c>SubjectEmployeeId</c> of <c>req.ApprovalStep</c>), as the
/// step itself (part 33i-1e-2b); the approver it went to is not, as the approver of a step is not (the open question 93 of the note of BLK-F1-033).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1e-3): an escalation is append-only (06 §5.1; <c>DENY UPDATE, DELETE</c> and its trigger) and holds no free text: no
/// operation changes it, and it is kept as the step (<see cref="PseudonymousRequestsStoreHandler"/>).
/// </para>
/// </remarks>
internal sealed class ApprovalEscalationHandler(RequestsDbContext context, IEmployeeAccounts accounts) : PseudonymousRequestsStoreHandler(context, accounts)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("req.ApprovalEscalation");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(
        EmployeeId worker, IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
    {
        // Through the step and its tenant, as the foreign key of the escalation (FK_ApprovalEscalation_ApprovalStep); both sides under the filter of EF
        // Core and the row-level security of req.
        var rows = await (
                from escalation in Context.ApprovalEscalations.AsNoTracking()
                join step in Context.ApprovalSteps.AsNoTracking()
                    on new { escalation.TenantId, StepId = escalation.ApprovalStepId } equals new { step.TenantId, StepId = step.Id }
                where step.SubjectEmployeeId == worker
                orderby escalation.RecordedAtUtc, escalation.Id
                select escalation)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(static row => RequestsAccess.Record(row))];
    }
}
