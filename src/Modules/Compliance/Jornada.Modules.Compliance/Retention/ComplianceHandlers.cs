using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// <c>TimeRecord</c> in <c>compl.AgreementAcceptance</c>: the acts of the worker before the agreements of their employers, by any channel, in the order of
/// their record (06 §8 puts them in R-LAB). A new act rectifies them, never an edit (D15), and the original stays in the chain.
/// </summary>
internal sealed class AgreementAcceptanceHandler(ComplianceDbContext context) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.TimeRecord;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.AgreementAcceptance");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification => PersonalDataRectification.ByCorrectionEvent;

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var rows = await Context.AgreementAcceptances.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.RecordedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ComplianceAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>compl.EmployeeAgreementStatus</c>: the standing of the worker before the agreement of each employer, a projection of their acts
/// (06 §5.1), so it follows them.
/// </summary>
internal sealed class EmployeeAgreementStatusHandler(ComplianceDbContext context) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.TimeRecord;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.EmployeeAgreementStatus");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification => PersonalDataRectification.ByCorrectionEvent;

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var rows = await Context.EmployeeAgreementStatuses.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.EmployerId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ComplianceAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>compl.ConsentEvent</c>: the consents of the worker, their revocations and the notices shown to them, in the order of their record
/// (06 §8 puts them in R-LAB). A new event rectifies them, never an edit.
/// </summary>
internal sealed class ConsentEventHandler(ComplianceDbContext context) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.TimeRecord;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.ConsentEvent");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification => PersonalDataRectification.ByCorrectionEvent;

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var rows = await Context.ConsentEvents.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.RecordedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ComplianceAccess.Record)];
    }
}

/// <summary>
/// <c>Account</c> in <c>compl.DpaAcceptance</c>: the data processing agreements the user of the titular accepted for the tenant (the user given, and that
/// of the account of their worker in the tenant, whatever its status); the acceptances of other people are not theirs.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1e-1): the acceptance is the evidence of PRV-001 and lives as long as the tenant (06 §8, R-TEN): it is never rectified (a new
/// version is accepted again), never suppressed, and the retention by term of the account does not reach it; <c>retention.usp_PurgeTenant</c> deletes it
/// with the tenant.
/// </remarks>
internal sealed class DpaAcceptanceHandler(ComplianceDbContext context, IEmployeeAccounts accounts) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Account;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.DpaAcceptance");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.LegalObligation);

    /// <summary>R-TEN: the term of the account does not apply to the evidence of the DPA; the block by term is of BLK-F2-001.</summary>
    /// <exception cref="InvalidOperationException">The measure blocks.</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure == RetentionMeasure.Block
            ? throw BlockByTermPending(Store)
            : Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation));
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        var users = new HashSet<UserId>();
        if (subject.User is { } user)
        {
            users.Add(user);
        }

        if (subject.Employee is { } employee && await accounts.FindUserAsync(employee, cancellationToken).ConfigureAwait(false) is { } account)
        {
            users.Add(account);
        }

        var rows = new List<DpaAcceptance>();
        foreach (var each in users)
        {
            rows.AddRange(await Context.DpaAcceptances.AsNoTracking().Where(row => row.AcceptedByUserId == each).ToListAsync(cancellationToken).ConfigureAwait(false));
        }

        return [.. rows.OrderBy(static row => row.RecordedAtUtc).ThenBy(static row => row.Id).Select(ComplianceAccess.Record)];
    }
}

/// <summary>
/// <c>Requests</c> in <c>compl.ArcoRequest</c>: the ARCO requests about the worker (<c>SubjectEmployeeId</c>), whatever their status, in the order of their
/// folio; a request a worker filed as the representative of someone else is that person's.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1e-1): its note and the reason of its extension are free text (06: <b>DP SUP</b>) that the dissociation of R-LAB clears in the
/// same act as the rest of the worker (06 §8: "notas borradas"); like the free texts of <c>sched</c> (§18), that goes through the privileged path of part
/// 33g-1 and fails closed until then.
/// </remarks>
internal sealed class ArcoRequestHandler(ComplianceDbContext context) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Requests;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.ArcoRequest");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.LegalObligation);

    /// <summary>The dissociation clears the note and the reason through the privileged path (part 33g-1); the block by term is of BLK-F2-001.</summary>
    /// <exception cref="InvalidOperationException">Always: no measure of retention runs here yet.</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        throw context.Measure switch
        {
            RetentionMeasure.Dissociate => PrivilegedPathPending(Store, context.Measure),
            RetentionMeasure.Block => BlockByTermPending(Store),
            _ => new InvalidOperationException($"06 §8 (R-LAB) dissociates {Store}, it never deletes it; the measure {context.Measure} does not apply to it."),
        };
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var rows = await Context.ArcoRequests.AsNoTracking()
            .Where(row => row.SubjectEmployeeId == worker)
            .OrderBy(static row => row.FolioNumber)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ComplianceAccess.Record)];
    }
}

/// <summary><c>Requests</c> in <c>compl.ArcoRequestEvent</c>: the acts of the life of the ARCO requests about the worker, in the order of their record.</summary>
internal sealed class ArcoRequestEventHandler(ComplianceDbContext context) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Requests;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.ArcoRequestEvent");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.LegalObligation);

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var requests = Context.ArcoRequests.Where(request => request.SubjectEmployeeId == worker).Select(static request => request.Id);
        var rows = await Context.ArcoRequestEvents.AsNoTracking()
            .Where(row => requests.Contains(row.ArcoRequestId))
            .OrderBy(static row => row.RecordedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ComplianceAccess.Record)];
    }
}

/// <summary><c>Requests</c> in <c>compl.ArcoResolution</c>: the authorized resolutions of the ARCO requests about the worker, by the id of their request.</summary>
internal sealed class ArcoResolutionHandler(ComplianceDbContext context) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Requests;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.ArcoResolution");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.LegalObligation);

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var requests = Context.ArcoRequests.Where(request => request.SubjectEmployeeId == worker).Select(static request => request.Id);
        var rows = await Context.ArcoResolutions.AsNoTracking()
            .Where(row => requests.Contains(row.ArcoRequestId))
            .OrderBy(static row => row.DecidedAtUtc)
            .ThenBy(static row => row.ArcoRequestId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ComplianceAccess.Record)];
    }
}

/// <summary>
/// <c>Requests</c> in <c>compl.ArcoCommandRun</c>: the runs of the measures of the ARCO requests about the worker, simulations included, in the order they
/// started: the evidence of how the resolution was executed (08 §4.10 step 5), which the response to the titular carries.
/// </summary>
internal sealed class ArcoCommandRunHandler(ComplianceDbContext context) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Requests;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.ArcoCommandRun");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.LegalObligation);

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var requests = Context.ArcoRequests.Where(request => request.SubjectEmployeeId == worker).Select(static request => request.Id);
        var rows = await Context.ArcoCommandRuns.AsNoTracking()
            .Where(row => requests.Contains(row.ArcoRequestId))
            .OrderBy(static row => row.StartedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ComplianceAccess.Record)];
    }
}
