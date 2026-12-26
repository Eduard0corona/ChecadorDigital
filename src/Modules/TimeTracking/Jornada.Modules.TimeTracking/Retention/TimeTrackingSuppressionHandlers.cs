using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.TimeTracking.Retention;

/// <summary>
/// What the three stores of <c>Location</c> and <c>Network</c> of <c>time</c> share (BLK-F1-033 part 33g-1e): their suppression and their retention by
/// term erase rows through a signed procedure of <c>retention</c> (<see cref="SignedPunchSuppressionReader"/>), never through the context of the module.
/// </summary>
/// <remarks>
/// <para>
/// The procedure selects what it may erase (of the tenant; for a punch, one with its projection, not disputed, not under review and with no open
/// correction, D34) and authorizes the operation itself (the run in progress or the authorized resolution, 06 §8 condition 1). The handler asks
/// <c>IsHeld()</c> once per worker of those rows before anything is erased (D28) and reports what it keeps as <see cref="PersonalDataAction.HeldSkipped"/>;
/// the procedure erases exactly the rest, which must still be candidates. In a dry run nothing is erased. The pipeline writes the purge log and the
/// audit entry in the same transaction, through the signed writes of the retention host (parts 33g-1c and 33g-1d).
/// </para>
/// <para>
/// The answer of <c>IsHeld()</c> builds the plan, never the authorization (part 33g-1e2; resolution of the owner of 2026-12-24, open question 111): the
/// procedure evaluates the legal holds again itself, under the same lock and in the same transaction, with the rule of <c>LegalHolds.Covers</c>, and
/// refuses the whole call (52002) if any id it is given is of a held worker. The pipeline then rolls the operation back: nothing is erased or credited.
/// </para>
/// <para>
/// A run by term still fails closed (correction of review 1 of PR #522): it throws before calling anything, because the database has no verifiable
/// retention policy to bound its cutoff yet (BLK-F2-001), and the procedures refuse it with 52002 anyway, whoever calls them.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 33g-1e): the filter is asked with no days of the datum (<c>dataDays: null</c>), so any period of a hold of the worker keeps all their
/// rows of the category: it fails closed, as the notifications and the invitations (D28).
/// </para>
/// </remarks>
internal static class SignedSuppression
{
    /// <summary>Selects, asks the filter per worker, erases what is free (unless <paramref name="dryRun"/>) and reports both.</summary>
    /// <param name="reader">The calls of the procedures.</param>
    /// <param name="procedure">The procedure of the store.</param>
    /// <param name="store">The store, for the messages.</param>
    /// <param name="tenant">The tenant of the operation.</param>
    /// <param name="order">The run or the request that authorizes it.</param>
    /// <param name="titular">The titular of an ARCO request; null for a run, whose rows are of several people.</param>
    /// <param name="dryRun">Whether it only counts.</param>
    /// <param name="legalHolds">The filter of legal holds of the operation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">
    /// The procedure gave a row of another person than the titular: nothing is erased, the pipeline rolls the operation back.
    /// </exception>
    /// <exception cref="Microsoft.Data.SqlClient.SqlException">
    /// The procedure refused the erasing call (52002: an id is no longer a candidate, or a legal hold covers its worker): nothing is erased and the pipeline
    /// rolls the operation back.
    /// </exception>
    public static async Task<PersonalDataResult> RunAsync(
        SignedPunchSuppressionReader reader,
        SuppressionProcedure procedure,
        PersonalDataStore store,
        TenantId tenant,
        SuppressionOrder order,
        EmployeeId? titular,
        bool dryRun,
        ILegalHoldFilter legalHolds,
        CancellationToken cancellationToken)
    {
        var candidates = await reader.ListAsync(procedure, tenant, order, cancellationToken).ConfigureAwait(false);
        if (titular is { } owner && candidates.Any(candidate => candidate.Employee != owner))
        {
            throw new InvalidOperationException($"{store}: the procedure gave a row of another person than the titular of the request; nothing is erased.");
        }

        var free = new List<Guid>();
        var held = new List<(EmployeeId Worker, List<Guid> Ids)>();
        foreach (var worker in candidates.GroupBy(static candidate => candidate.Employee).OrderBy(static group => group.Key.Value))
        {
            // D28: IsHeld() before anything of the worker is erased.
            var verdict = await legalHolds.IsHeldAsync(PersonalDataSubject.Of(worker.Key), dataDays: null, cancellationToken).ConfigureAwait(false);
            if (verdict.IsHeld)
            {
                held.Add((worker.Key, [.. worker.Select(static candidate => candidate.Id)]));
            }
            else
            {
                free.AddRange(worker.Select(static candidate => candidate.Id));
            }
        }

        if (!dryRun && free.Count > 0)
        {
            // The procedure evaluates the legal holds again before it erases (part 33g-1e2) and refuses the whole call if one covers any of these ids; it
            // erases every id it is given or nothing (it checks that none is left before it answers).
            await reader.DeleteAsync(procedure, tenant, order, free, cancellationToken).ConfigureAwait(false);
        }

        List<PersonalDataOutcome> outcomes = [];
        if (free.Count > 0)
        {
            outcomes.Add(PersonalDataOutcome.Of(PersonalDataAction.Deleted, titular?.Value, free));
        }

        outcomes.AddRange(held.Select(static worker => PersonalDataOutcome.Of(PersonalDataAction.HeldSkipped, worker.Worker.Value, worker.Ids)));
        return PersonalDataResult.Of(outcomes);
    }

