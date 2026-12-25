using System.Globalization;
using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Modules.Compliance.Auditing;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// <c>Audit</c> in <c>compl.AuditEntry</c> (part 33i-1e-2a; 08 §4.10: "Procede la parte que identifica al titular"): the entries of the audit log of the
/// tenant where the titular acted (<c>ActorUserId</c> is a user of theirs) and those about them (the entity of every action on a worker is the worker,
/// <c>Employee</c>, BLK-F1-003 part 3c-3b), in the order of the log (<c>seq</c>). Of each, only what is theirs (<see cref="ComplianceAccess"/>).
/// </summary>
/// <remarks>
/// The log is append-only and chained (05 §5.2): no measure of the titular touches it. Its cancellation is improper during its retention of security (08
/// §4.10), its rectification does not apply, the dissociation of the worker keeps its pseudonymous rows, and only <c>retention.usp_PurgeAuditOlderThan</c>
/// deletes it after R-AUD (06 §8), through the privileged path of part 33g-1.
/// </remarks>
internal sealed class AuditEntryHandler(ComplianceDbContext context, IEmployeeAccounts accounts) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Audit;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.AuditEntry");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.SecurityAndIntegrity);

    /// <summary>The cancellation is improper during the retention of security of the log (08 §4.10): nothing is erased, so no legal hold is asked.</summary>
    public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.SecurityAndIntegrity));
    }

    /// <summary>
    /// The dissociation keeps the pseudonymous entries and touches nothing; the deletion after R-AUD is of <c>retention.usp_PurgeAuditOlderThan</c> (part
    /// 33g-1) and the block by term of BLK-F2-001: both fail closed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The measure blocks or deletes.</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => Task.FromResult(PersonalDataResult.Of([])),
            RetentionMeasure.Block => throw BlockByTermPending(Store),
            _ => throw PrivilegedPathPending(Store, context.Measure),
        };
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        List<Guid?> actors = [.. (await UsersAsync(subject, accounts, cancellationToken).ConfigureAwait(false)).Select(static user => (Guid?)user.Value)];
        var worker = subject.Employee?.Value.ToString("D", CultureInfo.InvariantCulture);
        var rows = await Context.AuditEntries.AsNoTracking()
            .Where(row => actors.Contains(row.ActorUserId)
                || (worker != null && row.EntityType == ListAuditEntriesHandler.WorkerEntity && row.EntityId == worker))
            .OrderBy(static row => row.Seq)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return
        [
            .. rows.Select(row => ComplianceAccess.Record(
                row,
                titularActed: row.ActorUserId is not null && actors.Contains(row.ActorUserId),
                aboutTitular: worker is not null && row.EntityType == ListAuditEntriesHandler.WorkerEntity && row.EntityId == worker)),
        ];
    }
}

/// <summary>
/// <c>Network</c> in <c>compl.AuditEntryNetwork</c> (part 33i-1e-2a; 08 §4.10, "Evidencia de verificación: coordenadas e IP": access "Procede"): the IP
/// and the user agent of the entries of the audit log where the titular acted, in the order of the log. The network of an entry where someone else acted
/// is that person's, never the titular's, even when the entry is about the titular.
/// </summary>
/// <remarks>
/// <para>
/// The table is suppressible (06 §5.1): the application only inserts it, and only the retention deletes it, after a year (R-IP). Its rows are the network
/// of the audit and security log, not the evidence of the verification of a punch: 08 §4.10 keeps "Bitácoras de auditoría y seguridad" apart, and their
/// cancellation is improper during their retention of security. Resolution of the owner of 2026-12-25 on #525 (open question 115): a generic resolution
/// <c>Network/Suppress</c> does not authorize erasing them before their year, so the cancellation does not apply (<see cref="PersonalDataGround.SecurityAndIntegrity"/>,
/// as <c>time.RejectedSubmission</c> and the logs) and the network of the punches (<c>time.PunchNetwork</c>) is still suppressed in the same operation by
/// its own handler. The signed boundary of the store, <c>retention.usp_SuppressAuditEntryNetworks</c>, refuses every call too (52002), whatever the
/// resolution, and its certificate holds no <c>DELETE</c>: the refusal is in SQL, not only here. A dispute of a punch never extends to this network.
/// </para>
/// <para>
/// The entry is never touched: it is append-only and chained (<c>jornada-audit/v1</c>) and keeps its commitment of the IP, which is what its hash covers;
/// the chain, the anchoring and <c>jornada-verify</c> do not change.
/// </para>
/// <para>
/// The retention by term fails closed, dry run included (resolutions of the owner of 2026-12-24 and 2026-12-25, open questions 112 and 117): the database
/// has no verifiable retention policy to bound its cutoff yet (BLK-F2-001), and the run, when enabled, starts from the rows of the network with an explicit
/// path for the actors without a worker, not from the worker of the actor.
/// </para>
/// </remarks>
internal sealed class AuditEntryNetworkHandler(ComplianceDbContext context, IEmployeeAccounts accounts) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Network;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.AuditEntryNetwork");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum);

    /// <summary>
    /// The early cancellation is improper during the retention of security of the audit log (08 §4.10; open question 115): nothing is erased, so no legal
    /// hold is asked, and the procedure is not called.
    /// </summary>
    public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.SecurityAndIntegrity));
    }

    /// <summary>
    /// The retention by term (06 §8, R-IP): <see cref="RetentionMeasure.Delete"/> by age, deferred until the database has the retention policy in force
    /// (BLK-F2-001); a run selects it by its age, never by people; the block of the term is of BLK-F2-001; 06 §8 deletes the row whole, so it is never
    /// dissociated. All of them fail closed and nothing is erased.
    /// </summary>
    /// <exception cref="InvalidOperationException">Always: no measure of retention runs here yet.</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        throw context.Measure switch
        {
            RetentionMeasure.Delete when context.Selection is RetentionSelection.RecordedBefore => new InvalidOperationException(
                $"The retention by term of {Store} waits for a verifiable retention policy in the database (06 ENT-RetentionPolicy, BLK-F2-001); nothing is erased."),
            RetentionMeasure.Delete => new InvalidOperationException($"{Store} has a fixed term (06 §8, R-IP): a run selects it by its age, never by people; nothing is erased."),
            RetentionMeasure.Block => BlockByTermPending(Store),
            _ => new InvalidOperationException($"06 §8 deletes {Store} whole; the measure {context.Measure} does not apply to it and nothing is erased."),
        };
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        List<Guid?> actors = [.. (await UsersAsync(subject, accounts, cancellationToken).ConfigureAwait(false)).Select(static user => (Guid?)user.Value)];
        if (actors.Count == 0)
        {
            return [];
        }

        var rows = await (
                from network in Context.AuditEntryNetworks.AsNoTracking()
                join entry in Context.AuditEntries on network.AuditEntryId equals entry.Id
                where actors.Contains(entry.ActorUserId)
                orderby entry.Seq
                select network)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ComplianceAccess.Record)];
    }
}

