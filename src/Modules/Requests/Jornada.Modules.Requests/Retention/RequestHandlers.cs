using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Requests.Retention;

/// <summary>
/// <c>Requests</c> in <c>req.Request</c> (part 33i-1e-4): the requests whose beneficiary is the worker (<c>EmployeeId</c>; RN-182..186), whoever filed
/// them, whatever their status, in the order they were submitted, without who filed, created or changed them when it was someone else, nor their route
/// (<see cref="RequestsAccess.Record(RequestRecord, IReadOnlyCollection{UserId})"/>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1e-4): the titular of a request is its beneficiary, as the titular of a step is the worker of its subject (part 33i-1e-2b),
/// whoever filed it (06 ENT-Request: <c>EmployeeId</c> "beneficiario", and <c>Origin</c> <c>Manager</c> or <c>Hr</c> when someone filed it for them); an
/// approver of a request of someone else is not its titular, as the approver of a step is not (the open question 93 of the note of BLK-F1-033).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1e-4): a request is mutable (06 §5.1, "Configuración y solicitudes"; its status, its level and its resolution change, each
/// change also an event) and holds no free text: its text is a note of <c>req.RequestNote</c>, which its own handler delivers. So it is kept as a step
/// (<see cref="PseudonymousRequestsStoreHandler"/>). A route that does not read as JSON makes the access fail closed, before anything is written.
/// </para>
/// </remarks>
internal sealed class RequestHandler(RequestsDbContext context, IEmployeeAccounts accounts) : PseudonymousRequestsStoreHandler(context, accounts)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("req.Request");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The route of a request of the worker does not read as JSON.</exception>
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(
        EmployeeId worker, IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
    {
        var rows = await Context.Requests.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.SubmittedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(row => RequestsAccess.Record(row, users))];
    }
}

/// <summary>
/// <c>Requests</c> in <c>req.RequestEvent</c> (part 33i-1e-4): the events of the requests whose beneficiary is the worker, of a person or of the system, in
/// the order they were recorded, without any user who is not the titular's, the manager whose delegate decided, nor what the act carries
/// (<see cref="RequestsAccess.Record(RequestEventRecord, IReadOnlyCollection{UserId})"/>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1e-4): the titular of an event is the beneficiary of its request, as the titular of an escalation is the worker of its step
/// (part 33i-1e-3). An approver who decided a request of someone else does not get that event as theirs; their act is in the audit log
/// (<see cref="DataCategory.Audit"/>, part 33i-1e-2a).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1e-4): an event is append-only (06 §5.1; <c>DENY UPDATE, DELETE</c> and its trigger) and its personal data are ids, with no
/// free text (its comment is a note of <c>req.RequestNote</c>): no operation changes it, and it is kept as the step
/// (<see cref="PseudonymousRequestsStoreHandler"/>). What an act carries that does not read as JSON makes the access fail closed.
/// </para>
/// </remarks>
internal sealed class RequestEventHandler(RequestsDbContext context, IEmployeeAccounts accounts) : PseudonymousRequestsStoreHandler(context, accounts)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("req.RequestEvent");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">What an event of a request of the worker carries does not read as JSON.</exception>
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(
        EmployeeId worker, IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
    {
        // Through the request and its tenant, as the foreign key of the event (FK_RequestEvent_Request); both sides under the filter of EF Core and the
        // row-level security of req.
        var rows = await (
                from requestEvent in Context.RequestEvents.AsNoTracking()
                join request in Context.Requests.AsNoTracking()
                    on new { requestEvent.TenantId, requestEvent.RequestId } equals new { request.TenantId, RequestId = request.Id }
                where request.EmployeeId == worker
                orderby requestEvent.RecordedAtUtc, requestEvent.Id
                select requestEvent)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(row => RequestsAccess.Record(row, users))];
    }
}
