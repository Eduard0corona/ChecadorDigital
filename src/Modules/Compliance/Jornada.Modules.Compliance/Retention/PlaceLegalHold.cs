using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>Places a legal hold (07: <c>POST /legal-holds</c>; D28, D56).</summary>
/// <param name="Author">Who places it.</param>
/// <param name="Scope">The reach of <c>LegalHold.Manage</c> of the caller, without the grants with a condition (<c>IScopeResolver</c>).</param>
/// <param name="Draft">The hold.</param>
internal sealed record PlaceLegalHoldCommand(UserId Author, EmployeeScope Scope, PlaceLegalHoldDraft Draft) : ICommand<LegalHoldView>;

internal sealed class PlaceLegalHoldValidator : IValidator<PlaceLegalHoldCommand>
{
    public IReadOnlyList<Error> Validate(PlaceLegalHoldCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return LegalHoldRules.Errors(instance.Draft);
    }
}

/// <summary>
/// Writes the hold, active, with its categories, in the transaction of the command and under the lock of the legal holds of the tenant
/// (<see cref="RetentionLocks"/>, the one the pipeline of personal data takes): a suppression of the tenant either finished before the hold or sees it.
/// Then the event <see cref="LegalHoldPlacedV1"/> through the outbox and, last, the audit log, where the case and the reason (free text that may name a
/// person) go only as their digests (06 §1 <b>DP</b>; SUPUESTO 8 of the note of BLK-F1-033).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33d): only who reaches the whole tenant with an unconditional grant places a hold (the administrator). HR holds
/// <c>LegalHold.Manage</c> only by an explicit grant, which <c>IScopeResolver</c> does not count, so it finds no subject (404), as the auditor without its
/// grant finds no employer in the export for the authority: it fails closed and says nothing of what exists. The subject must be of the tenant (404
/// otherwise, of another tenant included): Organization says so for a worker, a work site or an employer, and a hold of the tenant names its own.
/// </remarks>
internal sealed class PlaceLegalHoldHandler(
    ComplianceDbContext context,
    IOrganizationQueries organization,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider) : ICommandHandler<PlaceLegalHoldCommand, LegalHoldView>
{
    public async Task<Result<LegalHoldView>> Handle(PlaceLegalHoldCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A legal hold is of one tenant: a command runs with its tenant in scope.");
        if (!command.Scope.IsWholeTenant)
        {
            return LegalHoldRules.SubjectNotFound();
        }

        var draft = command.Draft;
        var type = LegalHoldRules.ScopeType(draft.ScopeType) ?? throw new InvalidOperationException("The validator admitted a hold without a known scope.");
        var subject = type == LegalHoldScopeType.Tenant ? draft.ScopeId ?? tenant.Value : draft.ScopeId!.Value;
        if (!await LegalHoldSubjects.ExistsAsync(organization, tenant, type, subject, cancellationToken).ConfigureAwait(false))
        {
            return LegalHoldRules.SubjectNotFound();
        }

        if (!await RetentionLocks.AcquireAsync(context, tenant, cancellationToken).ConfigureAwait(false))
        {
            return RetentionLocks.Busy();
        }

        var now = LegalHoldRules.Milliseconds(timeProvider.GetUtcNow());
        var hold = LegalHolds.Place(
            Guid.CreateVersion7(now),
            new LegalHoldDraft(
                new LegalHoldScope(
                    type,
                    subject,
                    draft.Categories!.Select(Enum.Parse<DataCategory>).ToHashSet(),
                    LegalHoldRules.Date(draft.PeriodFrom),
                    LegalHoldRules.Date(draft.PeriodTo)),
                LegalHoldRules.Text(draft.CaseReference),
                LegalHoldRules.Text(draft.Reason)),
            command.Author,
            Instant.FromDateTimeOffset(now));
        var categories = hold.Scope.Categories.Order().Select(static category => category.ToString()).ToList();
        var record = new LegalHoldRecord
        {
            Id = hold.Id,
            ScopeType = hold.Scope.Type.ToString(),
            ScopeId = hold.Scope.ScopeId,
            PeriodFrom = hold.Scope.PeriodFrom?.ToDateOnly(),
            PeriodTo = hold.Scope.PeriodTo?.ToDateOnly(),
            CaseReference = hold.CaseReference,
            Reason = hold.Reason,
            Status = hold.Status.ToString(),
            PlacedByUserId = hold.PlacedBy,
            PlacedAtUtc = now.UtcDateTime,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.LegalHolds.Add(record);
        context.LegalHoldCategories.AddRange(categories.Select(category => new LegalHoldCategory { LegalHoldId = hold.Id, DataCategory = category }));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(new LegalHoldPlacedV1(hold.Id, LegalHoldRules.Code(hold.Scope.Type), hold.Scope.ScopeId));
        await audit.RecordAsync(
            new AuditRecord(LegalHoldRules.LegalHoldPlaced, LegalHoldRules.Entity, hold.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("scopeType", null, JsonValue.Create(record.ScopeType)),
                    AuditChange.Plain("scopeId", null, JsonValue.Create(record.ScopeId.ToString("D"))),
                    AuditChange.Plain("categories", null, new JsonArray([.. categories.Select(static category => (JsonNode)JsonValue.Create(category))])),
                    AuditChange.Plain("periodFrom", null, Day(hold.Scope.PeriodFrom)),
                    AuditChange.Plain("periodTo", null, Day(hold.Scope.PeriodTo)),
                    AuditChange.Plain("status", null, JsonValue.Create(record.Status)),
                    AuditChange.Personal("caseReference", null, hold.CaseReference),
                    AuditChange.Personal("reason", null, hold.Reason),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return LegalHoldRules.View(record, categories);
    }

    private static JsonValue? Day(LocalDate? day) =>
        day is { } value ? JsonValue.Create(value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)) : null;
}

/// <summary>Whether the subject of a hold is of the tenant in scope: the answer of Organization for a worker, a work site or an employer.</summary>
internal static class LegalHoldSubjects
{
    public static async ValueTask<bool> ExistsAsync(
        IOrganizationQueries organization, TenantId tenant, LegalHoldScopeType type, Guid subject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        if (subject == Guid.Empty)
        {
            return false;
        }

        return type switch
        {
            LegalHoldScopeType.Employee => await organization.EmployeeExistsAsync(EmployeeId.From(subject), cancellationToken).ConfigureAwait(false),
            LegalHoldScopeType.WorkSite => await organization.GetWorkSiteEmployersAsync(subject, cancellationToken).ConfigureAwait(false) is not null,
            LegalHoldScopeType.Employer => await organization.EmployerExistsAsync(subject, cancellationToken).ConfigureAwait(false),
            LegalHoldScopeType.Tenant => subject == tenant.Value,
            _ => false,
        };
    }
}
