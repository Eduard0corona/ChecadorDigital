using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Policies;

/// <summary>A new group of policies of the tenant (RF-ADM-012), active and with manual members.</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Draft">The group.</param>
internal sealed record CreatePolicyGroupCommand(UserId Author, PolicyGroupDraft Draft) : ICommand<PolicyGroupView>;

/// <summary>Replaces the name and the priority of a group of policies (07 §1.1) if it has not changed since the read of <paramref name="IfMatch"/>.</summary>
/// <param name="Author">Who changes it.</param>
/// <param name="PolicyGroupId">The group.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Draft">The new group.</param>
internal sealed record UpdatePolicyGroupCommand(UserId Author, Guid PolicyGroupId, string? IfMatch, PolicyGroupDraft Draft) : ICommand<PolicyGroupView>;

/// <summary>One group of policies.</summary>
/// <param name="PolicyGroupId">The group.</param>
internal sealed record GetPolicyGroupQuery(Guid PolicyGroupId) : IQuery<PolicyGroupView>;

/// <summary>The groups of policies of the tenant by name, by pages of a cursor.</summary>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>; both when absent.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListPolicyGroupsQuery(string? Status, int? Limit, string? Cursor) : IQuery<PolicyGroupPage>;

/// <summary>The shape of a group of policies: a name, a priority from 0 to 1000 and the manual membership. Never the values in the messages.</summary>
internal static class PolicyGroupRules
{
    public const int NameMaxLength = 200;

    /// <summary>The members are added one by one; the only mode of BLK-F1-005.</summary>
    public const string Manual = "Manual";

    /// <summary>A group with the same name already exists in the tenant (409), like <c>DuplicateVerificationRuleName</c>.</summary>
    public const string DuplicatePolicyGroupName = "DuplicatePolicyGroupName";

    public static List<Error> Errors(PolicyGroupDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta el grupo de políticas.")];
        }

        List<Error> errors = [];
        EmployerRules.Text(errors, "name", draft.Name, NameMaxLength, "El nombre", required: true);
        if (draft.Priority is not { } priority)
        {
            errors.Add(Invalid("priority", "Falta la prioridad: entre dos grupos de un trabajador que fijan la misma clave, gana la mayor."));
        }
        else if (priority is < 0 or > OrganizationDbContext.PolicyGroupMaxPriority)
        {
            errors.Add(Invalid("priority", $"La prioridad va de 0 a {OrganizationDbContext.PolicyGroupMaxPriority}."));
        }

        if (draft.MembershipMode is not (null or Manual))
        {
            // 06 also has Rule (by position, work site or department): RF-ADM-012 allows it, and BLK-F1-005 adds the members one by one.
            errors.Add(Invalid("membershipMode", "Los miembros de un grupo se agregan uno por uno: el modo es Manual. La membresía por regla todavía no existe."));
        }

        return errors;
    }

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    public static Error NameTaken() => Error.Conflict(DuplicatePolicyGroupName, "Ya existe un grupo de políticas con ese nombre en tu organización.");

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "El grupo de políticas no existe.");

    public static PolicyGroupView View(PolicyGroup group) =>
        new(group.Id, group.Name, group.Priority, group.MembershipMode, group.Status, EntityTags.Format(group.RowVersion));
}

internal sealed class CreatePolicyGroupValidator : IValidator<CreatePolicyGroupCommand>
{
    public IReadOnlyList<Error> Validate(CreatePolicyGroupCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return PolicyGroupRules.Errors(instance.Draft);
    }
}

internal sealed class UpdatePolicyGroupValidator : IValidator<UpdatePolicyGroupCommand>
{
    public IReadOnlyList<Error> Validate(UpdatePolicyGroupCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return PolicyGroupRules.Errors(instance.Draft);
    }
}

internal sealed class ListPolicyGroupsValidator : IValidator<ListPolicyGroupsQuery>
{
    public IReadOnlyList<Error> Validate(ListPolicyGroupsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(instance.Status, instance.Limit, instance.Cursor, ListPolicyGroupsHandler.Filters(instance));
    }
}