/// <summary>
/// <c>Audit</c> in <c>compl.LegalHold</c> (part 33i-1e-2a): the legal holds placed on the titular (<c>ScopeType = 'Employee'</c>), active or released, in
/// the order they were placed, each with its categories. Of each, that it exists, what and which period it freezes and when; never its case, its reason or
/// who placed or released it (<see cref="ComplianceAccess"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1e-2a): a hold is the record of a litigation or an inspection (D28; RF-AUT-008) and lives as long as the tenant (06 §8): no
/// measure of the titular erases it, its rectification does not apply (08 §4.10, the logs), and the retention by term of the worker does not reach it;
/// <c>retention.usp_PurgeTenant</c> deletes it with the tenant.
/// </remarks>
internal sealed class LegalHoldHandler(ComplianceDbContext context) : ComplianceStoreHandler(context)
{
    private static readonly string EmployeeScope = nameof(LegalHoldScopeType.Employee);

    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Audit;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.LegalHold");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.SecurityAndIntegrity);

    /// <summary>R-TEN: the term of the worker does not apply to the hold; the block by term is of BLK-F2-001.</summary>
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
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var holds = await Context.LegalHolds.AsNoTracking()
            .Where(row => row.ScopeType == EmployeeScope && row.ScopeId == worker.Value)
            .OrderBy(static row => row.PlacedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (holds.Count == 0)
        {
            return [];
        }

        var ids = holds.Select(static hold => hold.Id).ToList();
        var categories = (await Context.LegalHoldCategories.AsNoTracking()
                .Where(row => ids.Contains(row.LegalHoldId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToLookup(static row => row.LegalHoldId, static row => row.DataCategory);
        return [.. holds.Select(hold => ComplianceAccess.Record(hold, [.. categories[hold.Id]]))];
    }
}

/// <summary>
/// <c>Audit</c> in <c>compl.PurgeLogEntry</c> (part 33i-1e-2a; 08 §4.10 step 5, "IDs de auditoría y de purga"): what the retention and the ARCO requests
/// deleted, dissociated or kept of the titular, as entries that name them (<c>SubjectRef</c>) or that answer an ARCO request about them, in the order
/// they were written. An entry of a run that names nobody is about several people, so it is not delivered.
/// </summary>
/// <remarks>
/// The purge log is the evidence of every erasure (PRV-026: it is applied again after a restore): append-only, its rectification and its cancellation do
/// not apply during its retention of security (08 §4.10, the logs), the dissociation keeps its pseudonymous rows, and only the procedures of retention
/// delete it after R-AUD (06 §8), through the privileged path of part 33g-1.
/// </remarks>
internal sealed class PurgeLogEntryHandler(ComplianceDbContext context) : ComplianceStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Audit;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("compl.PurgeLogEntry");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.SecurityAndIntegrity);

    /// <summary>The cancellation is improper during the retention of security of the log (08 §4.10): nothing is erased, so no legal hold is asked.</summary>
    public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.SecurityAndIntegrity));
    }

    /// <summary>
    /// The dissociation keeps the pseudonymous entries and touches nothing; the deletion after R-AUD goes through the privileged path (part 33g-1) and the
    /// block by term is of BLK-F2-001: both fail closed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The measure blocks or deletes.</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => Task.FromResult(PersonalDataResult.Of([])),
            RetentionMeasure.Block => throw BlockByTermPending(Store),
            _ => throw PrivilegedPathPending(Store, context.Measure),
        };
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        Guid? titular = worker.Value;
        var requests = Context.ArcoRequests.Where(request => request.SubjectEmployeeId == worker).Select(static request => (Guid?)request.Id);
        var rows = await Context.PurgeLogEntries.AsNoTracking()
            .Where(row => row.SubjectRef == titular || (row.ArcoRequestId != null && requests.Contains(row.ArcoRequestId)))
            .OrderBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ComplianceAccess.Record)];
    }
}
