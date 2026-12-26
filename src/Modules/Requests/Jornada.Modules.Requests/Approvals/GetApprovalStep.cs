using System.Text.Json;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// A step of approval with what it takes to decide it (07 API-Approvals <c>GET /approvals/{stepId}</c>, UX-052; BLK-F2-004 part 4f-2): the fields of the
/// inbox for that step, exactly as the inbox gives them, its status, when it opened and, once it no longer waits, its resolution.
/// </summary>
/// <param name="StepId">The step.</param>
/// <param name="SubjectType">The type of its subject (<c>PunchCorrection</c>).</param>
/// <param name="SubjectId">Its subject.</param>
/// <param name="Level">Its level in the route, from 1.</param>
/// <param name="Status">Its status (06 ENT-ApprovalStep): <c>Pending</c>, <c>Approved</c>, <c>Rejected</c>, <c>Cancelled</c>, <c>Superseded</c> or <c>Skipped</c>.</param>
/// <param name="Employee">The worker the subject is about, with the name the tenant shows and its initials.</param>
/// <param name="Summary">The card the module of the subject gave when the step opened, as in the inbox (ids, codes, dates and times; never free text).</param>
/// <param name="Context">The context to decide, as in the inbox (07: <c>LateArrivals90Days</c>…); empty until the types that have one (<c>SUPUESTO</c> 117).</param>
/// <param name="OpenedAt">When the step started waiting (07 <c>Instant</c>): when its subject asked for it, or when it replaced another one (RN-205).</param>
/// <param name="DueAt">When it escalates (RN-203, 07 <c>Instant</c>); null only in a step of a notice without escalation (<c>NoticeOnly</c>), never due.</param>
/// <param name="Escalated">Whether it escalated (BLK-F2-004 part 4j); false until then.</param>
/// <param name="DelegatedFrom">The manager whose delegate decides it (RN-202); null without a delegation.</param>
/// <param name="AllowedActions">What the person may do with it now, in the words of the inbox: the three actions while it waits, none once it is resolved.</param>
/// <param name="BatchApprovable">Whether it can go in a batch approval now: never a correction (RN-206), never a step that no longer waits.</param>
/// <param name="Resolution">When and by whom it stopped waiting; null while it waits.</param>
/// <param name="ETag">The version of the step, the <c>etag</c> of the inbox, for the <c>If-Match</c> of its decision; <c>etag</c> on the wire.</param>
internal sealed record ApprovalStepDetail(
    Guid StepId,
    string SubjectType,
    Guid SubjectId,
    int Level,
    string Status,
    ApprovalEmployee Employee,
    JsonElement Summary,
    IReadOnlyList<ApprovalContextEntry> Context,
    string OpenedAt,
    string? DueAt,
    bool Escalated,
    Guid? DelegatedFrom,
    IReadOnlyList<string> AllowedActions,
    bool BatchApprovable,
    ApprovalResolution? Resolution,
    [property: JsonPropertyName("etag")] string ETag);

/// <summary>
/// How a step stopped waiting (UX-052: "Esta solicitud ya la resolvió Roberto a las 10:12"; <c>SUPUESTO</c> 115 of the note). Never the comment of the
/// decision, which stays in its note.
/// </summary>
/// <param name="At">
/// When (07 <c>Instant</c>): the decision of an approved or rejected step, by the trusted clock of the server; the change of a cancelled, superseded or
/// skipped one. Null only for a row that does not keep it.
/// </param>
/// <param name="By">
/// The name the tenant shows of the person who decided it, or who reassigned it (A-4); null for the system (a cancellation of its subject, a change of
/// manager) or a person no longer in the tenant.
/// </param>
/// <param name="ByYou">Whether that person is the one who reads it.</param>
/// <param name="WithChanges">Whether it was approved with <c>changes</c> (a counterproposal, RN-187); their values stay in the subject.</param>
internal sealed record ApprovalResolution(string? At, string? By, bool ByYou, bool WithChanges);

/// <summary>Reads a step of approval (07 API-Approvals <c>GET /approvals/{stepId}</c>, <c>Approval.Decide</c>).</summary>
/// <param name="Person">Who reads it.</param>
/// <param name="Scope">Their scope for <c>Approval.Decide</c>: their team as a manager (T), their units as HR (O) or the whole tenant (A).</param>
/// <param name="StepId">The step.</param>
internal sealed record GetApprovalStepQuery(UserId Person, EmployeeScope Scope, Guid StepId) : IQuery<ApprovalStepDetail>;

