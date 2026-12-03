using Jornada.Application;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Platform.Regulatory.RegulatoryVocabulary;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>An approval of a version of the catalogue (RF-PLT-008 CA2: two approvals by different people before it takes effect).</summary>
/// <param name="Approver">Who approves.</param>
/// <param name="SetId">The version.</param>
internal sealed record ApproveRegulatoryParameterSetCommand(UserId Approver, Guid SetId) : ICommand<RegulatoryParameterSetSummary>;

/// <summary>The publication of a version approved twice: from then on it takes effect on the dates of its rows (RNF-027).</summary>
/// <param name="Publisher">Who publishes.</param>
/// <param name="SetId">The version.</param>
internal sealed record PublishRegulatoryParameterSetCommand(UserId Publisher, Guid SetId) : ICommand<RegulatoryParameterSetSummary>;

/// <summary>
/// The two approvals (RF-PLT-008 CA2, 07: "PLA (dos personas distintas)"): the first moves a draft to <c>PendingSecondApproval</c> and closes its rows
/// (the triggers refuse any change to them afterwards, so the second approver approves exactly what the first one saw); the second must be another person.
/// Neither is the author (UX-121: "quien edita no puede aprobar"). A third approval, or one on a published or withdrawn version, is a transition the
/// machine does not have.
/// </summary>
internal sealed class ApproveRegulatoryParameterSetHandler(PlatformDbContext context)
    : ICommandHandler<ApproveRegulatoryParameterSetCommand, RegulatoryParameterSetSummary>
{
    public async Task<Result<RegulatoryParameterSetSummary>> Handle(ApproveRegulatoryParameterSetCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var set = await context.RegulatoryParameterSets.SingleOrDefaultAsync(set => set.Id == command.SetId, cancellationToken).ConfigureAwait(false);
        if (set is null)
        {
            return RegulatoryErrors.NotFound;
        }

        var approver = command.Approver.Value;
        if (set.CreatedByUserId == approver && set.Status is Draft or PendingSecondApproval)
        {
            return Error.Forbidden(ConflictOfInterest, "Quien creó esta versión del catálogo no la aprueba: la aprueban otras dos personas (UX-121).");
        }

        switch (set.Status)
        {
            case Draft:
                set.FirstApprovedByUserId = approver;
                set.Status = PendingSecondApproval;
                break;
            case PendingSecondApproval when set.SecondApprovedByUserId is null:
                if (set.FirstApprovedByUserId == approver)
                {
                    return Error.Forbidden(ConflictOfInterest, "La segunda aprobación debe ser de otra persona: ya aprobaste esta versión del catálogo.");
                }

                set.SecondApprovedByUserId = approver;
                break;
            default:
                return Error.Conflict(InvalidStateTransition, $"La versión del catálogo está en {set.Status} con sus dos aprobaciones o ya no admite aprobaciones.");
        }

        return await RegulatoryErrors.SaveAsync(context, set, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Publishes a version approved twice. Its rows take effect on their dates: at once in this instance (the endpoint drops the cache after the commit,
/// <see cref="RegulatoryEndpoints"/>) and within the refresh in the others (RNF-027). The notice to the tenants needs their catalogue
/// (<c>plat.Tenant</c>, BLK-F1-002) and arrives with it.
/// </summary>
internal sealed class PublishRegulatoryParameterSetHandler(PlatformDbContext context, IClock clock)
    : ICommandHandler<PublishRegulatoryParameterSetCommand, RegulatoryParameterSetSummary>
{
    public async Task<Result<RegulatoryParameterSetSummary>> Handle(PublishRegulatoryParameterSetCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var set = await context.RegulatoryParameterSets.SingleOrDefaultAsync(set => set.Id == command.SetId, cancellationToken).ConfigureAwait(false);
        if (set is null)
        {
            return RegulatoryErrors.NotFound;
        }

        if (set.Status != PendingSecondApproval || set.FirstApprovedByUserId is null || set.SecondApprovedByUserId is null)
        {
            return Error.Conflict(InvalidStateTransition, "Solo se publica una versión del catálogo con sus dos aprobaciones, de personas distintas.");
        }

        var now = clock.GetCurrentInstant().ToDateTimeUtc();
        set.Status = Published;
        set.PublishedAtUtc = new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
        return await RegulatoryErrors.SaveAsync(context, set, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>The common answers of the commands on a version.</summary>
internal static class RegulatoryErrors
{
    public static readonly Error NotFound = Error.NotFound(ErrorCodes.NotFound, "No existe esa versión del catálogo.");

    /// <summary>Saves the status of the version; a concurrent change (its row version) is a conflict to read again, never a lost approval.</summary>
    public static async Task<Result<RegulatoryParameterSetSummary>> SaveAsync(PlatformDbContext context, RegulatoryParameterSetRecord set, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict(InvalidStateTransition, "La versión del catálogo cambió mientras la aprobabas o publicabas; vuelve a consultarla.");
        }

        var counts = await RegulatoryViews.CountsAsync(context, set.Id, cancellationToken).ConfigureAwait(false);
        return RegulatoryViews.Summary(set, counts.Parameters, counts.Holidays);
    }
}
