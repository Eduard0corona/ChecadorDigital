using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Requests.Retention;

/// <summary>
/// A store of <c>req</c> whose rows hold no free text (parts 33i-1e-2b, 33i-1e-3 and 33i-1e-4): the steps, the delegations, the escalations, the requests
/// and their events. Their personal data are ids, which the dissociation of the worker makes pseudonymous elsewhere (06 §8, R-LAB: "Disociación (notas
/// borradas)"; <c>org.Employee</c>, part 33i-1c-1), and they support the record of the workday: what the worker asked for, who could decide each step and
/// how it travelled.
/// </summary>
/// <remarks>
/// So the cancellation of the titular does not apply while they support it (08 §4.10, "Solicitudes": "Bloqueo mientras sirvan de soporte laboral; luego
/// se suprimen"; the block of the resolution records it), and the dissociation by term keeps the rows as they are; the block by term is of BLK-F2-001 and
/// R-LAB never deletes. Nothing is erased, so no legal hold is asked (D28).
/// </remarks>
internal abstract class PseudonymousRequestsStoreHandler(RequestsDbContext context, IEmployeeAccounts accounts) : RequestsStoreHandler(context, accounts)
{
    /// <summary>
    /// The cancellation of the titular does not apply while the rows support the record of the workday (08 §4.10, "Solicitudes"; LFT art. 804): the block
    /// of the resolution records it. Nothing is erased, so no legal hold is asked.
    /// </summary>
    public sealed override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation));
    }

    /// <summary>
    /// The retention by term (06 §8, R-LAB): the dissociation keeps the pseudonymous rows and touches nothing; the block of the term is of BLK-F2-001 and
    /// R-LAB never deletes.
    /// </summary>
    /// <exception cref="InvalidOperationException">The measure blocks or deletes.</exception>
    public sealed override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => Task.FromResult(PersonalDataResult.Of([])),
            RetentionMeasure.Block => throw BlockByTermPending(Store),
            _ => throw NeverDeleted(Store, context.Measure),
        };
    }
}

/// <summary>
/// <c>Requests</c> in <c>req.ApprovalStep</c> (part 33i-1e-2b): the steps of the approvals of the subjects of the worker (today the corrections of their
/// record they asked for, BLK-F1-019 part 19h-1), whatever their status, in the order they were opened, without who decides or decided them
/// (<see cref="RequestsAccess.Record(ApprovalStep, bool)"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1e-2b): a step is mutable (06 §5.1, "Configuración y solicitudes") and holds no free text, so it is kept as
/// <see cref="PseudonymousRequestsStoreHandler"/> says.
/// </remarks>
internal sealed class ApprovalStepHandler(RequestsDbContext context, IEmployeeAccounts accounts) : PseudonymousRequestsStoreHandler(context, accounts)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("req.ApprovalStep");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(
        EmployeeId worker, IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
    {
        var rows = await Context.ApprovalSteps.AsNoTracking()
            .Where(row => row.SubjectEmployeeId == worker)
            .OrderBy(static row => row.CreatedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(row => RequestsAccess.Record(row, requestedByTitular: users.Contains(row.RequesterUserId)))];
    }
}