    /// <summary>
    /// The retention by term of a store of a fixed term (06 §8: R-GEO, R-IP): <see cref="RetentionMeasure.Delete"/> over what was recorded before the
    /// cutoff; the block of the term is of BLK-F2-001, and 06 §8 never dissociates these rows (it deletes them whole, D34).
    /// </summary>
    /// <remarks>
    /// It fails closed for now, dry run included (correction of review 1): the cutoff comes from the caller and the database has no verifiable policy to bound
    /// it with yet (06 ENT-RetentionPolicy, BLK-F2-001), so no run reaches the procedure, which refuses it with 52002 anyway.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Always: the retention by term is deferred, or the measure blocks or dissociates, or the selection is not by age.</exception>
    public static Task<PersonalDataResult> ExpireAsync(PersonalDataStore store, RetentionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Delete when context.Selection is RetentionSelection.RecordedBefore => throw TermDeferred(store),
            RetentionMeasure.Delete => throw new InvalidOperationException(
                $"{store} has a fixed term (06 §8): a run selects it by its age, never by people; nothing is erased."),
            RetentionMeasure.Block => throw TimeTrackingStoreHandler.BlockByTermPending(store),
            _ => throw new InvalidOperationException($"06 §8 deletes {store} whole; the measure {context.Measure} does not apply to it and nothing is erased."),
        };
    }

    /// <summary>The retention by term, deferred until the database has the retention policy in force (BLK-F2-001): it fails closed.</summary>
    internal static InvalidOperationException TermDeferred(PersonalDataStore store) => new(
        $"The retention by term of {store} waits for a verifiable retention policy in the database (06 ENT-RetentionPolicy, BLK-F2-001); nothing is erased.");
}

/// <summary>
/// <c>Location</c> in <c>time.PunchLocation</c> (06 ENT-PunchLocation, D34; part 33g-1e): the location of each punch of the worker, in the order it was
/// captured, with its coordinates decrypted (<see cref="TimeTrackingAccess.Record(PunchLocation, string?)"/>).
/// </summary>
/// <remarks>
/// The suppression of the titular (08 §4.10: "Procede salvo disputa o legal hold") and the deletion of R-GEO (90 days, D34) are to delete the row through
/// <c>retention.usp_SuppressPunchLocations</c> (<see cref="SignedSuppression"/>; the deletion by term fails closed until BLK-F2-001), skipping the disputed punches, those under review or with an open correction
/// and what is held. The punch keeps its commitment, the result of the geofence, the distance at 100 m and the municipality (append-only); with the salt gone
/// the commitment is irreversible. The coordinates are a datum the device captured: rectifying them does not apply.
/// </remarks>
internal sealed class PunchLocationHandler(TimeTrackingDbContext context, IFieldEncryptor encryptor, SignedPunchSuppressionReader suppression)
    : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Location;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchLocation");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum);

    /// <inheritdoc />
    public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Subject.Employee is { } worker
            ? SignedSuppression.RunAsync(
                suppression,
                SuppressionProcedure.PunchLocations,
                Store,
                context.Tenant,
                new SuppressionOrder.OfRequest(context.ArcoRequestId),
                worker,
                context.DryRun,
                context.LegalHolds,
                cancellationToken)
            : Task.FromResult(PersonalDataResult.Of([]));
    }

    /// <inheritdoc />
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken) =>
        SignedSuppression.ExpireAsync(Store, context);

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await (
                from location in Context.PunchLocations.AsNoTracking()
                join punch in Context.Punches on location.PunchId equals punch.Id
                where punch.EmployeeId == worker
                orderby location.CapturedAtUtc, location.PunchId
                select location)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var records = new List<PersonalDataRecord>(rows.Count);
        foreach (var row in rows)
        {
            var coordinates = row.CoordinatesCipher is { } cipher
                ? await encryptor.DecryptAsync(PunchLocations.CoordinatesColumn, row.PunchId, cipher, cancellationToken).ConfigureAwait(false)
                : null;
            records.Add(TimeTrackingAccess.Record(row, coordinates));
        }

        return records;
    }
}