/// <summary>Writes the group; a taken name is a 409 (checked first, and again by the unique key if another request takes it in between).</summary>
internal sealed class CreatePolicyGroupHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<CreatePolicyGroupCommand, PolicyGroupView>
{
    public async Task<Result<PolicyGroupView>> Handle(CreatePolicyGroupCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        if (await context.PolicyGroups.AnyAsync(group => group.Name == draft.Name, cancellationToken).ConfigureAwait(false))
        {
            return PolicyGroupRules.NameTaken();
        }

        var now = timeProvider.GetUtcNow();
        var group = new PolicyGroup
        {
            Id = Guid.CreateVersion7(now),
            Name = draft.Name!,
            Priority = draft.Priority!.Value,
            MembershipMode = PolicyGroupRules.Manual,
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.PolicyGroups.Add(group);
        var changes = OrganizationAudit.PolicyGroup.Changes(context.Entry(group));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            return PolicyGroupRules.NameTaken();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.PolicyGroupCreated, OrganizationAudit.Entities.PolicyGroup, group.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return PolicyGroupRules.View(group);
    }
}

/// <summary>Replaces the name and the priority on the version the client read (412 otherwise); the same group writes nothing and keeps its ETag.</summary>
internal sealed class UpdatePolicyGroupHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<UpdatePolicyGroupCommand, PolicyGroupView>
{
    public async Task<Result<PolicyGroupView>> Handle(UpdatePolicyGroupCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var group = await context.PolicyGroups.SingleOrDefaultAsync(row => row.Id == command.PolicyGroupId, cancellationToken).ConfigureAwait(false);
        if (group is null)
        {
            return PolicyGroupRules.NotFound();
        }

        if (StructureWrites.Expect(group, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var draft = command.Draft;
        if (draft.Name != group.Name
            && await context.PolicyGroups.AnyAsync(row => row.Name == draft.Name && row.Id != group.Id, cancellationToken).ConfigureAwait(false))
        {
            return PolicyGroupRules.NameTaken();
        }

        group.Name = draft.Name!;
        group.Priority = draft.Priority!.Value;
        StructureWrites.Stamp(context, group, command.Author, timeProvider);
        var changes = OrganizationAudit.PolicyGroup.Changes(context.Entry(group));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StructureWrites.Stale();
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            return PolicyGroupRules.NameTaken();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.PolicyGroupUpdated, OrganizationAudit.Entities.PolicyGroup, group.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return PolicyGroupRules.View(group);
    }
}

internal sealed class GetPolicyGroupHandler(OrganizationDbContext context) : IQueryHandler<GetPolicyGroupQuery, PolicyGroupView>
{
    public async Task<Result<PolicyGroupView>> Handle(GetPolicyGroupQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var group = await context.PolicyGroups.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.PolicyGroupId, cancellationToken)
            .ConfigureAwait(false);
        return group is null ? PolicyGroupRules.NotFound() : PolicyGroupRules.View(group);
    }
}

internal sealed class ListPolicyGroupsHandler(OrganizationDbContext context) : IQueryHandler<ListPolicyGroupsQuery, PolicyGroupPage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListPolicyGroupsQuery query) => StructureQueries.Filters(("status", query.Status));

    public async Task<Result<PolicyGroupPage>> Handle(ListPolicyGroupsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var groups = context.PolicyGroups.AsNoTracking();
        if (query.Status is { } status)
        {
            groups = groups.Where(group => group.Status == status);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            groups = groups.Where(group => group.Name.CompareTo(after.Name) > 0 || (group.Name == after.Name && group.Id > after.Id));
        }

        var page = await groups
            .OrderBy(static group => group.Name)
            .ThenBy(static group => group.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].Name, items[^1].Id).Encode(filters) : null;
        return new PolicyGroupPage([.. items.Select(PolicyGroupRules.View)], next);
    }
}
