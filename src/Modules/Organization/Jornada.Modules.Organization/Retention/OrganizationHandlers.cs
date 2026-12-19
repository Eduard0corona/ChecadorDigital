using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Organization.Retention;

/// <summary>
/// <c>TimeRecord</c> in <c>org.Employee</c>: the identification of the worker (§2; 08 §3 D01), with CURP, RFC and NSS in the clear for their titular. The
/// contact is <c>Account</c> (<see cref="EmployeeContactHandler"/>); the blind indexes are never delivered.
/// </summary>
/// <remarks>
/// The dissociation of 06 §8 deletes these data (<c>retention.usp_DissociateEmployee</c>), which only the privileged path runs (part 33g-1, PR #48); until
/// then it fails closed.
/// </remarks>
internal sealed class EmployeeIdentificationHandler(OrganizationDbContext context, IFieldEncryptor encryptor) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.Employee");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The measure dissociates (part 33g-1), blocks (BLK-F2-001) or deletes (R-LAB never deletes).</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure == RetentionMeasure.Dissociate ? throw PrivilegedPathPending(Store, context.Measure) : base.ExpireAsync(context, cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker
            || await Context.Employees.AsNoTracking().SingleOrDefaultAsync(row => row.Id == worker, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return [];
        }

        var curp = await EmployeeData.RevealAsync(encryptor, EmployeeVocabulary.CurpColumn, employee.Id, employee.CurpCipher, cancellationToken).ConfigureAwait(false);
        var rfc = await EmployeeData.RevealAsync(encryptor, EmployeeVocabulary.RfcColumn, employee.Id, employee.RfcCipher, cancellationToken).ConfigureAwait(false);
        var nss = await EmployeeData.RevealAsync(encryptor, EmployeeVocabulary.NssColumn, employee.Id, employee.NssCipher, cancellationToken).ConfigureAwait(false);
        return [OrganizationAccess.Identification(employee, curp, rfc, nss)];
    }
}

/// <summary>
/// <c>Account</c> in <c>org.Employee</c>: the contact of the worker (§2; 08 §3 D02) and whether they mark only at a kiosk (RF-ADM-006 CA1), as their
/// account uses them.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1c-1): the contact goes with the account (06 §8, R-CTA) and the ARCO matrix never suppresses it by resolution (cancellation of
/// <c>Account</c>: not admissible with the relation in force, a block after it). Erasing it by term needs the dissociation of the worker
/// (<c>CK_Employee_Channel</c>: without contact, only the kiosk or dissociated), which only the privileged path runs (part 33g-1, PR #48): every measure
/// fails closed until then.
/// </remarks>
internal sealed class EmployeeContactHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Account;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.Employee");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Always: the contact is erased with the dissociation of the worker (part 33g-1).</exception>
    public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        throw PrivilegedPathPending(Store, RetentionMeasure.Dissociate);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Always: the block by term is of BLK-F2-001 and the erasure of the contact of part 33g-1.</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        throw context.Measure == RetentionMeasure.Block ? BlockByTermPending(Store) : PrivilegedPathPending(Store, context.Measure);
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.Employees.AsNoTracking().Where(row => row.Id == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Contact)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>org.Employment</c>: the labour relations of the worker with each employer, with their number of employee.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1c-1; <c>PREGUNTA ABIERTA</c> 38 of the note of BLK-F1-033): the number of employee identifies the worker (08 §3 D01), so the
/// dissociation of 06 §8 goes through the privileged path with that of <c>org.Employee</c> instead of keeping the row as it is; it fails closed until then.
/// </remarks>
internal sealed class EmploymentHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.Employment");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The measure dissociates (part 33g-1), blocks (BLK-F2-001) or deletes (R-LAB never deletes).</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure == RetentionMeasure.Dissociate ? throw PrivilegedPathPending(Store, context.Measure) : base.ExpireAsync(context, cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.Employments.AsNoTracking().Where(row => row.EmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Record)];
    }
}