/// <summary>
/// <c>Network</c> in <c>time.PunchNetwork</c> (06 ENT-PunchNetwork, 05 §7.6; part 33g-1e): the address and the user agent of each web punch of the worker,
/// in the order it was received.
/// </summary>
/// <remarks>
/// The suppression of the titular (08 §4.10: "Procede salvo disputa o legal hold") and the deletion of R-IP (a year) are to delete the row through
/// <c>retention.usp_SuppressPunchNetworks</c> (<see cref="SignedSuppression"/>; the deletion by term fails closed until BLK-F2-001). <c>SUPUESTO</c> (part 33g-1e): the network follows the rule of the
/// location, the most conservative: the disputed punches, those under review or with an open correction are skipped too. The punch keeps its commitment;
/// with the salt gone it is irreversible. The address is a datum the server captured: rectifying it does not apply.
/// </remarks>
internal sealed class PunchNetworkHandler(TimeTrackingDbContext context, SignedPunchSuppressionReader suppression) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Network;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchNetwork");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum);

    /// <inheritdoc />
    public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Subject.Employee is { } worker
            ? SignedSuppression.RunAsync(
                suppression,
                SuppressionProcedure.PunchNetworks,
                Store,
                context.Tenant,
                new SuppressionOrder.OfRequest(context.ArcoRequestId),
                worker,
                context.DryRun,
                context.LegalHolds,
                cancellationToken)
            : Task.FromResult(PersonalDataResult.Of([]));
    }

    /// <inheritdoc />
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken) =>
        SignedSuppression.ExpireAsync(Store, context);

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await (
                from network in Context.PunchNetworks.AsNoTracking()
                join punch in Context.Punches on network.PunchId equals punch.Id
                where punch.EmployeeId == worker
                orderby network.CapturedAtUtc, network.PunchId
                select network)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}

/// <summary>
/// <c>Network</c> in <c>time.RejectedSubmission</c> (06 ENT-RejectedSubmission and §8, "IP"; part 33g-1e): the submissions rejected that claimed to be of
/// the worker, in the order they were received.
/// </summary>
/// <remarks>
/// <para>
/// A log of security, append-only with the deletion of retention (06 §5.1): after a year (R-IP) <c>retention.usp_DeleteRejectedSubmissions</c> is to
/// delete the rows of the run with <c>Jornada.PurgeMode = 'Retention'</c>, skipping what is held. Today the retention by term fails closed here and in the
/// procedure (<see cref="SignedSuppression.TermDeferred"/>; BLK-F2-001).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 33g-1e): the cancellation of the titular does not apply during that year: it is a log of security (08 §4.10, the logs of audit and
/// security), and erasing it would erase the evidence of an attempt against the worker; the year of R-IP erases it. Rectifying it does not apply either. A
/// submission that names no worker cannot be asked to <c>IsHeld()</c>, so the procedure keeps it: the rule of the owner for it (open question 110 of the
/// note) is deferred with the retention by term to BLK-F2-001 (section 34 of the note).
/// </para>
/// </remarks>
internal sealed class RejectedSubmissionHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.Network;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.RejectedSubmission");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.SecurityAndIntegrity);

    /// <summary>The cancellation does not apply during the year of the log of security (<c>SUPUESTO</c> above): nothing is erased, so no legal hold is asked.</summary>
    public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.SecurityAndIntegrity));
    }

    /// <inheritdoc />
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken) =>
        SignedSuppression.ExpireAsync(Store, context);

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.RejectedSubmissions.AsNoTracking()
            .Where(row => row.ClaimedEmployeeId == worker)
            .OrderBy(static row => row.ReceivedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}