/// <summary>
/// <c>Requests</c> in <c>req.RequestNote</c> (part 33i-1e-2b): the notes about the steps of the worker, in the order they were written, with the text of
/// those the titular wrote or that answer a step they asked for, and the text of the others withheld (<see cref="RequestsAccess.Record(RequestNote, bool, bool)"/>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1e-2b): the note is <c>Suppressible</c> (06 §5.1, "como <c>time.PunchNote</c>"): the application only inserts it, and only a
/// signed procedure of retention is to suppress its text and its salt together, while its commitment and its row stay.
/// </para>
/// <para>
/// The cancellation of the titular is a block, not a deletion, while the note supports the record of the workday (BLK-F1-033 part 33g-1f-2b; delegated
/// resolution of the owner of 25-dic-2026 on #527, open question 121): 08 §4.10, "Solicitudes", says "Bloqueo mientras sirvan de soporte laboral; luego se
/// suprimen", and "luego" is the term of 06 §8 (R-LAB, D17), not the request. So it answers as the other stores of <c>req</c> do: the cancellation does not
/// apply, with the legal obligation as its ground, and the block of the resolution records it; the text, the salt and the commitment stay, no early
/// deletion is opened, and no effective block is claimed (the only capacity today is to record the resolution). The dissociation by term (06 §8: "notas
/// borradas") is to erase the text and the salt together through a signed procedure that checks the policy, the scope and the legal holds when it runs; it
/// fails closed until that path (BLK-F2-001). The block by term is of BLK-F2-001 and R-LAB never deletes the row. An exception for a note that supports
/// nothing would need a verifiable rule or instruction first; it is not inferred from the category or from a generic request. Nothing is erased here, so no
/// legal hold is asked (D28).
/// </para>
/// </remarks>
internal sealed class RequestNoteHandler(RequestsDbContext context, IEmployeeAccounts accounts) : RequestsStoreHandler(context, accounts)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("req.RequestNote");

    /// <summary>
    /// The cancellation of the titular does not apply while the note supports the record of the workday (08 §4.10, "Solicitudes": block, then suppression
    /// at the term; LFT art. 804): the block of the resolution records it. Nothing is read or erased, so no legal hold is asked.
    /// </summary>
    public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation));
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The measure dissociates (part 33g-1), blocks (BLK-F2-001) or deletes (R-LAB never deletes).</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => throw PrivilegedPathPending(Store, context.Measure),
            RetentionMeasure.Block => throw BlockByTermPending(Store),
            _ => throw NeverDeleted(Store, context.Measure),
        };
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(
        EmployeeId worker, IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
    {
        var rows = await Context.RequestNotes.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.CreatedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return [];
        }

        // The steps the notes are about, of the same worker, to know which ones the titular asked for: the comment of a decision answers its requester.
        var subjects = rows.Select(static row => row.SubjectId).Distinct().ToList();
        var requesters = await Context.ApprovalSteps.AsNoTracking()
            .Where(step => step.SubjectEmployeeId == worker && subjects.Contains(step.Id))
            .Select(static step => new { step.Id, step.RequesterUserId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var asked = requesters.Where(step => users.Contains(step.RequesterUserId)).Select(static step => step.Id).ToHashSet();
        return
        [
            .. rows.Select(row => RequestsAccess.Record(
                row, writtenByTitular: users.Contains(row.AuthorUserId), answersTitular: asked.Contains(row.SubjectId))),
        ];
    }
}

/// <summary>
/// <c>Requests</c> in <c>req.ApprovalRouteSnapshot</c> (BLK-F2-004 part 4i-1): the frozen routes of the subjects of the worker, in the order they were
/// recorded, without the route itself (<see cref="RequestsAccess.Record(ApprovalRouteSnapshotRecord)"/>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 4i-1): the titular of a frozen route is the worker of its subject, as the titular of a step is (part 33i-1e-2b). The row does not
/// keep the worker (06 names no such column), so it is found through the steps of its instance, which the same transaction writes; the approvers it names
/// are not its titulars, as the approver of a step is not.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 4i-1): a frozen route is append-only (06 §5.1) and holds only ids and enumerations: no operation changes it, and it is kept as the
/// step (<see cref="PseudonymousRequestsStoreHandler"/>).
/// </para>
/// </remarks>
internal sealed class ApprovalRouteSnapshotHandler(RequestsDbContext context, IEmployeeAccounts accounts) : PseudonymousRequestsStoreHandler(context, accounts)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("req.ApprovalRouteSnapshot");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(
        EmployeeId worker, IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
    {
        // Through the steps of the instance and their tenant, as the foreign key of the step (FK_ApprovalStep_ApprovalRouteSnapshot); both sides under the
        // filter of EF Core and the row-level security of req.
        var instances = Context.ApprovalSteps.AsNoTracking()
            .Where(step => step.SubjectEmployeeId == worker && step.FlowInstanceId != null)
            .Select(static step => step.FlowInstanceId);
        var rows = await Context.ApprovalRouteSnapshots.AsNoTracking()
            .Where(snapshot => instances.Contains((Guid?)snapshot.FlowInstanceId))
            .OrderBy(static snapshot => snapshot.RecordedAtUtc)
            .ThenBy(static snapshot => snapshot.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(static row => RequestsAccess.Record(row))];
    }
}
