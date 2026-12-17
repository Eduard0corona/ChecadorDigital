using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>Releases a legal hold with a reason, on the version the caller read (07: <c>POST /legal-holds/{id}/release</c>, "ADM — reauth"; D28).</summary>
/// <param name="Author">Who releases it.</param>
/// <param name="LegalHoldId">The hold.</param>
/// <param name="IfMatch">The <c>ETag</c> of the hold that was read.</param>
/// <param name="Draft">The reason.</param>
internal sealed record ReleaseLegalHoldCommand(UserId Author, Guid LegalHoldId, string? IfMatch, ReleaseLegalHoldDraft Draft) : ICommand<LegalHoldView>;

internal sealed class ReleaseLegalHoldValidator : IValidator<ReleaseLegalHoldCommand>
{
    public IReadOnlyList<Error> Validate(ReleaseLegalHoldCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return LegalHoldRules.ReleaseErrors(instance.Draft);
    }
}

/// <summary>
/// Under the lock of the legal holds of the tenant (<see cref="RetentionLocks"/>), so that a suppression either finished while the hold froze its data or
/// starts after the release: reads the hold (404 when it is not of the tenant), refuses a hold released already (409 <c>InvalidStateTransition</c>,
/// whatever version is sent: a hold is never released twice nor goes back to active) and a version that is not the one read (412), lets
/// <see cref="LegalHolds.DecideRelease"/> decide, and writes only the columns of 06 §9 that may change (<c>Status</c>, the release and the
/// <c>Updated…</c> columns; the trigger of the content-immutable table refuses any other). Then <see cref="LegalHoldReleasedV1"/> through the outbox and,
/// last, the audit log, with the reason only as its digest.
/// </summary>
internal sealed class ReleaseLegalHoldHandler(
    ComplianceDbContext context,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider) : ICommandHandler<ReleaseLegalHoldCommand, LegalHoldView>
{
    public async Task<Result<LegalHoldView>> Handle(ReleaseLegalHoldCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A legal hold is of one tenant: a command runs with its tenant in scope.");
        if (!await RetentionLocks.AcquireAsync(context, tenant, cancellationToken).ConfigureAwait(false))
        {
            return RetentionLocks.Busy();
        }

        var record = await context.LegalHolds.SingleOrDefaultAsync(row => row.Id == command.LegalHoldId, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return LegalHoldRules.NotFound();
        }

        var categories = await context.LegalHoldCategories.AsNoTracking()
            .Where(row => row.LegalHoldId == record.Id)
            .Select(static row => row.DataCategory)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var hold = LegalHoldRules.Domain(record, categories);
        var now = LegalHoldRules.Milliseconds(timeProvider.GetUtcNow());
        var reason = LegalHoldRules.Text(command.Draft.Reason);
        switch (LegalHolds.DecideRelease(hold, Instant.FromDateTimeOffset(now), reason))
        {
            case LegalHoldRefusal.AlreadyReleased:
                return LegalHoldRules.AlreadyReleased();
            case LegalHoldRefusal.BeforePlacement:
                return LegalHoldRules.BeforePlacement();
            case LegalHoldRefusal.ReasonMissing:
                return LegalHoldRules.ErrorOf(LegalHoldProblem.ReasonMissing);
            case LegalHoldRefusal.ReasonTooLong:
                return LegalHoldRules.ErrorOf(LegalHoldProblem.ReasonTooLong);
        }

        if (LegalHoldRules.Expect(record, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var released = LegalHolds.Release(hold, command.Author, Instant.FromDateTimeOffset(now), reason);
        record.Status = released.Status.ToString();
        record.ReleasedByUserId = released.Release!.By;
        record.ReleasedAtUtc = now.UtcDateTime;
        record.ReleaseReason = released.Release.Reason;
        record.UpdatedAtUtc = now.UtcDateTime;
        record.UpdatedByUserId = command.Author;
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return LegalHoldRules.Stale();
        }

        outbox.Add(new LegalHoldReleasedV1(record.Id, LegalHoldRules.Code(hold.Scope.Type), record.ScopeId));
        await audit.RecordAsync(
            new AuditRecord(LegalHoldRules.LegalHoldReleased, LegalHoldRules.Entity, record.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("status", JsonValue.Create(nameof(LegalHoldStatus.Active)), JsonValue.Create(record.Status)),
                    AuditChange.Personal("releaseReason", null, record.ReleaseReason),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return LegalHoldRules.View(record, categories);
    }
}