/// <summary>
/// Reads one step for whoever sees it by <see cref="ApprovalVisibility"/>, the rule of the inbox, whatever its status (<c>SUPUESTO</c> 114 of the note):
/// the manager or the user it is assigned to, and HR whose scope reaches its worker; never the worker it is about (RN-201). A step that does not exist, of
/// another tenant (row-level security and the filter of the context) or out of that rule is 404 (07 §1.3, §2.3).
/// </summary>
internal sealed class GetApprovalStepHandler(
    RequestsDbContext context,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization)
    : IQueryHandler<GetApprovalStepQuery, ApprovalStepDetail>
{
    public async Task<Result<ApprovalStepDetail>> Handle(GetApprovalStepQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var visibility = await ApprovalVisibility.ResolveAsync(query.Person, query.Scope, members, scopeFilter, cancellationToken).ConfigureAwait(false);
        var step = await visibility.Apply(context.ApprovalSteps.AsNoTracking().Where(row => row.Id == query.StepId))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (step is null)
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay un paso de aprobación con ese id a tu alcance.");
        }

        var names = await organization.GetEmployeeDisplayNamesAsync([step.SubjectEmployeeId], cancellationToken).ConfigureAwait(false);
        var resolver = ResolvedBy(step) is { } user ? (await members.FindAsync(user, cancellationToken).ConfigureAwait(false))?.DisplayName : null;
        return Detail(step, names.GetValueOrDefault(step.SubjectEmployeeId), resolver, query.Person);
    }

    /// <summary>
    /// The detail of <paramref name="step"/>: the item of the inbox for it (<see cref="ApprovalInboxHandler.Item"/>), with its status, when it opened and its
    /// resolution; once it no longer waits, nothing to do with it.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="displayName">The name the tenant shows of its worker; null without one.</param>
    /// <param name="resolverName">The name of <see cref="ResolvedBy"/>; null without one.</param>
    /// <param name="person">Who reads it.</param>
    internal static ApprovalStepDetail Detail(ApprovalStep step, string? displayName, string? resolverName, UserId person)
    {
        ArgumentNullException.ThrowIfNull(step);
        var item = ApprovalInboxHandler.Item(step, displayName);
        var pending = step.Status == RequestsVocabulary.Pending;
        return new ApprovalStepDetail(
            item.StepId,
            item.SubjectType,
            item.SubjectId,
            item.Level,
            step.Status,
            item.Employee,
            item.Summary,
            item.Context,
            ApprovalInboxHandler.Text(step.CreatedAtUtc),
            item.DueAt,
            item.Escalated,
            item.DelegatedFrom,
            pending ? item.AllowedActions : [],
            pending && item.BatchApprovable,
            Resolution(step, resolverName, person),
            item.ETag);
    }

    /// <summary>
    /// The person who made <paramref name="step"/> stop waiting: who decided an approved or rejected step, or who reassigned a superseded one (part 4d-2);
    /// null while it waits and for the system, which leaves the column empty (a cancellation of its subject, a change of manager of part 4d-1).
    /// </summary>
    internal static UserId? ResolvedBy(ApprovalStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.Status switch
        {
            RequestsVocabulary.Pending => null,
            RequestsVocabulary.Approved or RequestsVocabulary.Rejected => step.DecidedByUserId,
            _ => step.UpdatedByUserId,
        };
    }

    /// <summary>How <paramref name="step"/> stopped waiting, or null while it waits.</summary>
    /// <param name="step">The step.</param>
    /// <param name="resolverName">The name of <see cref="ResolvedBy"/>; null without one.</param>
    /// <param name="person">Who reads it.</param>
    internal static ApprovalResolution? Resolution(ApprovalStep step, string? resolverName, UserId person)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (step.Status == RequestsVocabulary.Pending)
        {
            return null;
        }

        var decided = step.Status is RequestsVocabulary.Approved or RequestsVocabulary.Rejected;
        var at = decided ? step.DecidedAtUtc : step.UpdatedAtUtc;
        return new ApprovalResolution(
            at is { } when ? ApprovalInboxHandler.Text(when) : null,
            resolverName,
            ResolvedBy(step) == person,
            decided && step.DecisionPayloadJson is not null);
    }
}