/// <summary><c>TimeRecord</c> in <c>org.EmployeeAssignment</c>: the adscriptions of the worker (work site, department and position), with their validity.</summary>
internal sealed class EmployeeAssignmentHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.EmployeeAssignment");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.EmployeeAssignments.AsNoTracking().Where(row => row.EmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>org.ManagerAssignment</c>: the direct managers of the worker, each by their id only, with its validity.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1c-1; <c>PREGUNTA ABIERTA</c> 39 of the note of BLK-F1-033): the rows where the titular is the manager are the adscription of
/// their subordinates, data of other people: they are not delivered.
/// </remarks>
internal sealed class ManagerAssignmentHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.ManagerAssignment");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.ManagerAssignments.AsNoTracking().Where(row => row.EmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>org.ManagerClosure</c>: the chain of managers above the worker (the closure of the assignments), each by its id and its depth,
/// as <c>{ancestor}</c>. The rows where the titular is the ancestor are of their subordinates, and are not delivered (<see cref="ManagerAssignmentHandler"/>).
/// </summary>
internal sealed class ManagerClosureHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.ManagerClosure");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.ManagerClosures.AsNoTracking().Where(row => row.DescendantEmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Record)];
    }
}

/// <summary><c>TimeRecord</c> in <c>org.TeamMembership</c>: the teams of the worker, each by its id, with its validity, as <c>{team}/{validFrom}</c>.</summary>
internal sealed class TeamMembershipHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.TeamMembership");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.TeamMemberships.AsNoTracking().Where(row => row.EmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>org.Team</c>: the teams the worker leads (<c>LeaderEmployeeId</c>), each by its id and its status. <c>SUPUESTO</c> (part
/// 33i-1c-1): the name of the team is the structure of the tenant, not a datum of the leader, and is not delivered.
/// </summary>
internal sealed class TeamLeaderHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.Team");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.Teams.AsNoTracking().Where(row => row.LeaderEmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Leader)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>org.WorkSite</c>: the work sites the worker is responsible for (<c>ResponsibleEmployeeId</c>), each by its id and its status;
/// the rest of the work site is the structure of the tenant (as <see cref="TeamLeaderHandler"/>).
/// </summary>
internal sealed class WorkSiteResponsibleHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.WorkSite");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.WorkSites.AsNoTracking().Where(row => row.ResponsibleEmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Responsible)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>org.RoleAssignment</c>: the roles of the user of the titular (the user given, and that of the account of their worker in the
/// tenant, whatever its status), with their scope and validity. Who granted or revoked each one is <see cref="DataCategory.Audit"/> (§2).
/// </summary>
internal sealed class RoleAssignmentHandler(OrganizationDbContext context, IEmployeeAccounts accounts) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.RoleAssignment");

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

        var records = new List<PersonalDataRecord>();
        foreach (var each in users)
        {
            var rows = await Context.RoleAssignments.AsNoTracking().Where(row => row.UserId == each).ToListAsync(cancellationToken).ConfigureAwait(false);
            records.AddRange(rows.Select(OrganizationAccess.Record));
        }

        return records;
    }
}

/// <summary><c>TimeRecord</c> in <c>org.PolicyGroupMembership</c>: the groups of policies of the worker, with their validity, as <c>{group}/{validFrom}</c>.</summary>
internal sealed class PolicyGroupMembershipHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.PolicyGroupMembership");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.PolicyGroupMemberships.AsNoTracking().Where(row => row.EmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>org.PolicyValue</c>: the values of a policy set for the worker alone (<c>ScopeType = 'Employee'</c>), with their validity; the
/// values of the other levels are the configuration of the tenant.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1c-1; <c>PREGUNTA ABIERTA</c> 40 of the note of BLK-F1-033): the reason of the change is a free text that whoever configured
/// the value wrote, which may name other people; it is withheld, and the record says so (<c>changeReasonWithheld</c>). The row is
/// <c>ContentImmutable</c>, so its dissociation goes through the privileged path (part 33g-1) and fails closed until then.
/// </remarks>
internal sealed class PolicyValueHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    private static readonly string EmployeeScope = nameof(PolicyScopeType.Employee);

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.PolicyValue");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The measure dissociates (part 33g-1), blocks (BLK-F2-001) or deletes (R-LAB never deletes).</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure == RetentionMeasure.Dissociate ? throw PrivilegedPathPending(Store, context.Measure) : base.ExpireAsync(context, cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.PolicyValues.AsNoTracking()
            .Where(row => row.ScopeType == EmployeeScope && row.ScopeId == worker)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Record)];
    }
}

