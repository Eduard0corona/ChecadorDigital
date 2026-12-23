using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Reporting.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Reporting.Retention;

/// <summary>
/// The contract of BLK-F1-033 (§2; part 33c-1) over <c>rep.DailyEmployeeFact</c> (part 33i-1d-1): <c>TimeRecord</c>, the days of the worker as the facts of
/// the reports keep them. The pipeline of Compliance and the package <c>jornada-arco-access/v1</c> call it, in the scope of the tenant of the operation,
/// under the row-level security of <c>rep</c>, through the context of the module enlisted in the connection and the transaction of the unit of work of the
/// scope (rule R10).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (§2 of the note of BLK-F1-033; part 33i-1d-1): a fact is a projection of the record of the workday (06 §5.1; 06 §3.11: "nunca tiene
/// valor probatorio propio"), labour data of the worker by association (R-LAB), so its category is the one of its origin, <see cref="DataCategory.TimeRecord"/>,
/// and its titular is the worker (<see cref="PersonalDataSubject.Employee"/>): a subject given only by a user finds nothing here, and nothing is read for it.
/// </para>
/// <para>
/// 08 §4.10, "Agregados de reportes (hechos diarios)": the access delivers them as part of the access (<see cref="ReportingAccess"/>); they are recalculated
/// after a correction; and they are recalculated or dissociated when what makes them is suppressed, on the ground of their origin. The record of the
/// workday is never suppressed (LFT art. 804), so neither are they; the dissociation of the term keeps the pseudonymous rows (06 §8, R-LAB). Nothing here
/// writes, so no legal hold is asked (D28).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (§4, <c>SUPUESTO</c> 11): the block of an ARCO resolution only records the resolution; the state <c>Blocked</c> comes with the term from
/// the retention job of BLK-F2-001, so a retention by term that blocks fails closed until then.
/// </para>
/// </remarks>
internal sealed class DailyEmployeeFactHandler(ReportingDbContext context) : IPersonalDataHandler
{
    /// <inheritdoc />
    public DataCategory Category => DataCategory.TimeRecord;

    /// <inheritdoc />
    public PersonalDataStore Store { get; } = PersonalDataStore.Table("rep.DailyEmployeeFact");

    /// <summary>08 §4.10: the facts are recalculated after a correction of the record (D14, PRV-019); no fact is ever edited by hand.</summary>
    public PersonalDataRectification Rectification => PersonalDataRectification.ByCorrectionEvent;

    /// <summary>The access of the titular: their days, delivered (counted with their digest). Holds do not apply.</summary>
    public async Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var records = await RecordsOfAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        return Delivered(context.Subject, records);
    }

    /// <summary>The access of the titular with their data: the same days, each written to <paramref name="delivery"/>. A read only.</summary>
    public async Task<PersonalDataResult> DeliverAsync(PersonalDataContext context, IPersonalDataDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(delivery);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var records = await RecordsOfAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        foreach (var record in records)
        {
            delivery.Write(record);
        }

        return Delivered(context.Subject, records);
    }

    /// <summary>The block of an ARCO resolution: only the resolution is recorded (§4, <c>SUPUESTO</c> 11); nothing of the store changes.</summary>
    public Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.Of([]));
    }

    /// <summary>
    /// The suppression of the titular does not apply: the law keeps the record of the workday the facts derive from (LFT art. 804; 08 §4.10, "Igual que el
    /// dato de origen"). Nothing is erased, so no legal hold is asked.
    /// </summary>
    public Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation));
    }

    /// <summary>
    /// The retention by term (06 §8, R-LAB): the dissociation keeps the pseudonymous facts, so it touches nothing; the block of the term is of BLK-F2-001 and
    /// R-LAB never deletes.
    /// </summary>
    /// <exception cref="InvalidOperationException">The measure blocks or deletes.</exception>
    public Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => Task.FromResult(PersonalDataResult.Of([])),
            RetentionMeasure.Block => throw new InvalidOperationException(
                $"The block by term of {Store} (DataLifecycleState = 'Blocked', past the active phase) comes with the retention job of BLK-F2-001; nothing is blocked."),
            _ => throw new InvalidOperationException($"06 §8 (R-LAB) dissociates {Store}, it never deletes it; the measure {context.Measure} does not apply to it."),
        };
    }

    private async Task<IReadOnlyList<PersonalDataRecord>> RecordsOfAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var rows = await context.DailyEmployeeFacts.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.WorkdayDate)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ReportingAccess.Record)];
    }

    private static PersonalDataResult Delivered(PersonalDataSubject subject, IReadOnlyList<PersonalDataRecord> records) => records.Count == 0
        ? PersonalDataResult.Of([])
        : PersonalDataResult.Of(new PersonalDataOutcome(
            PersonalDataAction.Delivered, subject.Employee?.Value, records.Count, PersonalDataItems.Sha256(records.Select(static record => record.Id))));
}
