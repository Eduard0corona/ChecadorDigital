namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// The retention by term of one category of personal data in one store (05 §9.2, 06 §8; BLK-F1-033 §2, item 1): with what the pipeline selected from the
/// policy in force, it blocks, dissociates or deletes what expired. What <c>RetentionJob</c> walks (BLK-F2-001).
/// </summary>
/// <remarks>
/// A module never registers only this facet: it registers an <see cref="IPersonalDataHandler"/>, which extends it, so that there is no retention without
/// ARCO (§2, item 4; the gate of part 33c-2 reports it). The handler asks <see cref="RetentionContext.LegalHolds"/> for each candidate (or translates it
/// into its query) and skips what is held, reporting it as <see cref="PersonalDataAction.HeldSkipped"/> (06 ENT-LegalHold, D28); it never reads the
/// policy, takes the lock or writes the purge log or the audit log, which are the pipeline's.
/// </remarks>
public interface IRetentionHandler
{
    /// <summary>The category of the data it governs.</summary>
    DataCategory Category { get; }

    /// <summary>The store where that data lives.</summary>
    PersonalDataStore Store { get; }

    /// <summary>
    /// Applies <see cref="RetentionContext.Measure"/> to what <see cref="RetentionContext.Selection"/> selects in the store, skipping what a legal hold
    /// covers; in a dry run, only counts. Idempotent: what was already done is not done again (the pipeline may retry a run).
    /// </summary>
    /// <param name="context">The tenant, the run, the measure, the selection, the dry run and the filter of legal holds.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken);
}

/// <summary>
/// The complete contract of one category of personal data in one store (D56; BLK-F1-033 §2, item 2): the retention by term and the operations that a
/// titular asks for and an authorized ARCO resolution orders. An operation that does not apply to the category returns
/// <see cref="PersonalDataResult.NotApplicable"/> with its ground of 08 §4.10 instead of being omitted.
/// </summary>
/// <remarks>
/// <para>
/// The pipeline of Compliance is the only entry to these operations (§2, item 3): the suppression by term and the suppression by resolution run the same
/// code of the module (§2, item 4 (b)). The access has two faces (part 33i-1a): <see cref="AccessAsync"/> reports what would be delivered (a dry run, the
/// counts of the tool), and <see cref="DeliverAsync"/> delivers it, writing each item with its fields to the package of the export engine of Reporting
/// (<see cref="IArcoAccessPackages"/>); the pipeline refuses a delivery whose items do not match its outcome.
/// </para>
/// <para>
/// Every operation, <see cref="IRetentionHandler.ExpireAsync"/> included, reads and writes <b>only through the connection and the transaction of the unit
/// of work of its scope</b> (<c>UnitOfWorkConnection</c> of <c>Jornada.Infrastructure</c>, which the context of the module enlists): never a connection of
/// its own, a context made by a factory or another scope. The pipeline commits the suppression, its purge log and its audit entry together, and rolls all
/// of them back when a handler breaks the contract (D28); a write on another connection would survive that rollback, a deletion without its log. The
/// gate of BLK-F1-033 part 33c-2b (<c>Jornada.ArchitectureTests</c>, rule R10) refuses a handler that opens a connection or builds a context itself.
/// </para>
/// </remarks>
public interface IPersonalDataHandler : IRetentionHandler
{
    /// <summary>How its data is rectified: an event of correction, an edit with the audit log, or not at all with its ground.</summary>
    PersonalDataRectification Rectification { get; }

    /// <summary>The access of the titular (<c>jornada-admin arco acceso</c>): what of theirs the store holds, as <see cref="PersonalDataAction.Delivered"/>.</summary>
    /// <param name="context">The tenant, the request, the titular, the dry run and the filter of legal holds.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken);

    /// <summary>
    /// The access of the titular with their data (BLK-F1-033 part 33i-1a): writes to <paramref name="delivery"/> each item that <see cref="AccessAsync"/>
    /// reports, by the same id, with the fields of the titular it holds, and returns the same result. A read only: it writes nothing to the store, and
    /// legal holds do not apply (a hold keeps data from being erased, never from its titular). It writes no field that would name or describe another
    /// person (08 §4.10, "sin datos de terceros"): such an item is delivered without that field, and says so.
    /// </summary>
    /// <param name="context">The tenant, the request, the titular, never a dry run, and the filter of legal holds.</param>
    /// <param name="delivery">Where the items are written.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task<PersonalDataResult> DeliverAsync(PersonalDataContext context, IPersonalDataDelivery delivery, CancellationToken cancellationToken);

    /// <summary>The block of the data of the titular (<c>jornada-admin arco bloquear</c>; PRV-020): kept only for the obligation, out of every ordinary use.</summary>
    /// <param name="context">The tenant, the request, the titular, the dry run and the filter of legal holds.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken);

    /// <summary>
    /// The suppression or dissociation of the data of the titular (<c>jornada-admin arco suprimir</c>), as 06 §8 says for the category, skipping what a
    /// legal hold covers (D28).
    /// </summary>
    /// <param name="context">The tenant, the request, the titular, the dry run and the filter of legal holds.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken);
}