/// <summary>
/// <c>Account</c> in <c>org.Invitation</c>: the invitations to activate the account of the worker (06 ENT-Invitation), with their channel, status and
/// instants. The activation code is never delivered, not even its id.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1c-1): 06 §8 deletes the account and what goes with it 90 days after it ends (R-CTA). An invitation is a row of the
/// application (<c>Mutable</c>), so its suppression by term (<see cref="RetentionSelection.OfSubjects"/>, whose people the job of BLK-F2-001 chooses) and by
/// resolution are the same code: it asks the filter of legal holds once per worker, with no days of their own (an invitation has none: any period of a
/// hold covers it, D28), skips what is held, and deletes the rest inside the transaction of the pipeline. A selection by age does not apply (R-CTA counts
/// from the end of the account, not from the invitation), nor a block or a dissociation: they fail closed.
/// </remarks>
internal sealed class InvitationHandler(OrganizationDbContext context) : OrganizationStoreHandler(context)
{
    /// <summary>How many ids go in one statement: well below the 2,100 parameters of SQL Server.</summary>
    private const int Batch = 500;

    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Account;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("org.Invitation");

    /// <summary>The suppression of the titular (08 §4.10, <c>suprimir --scope identity</c>), skipping what a legal hold covers.</summary>
    public override async Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        return await EraseAsync([context.Subject], WorkerOf(context.Subject), context.DryRun, context.LegalHolds, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The retention by term of the people the job selects: the same deletion as <see cref="SuppressAsync"/>.</summary>
    /// <exception cref="InvalidOperationException">The measure is not a deletion of people.</exception>
    public override async Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Measure != RetentionMeasure.Delete)
        {
            throw context.Measure == RetentionMeasure.Block
                ? BlockByTermPending(Store)
                : new InvalidOperationException($"06 §8 (R-CTA) deletes {Store}; the measure {context.Measure} does not apply to it.");
        }

        if (context.Selection is not RetentionSelection.OfSubjects subjects)
        {
            throw new InvalidOperationException($"R-CTA counts from the end of the account: {Store} is selected by people, never by the age of the invitation.");
        }

        using var tenantScope = TenantScope.Begin(context.Tenant);
        return await EraseAsync(subjects.Subjects, subjectRef: null, context.DryRun, context.LegalHolds, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (WorkerOf(subject) is not { } worker)
        {
            return [];
        }

        var rows = await Context.Invitations.AsNoTracking().Where(row => row.EmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(OrganizationAccess.Record)];
    }

    /// <summary>
    /// Asks the filter once per worker (D28) before anything is erased; what is held is reported as <see cref="PersonalDataAction.HeldSkipped"/> and left
    /// untouched, the rest is deleted (or only counted, in a dry run).
    /// </summary>
    /// <exception cref="InvalidOperationException">Fewer or more invitations were deleted than selected: the pipeline rolls the operation back.</exception>
    private async Task<PersonalDataResult> EraseAsync(
        IReadOnlyList<PersonalDataSubject> subjects, Guid? subjectRef, bool dryRun, ILegalHoldFilter legalHolds, CancellationToken cancellationToken)
    {
        var free = new List<Guid>();
        var held = new List<Guid>();
        foreach (var subject in subjects.DistinctBy(WorkerOf).OrderBy(WorkerOf))
        {
            if (WorkerOf(subject) is not { } worker)
            {
                continue;
            }

            var invitations = await Context.Invitations.AsNoTracking()
                .Where(row => row.EmployeeId == worker)
                .Select(static row => row.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (invitations.Count == 0)
            {
                continue;
            }

            var verdict = await legalHolds.IsHeldAsync(PersonalDataSubject.Of(EmployeeId.From(worker)), dataDays: null, cancellationToken).ConfigureAwait(false);
            (verdict.IsHeld ? held : free).AddRange(invitations);
        }

        if (!dryRun && free.Count > 0)
        {
            var deleted = 0;
            foreach (var batch in free.Chunk(Batch))
            {
                deleted += await Context.Invitations.Where(row => batch.Contains(row.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            }

            if (deleted != free.Count)
            {
                throw new InvalidOperationException(
                    $"{Store}: {deleted} invitations were deleted where {free.Count} were selected; the pipeline rolls the operation back and it may be retried.");
            }
        }

        List<PersonalDataOutcome> outcomes = [];
        if (free.Count > 0)
        {
            outcomes.Add(PersonalDataOutcome.Of(PersonalDataAction.Deleted, subjectRef, free));
        }

        if (held.Count > 0)
        {
            outcomes.Add(PersonalDataOutcome.Of(PersonalDataAction.HeldSkipped, subjectRef, held));
        }

        return PersonalDataResult.Of(outcomes);
    }
}
