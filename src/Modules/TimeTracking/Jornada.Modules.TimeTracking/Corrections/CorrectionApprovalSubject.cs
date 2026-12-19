using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// The card of a correction in the inbox of approvals (07 API-Approvals <c>summary</c>; ADR-020 <c>IApprovalSubjectProvider</c>; BLK-F1-019 part 19h-1):
/// what it changes, the value in force of the punch and the proposed one, so the approver decides in at most two taps (UX-051).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> only ids, codes of the catalogue, dates and times, never the text of its reason (05 §3.4: what crosses the port carries no free text);
/// the text is in the detail of the correction (<c>GET /corrections/{correctionId}</c>). The detail of the step (<c>GET /approvals/{stepId}</c>, BLK-F2-004
/// part 4f-2) gives this same card, without the text either.
/// </remarks>
/// <param name="CorrectionId">The correction.</param>
/// <param name="WorkdayDate">The workday it corrects (<c>2027-01-14</c>).</param>
/// <param name="Kind">What it changes (06 <c>Kind</c>).</param>
/// <param name="PunchId">The punch it corrects; null for an <c>AddPunch</c>.</param>
/// <param name="InForce">The value in force of that punch (RN-162); null for an <c>AddPunch</c>.</param>
/// <param name="Proposed">The proposed values: the ones its kind changes, the others null.</param>
/// <param name="ProposedLocal">The proposed time in the reference zone of the workday; null without a proposed time or a zone to show it in.</param>
/// <param name="ReasonCode">Its reason of the catalogue.</param>
/// <param name="IsExtemporaneous">Whether it corrects a closed period (RN-166).</param>
internal sealed record CorrectionApprovalCard(
    Guid CorrectionId,
    string WorkdayDate,
    string Kind,
    Guid? PunchId,
    PunchValueView? InForce,
    ProposedValues Proposed,
    ProposedLocalTime? ProposedLocal,
    string ReasonCode,
    bool IsExtemporaneous);

/// <summary>
/// Gives the module of approvals the card of a correction of the tenant in scope (<see cref="IApprovalSubjectProvider"/> of <c>PunchCorrection</c>,
/// ADR-020): Requests stores it with the step it opens and never reads <c>time</c>.
/// </summary>
/// <remarks>
/// Only a correction that still waits for approval (<c>PendingApproval</c>) has a card: one that a new request or a proposal of HR replaced before its
/// step was opened (its <c>CancelApprovalV1</c> delivered first) answers null, so Requests opens no step for it (BLK-F1-019 part 19h-2).
/// </remarks>
internal sealed class CorrectionApprovalSubject(TimeTrackingDbContext context, IOrganizationQueries organization) : IApprovalSubjectProvider
{
    public ApprovalSubjectType SubjectType => ApprovalSubjectType.PunchCorrection;

    public async ValueTask<JsonElement?> GetSummaryAsync(Guid subjectId, CancellationToken cancellationToken)
    {
        var correction = await context.PunchCorrections.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == subjectId, cancellationToken)
            .ConfigureAwait(false);
        if (correction is null || correction.Status != nameof(CorrectionStatus.PendingApproval))
        {
            return null;
        }

        var punch = correction.TargetPunchId is { } target
            ? await (
                    from canonical in context.Punches.AsNoTracking()
                    join view in context.PunchViews.AsNoTracking() on canonical.Id equals view.PunchId
                    where canonical.Id == target
                    select new { canonical.ReferenceTimeZone, view.EffectivePunchType, view.EffectiveOccurredAtUtc })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
            : null;
        var zone = punch?.ReferenceTimeZone is { } zoneId ? JornadaTzdb.Provider[zoneId] : null;
        PunchValueView? inForce = null;
        if (punch is not null && zone is not null)
        {
            var at = CorrectionReads.Utc(punch.EffectiveOccurredAtUtc);
            inForce = new PunchValueView(punch.EffectivePunchType, PunchViews.InstantText.Format(at), CorrectionReads.Local(at, zone));
        }

        var card = new CorrectionApprovalCard(
            correction.Id,
            CorrectionReads.Day(correction.WorkdayDate),
            correction.Kind,
            correction.TargetPunchId,
            inForce,
            new ProposedValues(
                correction.ProposedPunchType,
                correction.ProposedOccurredAtUtc is { } proposed ? CorrectionReads.Text(proposed) : null,
                correction.ProposedWorkdayDate is { } date ? CorrectionReads.Day(date) : null),
            await CorrectionReads.ProposedLocalAsync(context, organization, correction, zone, cancellationToken).ConfigureAwait(false),
            correction.ReasonCode,
            correction.IsExtemporaneous);
        return JsonSerializer.SerializeToElement(card, JsonSerializerOptions.Web);
    }
}
