using System.Data;
using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Authorization;
using Jornada.Modules.Organization.Domain.Verification;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Policies;

/// <summary>A new rule of verification of the tenant (RF-VER-010), active, in its version 1.</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Draft">The rule.</param>
internal sealed record CreateVerificationRuleCommand(UserId Author, VerificationRuleDraft Draft) : ICommand<VerificationRuleView>;

/// <summary>
/// Replaces a rule of verification (07 §1.1: a <c>PUT</c> carries the whole rule) if it has not changed since the read of <paramref name="IfMatch"/>. Its
/// id stays, so every level that assigns it takes the new text; a change raises its version.
/// </summary>
/// <param name="Author">Who changes it.</param>
/// <param name="RuleId">The rule.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Draft">The new rule.</param>
internal sealed record UpdateVerificationRuleCommand(UserId Author, Guid RuleId, string? IfMatch, VerificationRuleDraft Draft) : ICommand<VerificationRuleView>;

/// <summary>One rule of verification.</summary>
/// <param name="RuleId">The rule.</param>
internal sealed record GetVerificationRuleQuery(Guid RuleId) : IQuery<VerificationRuleView>;

/// <summary>The rules of verification of the tenant by name, by pages of a cursor.</summary>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>; both when absent.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListVerificationRulesQuery(string? Status, int? Limit, string? Cursor) : IQuery<VerificationRulePage>;

/// <summary>
/// The shape of a rule of verification: a name, the rule that <see cref="VerificationRuleJson"/> reads (its errors on <c>expression.{path}</c>) and the
/// action <c>Flag</c>. Never the values in the messages.
/// </summary>
internal static class VerificationRuleRules
{
    public const int NameMaxLength = 100;

    /// <summary>The only action on a failed verification: the punch is recorded under review (D18).</summary>
    public const string Flag = "Flag";

    /// <summary>A rule with the same name already exists in the tenant (409), like <c>DuplicateEmployerRfc</c>.</summary>
    public const string DuplicateVerificationRuleName = "DuplicateVerificationRuleName";

    public static List<Error> Errors(VerificationRuleDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta la regla de verificación.")];
        }

        List<Error> errors = [];
        EmployerRules.Text(errors, "name", draft.Name, NameMaxLength, "El nombre", required: true);
        if (draft.Expression is not { ValueKind: not JsonValueKind.Null } expression)
        {
            errors.Add(Invalid("expression", "Falta la regla: los canales y los métodos de cada modalidad del día (OnSite, Remote y Field)."));
        }
        else
        {
            var reading = VerificationRuleJson.Read(expression);
            errors.AddRange(reading.Errors.Select(static error => Invalid(error.Path.Length == 0 ? "expression" : "expression." + error.Path, error.Message)));
        }

        if (draft.FailureAction is not (null or Flag))
        {
            // RF-VER-011 CA4: the option to reject a punch out of a geofence, an IP range or with a signal of risk does not exist.
            errors.Add(Invalid(
                "failureAction",
                "Una verificación fallida siempre registra el marcaje en revisión (D18): no existe una acción que lo rechace. La acción es Flag."));
        }

        return errors;
    }

    /// <summary>The rule of a valid draft, in the text it is kept: always the same order, so the same rule is the same text.</summary>
    public static string Expression(VerificationRuleDraft draft) =>
        VerificationRuleJson.Write(VerificationRuleJson.Read(draft.Expression!.Value).Definition!);

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    public static Error NameTaken() => Error.Conflict(DuplicateVerificationRuleName, "Ya existe una regla de verificación con ese nombre en tu organización.");

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "La regla de verificación no existe.");

    /// <summary>
    /// Takes, until the end of the transaction of the command, the lock of one rule (<c>org.VerificationRule/{tenant}/{rule}</c>): a change of the rule and
    /// an assignment of the method alternative to the photo that names it (<see cref="AssignPhotoAlternativeHandler"/>) do not cross. A change of a rule
    /// takes only this lock, never the one of a series of values, so it cannot wait in a circle with an assignment. Null with the lock held, or 409
    /// (<see cref="PolicyValueRules.PolicyValuesBusy"/>) when the wait ran out.
    /// </summary>
    public static async Task<Error?> LockAsync(OrganizationDbContext context, ITenantContext tenantContext, Guid ruleId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tenantContext);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The rules of verification are of one tenant: a command runs with its tenant in scope.");
        var resource = $"org.VerificationRule/{tenant.Value:N}/{ruleId:N}";
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {PolicyValueRules.LockTimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (timeout, cancellation, deadlock victim, bad call) does not, and the command touches nothing.
        return result.Value is int granted && granted >= 0
            ? null
            : Error.Conflict(PolicyValueRules.PolicyValuesBusy, "Se está guardando un cambio de esta regla o un valor que la nombra: vuelve a intentarlo en unos segundos.");
    }

    public static VerificationRuleView View(VerificationRule rule) => new(
        rule.Id,
        rule.Name,
        rule.Version,
        JsonSerializer.Deserialize<JsonElement>(rule.ExpressionJson),
        rule.FailureAction,
        rule.Status,
        EntityTags.Format(rule.RowVersion));
}

internal sealed class CreateVerificationRuleValidator : IValidator<CreateVerificationRuleCommand>
{
    public IReadOnlyList<Error> Validate(CreateVerificationRuleCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return VerificationRuleRules.Errors(instance.Draft);
    }
}

internal sealed class UpdateVerificationRuleValidator : IValidator<UpdateVerificationRuleCommand>
{
    public IReadOnlyList<Error> Validate(UpdateVerificationRuleCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return VerificationRuleRules.Errors(instance.Draft);
    }
}

internal sealed class ListVerificationRulesValidator : IValidator<ListVerificationRulesQuery>
{
    public IReadOnlyList<Error> Validate(ListVerificationRulesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(instance.Status, instance.Limit, instance.Cursor, ListVerificationRulesHandler.Filters(instance));
    }
}

/// <summary>Writes the rule in its version 1; a taken name is a 409 (checked first, and again by the unique key if another request takes it in between).</summary>
internal sealed class CreateVerificationRuleHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<CreateVerificationRuleCommand, VerificationRuleView>
{
    public async Task<Result<VerificationRuleView>> Handle(CreateVerificationRuleCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        if (await context.VerificationRules.AnyAsync(rule => rule.Name == draft.Name, cancellationToken).ConfigureAwait(false))
        {
            return VerificationRuleRules.NameTaken();
        }

        var now = timeProvider.GetUtcNow();
        var rule = new VerificationRule
        {
            Id = Guid.CreateVersion7(now),
            Name = draft.Name!,
            Version = 1,
            ExpressionJson = VerificationRuleRules.Expression(draft),
            FailureAction = VerificationRuleRules.Flag,
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.VerificationRules.Add(rule);
        var changes = OrganizationAudit.VerificationRule.Changes(context.Entry(rule));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            return VerificationRuleRules.NameTaken();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.VerificationRuleCreated, OrganizationAudit.Entities.VerificationRule, rule.Id, changes, cancellationToken)
            .ConfigureAwait(false);

        // A new rule reaches no work site: no value names it yet (RF-ADM-003 CA2 warns when one does, 10b-3).
        return VerificationRuleRules.View(rule) with { Warnings = [] };
    }
}

/// <summary>
/// Replaces the rule on the version the client read (412 otherwise) and raises its version; the same rule, in any order of its fields, writes nothing and
/// keeps the version. Answers with the work sites where the rule now asks for a geofence they lack (RF-ADM-003 CA2, <see cref="RuleGeofenceWarnings"/>).
/// First it takes the lock of the rule (<see cref="VerificationRuleRules.LockAsync"/>): under it, a rule that is the method alternative to the photo of a
/// worker, in force or future (D27, RN-222), keeps its expression (409 <see cref="PhotoAlternativeAssignment.RuleIsPhotoAlternative"/>; its name may
/// change): adding the photo, or anything else, would change the method of that worker without an assignment. The administrator creates another rule and
/// the alternative is assigned again. There is no deactivation of a rule yet; when there is one, it takes the same lock and the same refusal.
/// </summary>
internal sealed class UpdateVerificationRuleHandler(OrganizationDbContext context, ITenantContext tenantContext, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<UpdateVerificationRuleCommand, VerificationRuleView>
{
    public async Task<Result<VerificationRuleView>> Handle(UpdateVerificationRuleCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await VerificationRuleRules.LockAsync(context, tenantContext, command.RuleId, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var rule = await context.VerificationRules.SingleOrDefaultAsync(row => row.Id == command.RuleId, cancellationToken).ConfigureAwait(false);
        if (rule is null)
        {
            return VerificationRuleRules.NotFound();
        }

        if (StructureWrites.Expect(rule, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var draft = command.Draft;
        if (draft.Name != rule.Name
            && await context.VerificationRules.AnyAsync(row => row.Name == draft.Name && row.Id != rule.Id, cancellationToken).ConfigureAwait(false))
        {
            return VerificationRuleRules.NameTaken();
        }

        var today = Instant.FromDateTimeOffset(timeProvider.GetUtcNow()).InZone(AssignedRolesReader.ValidityZone).Date;
        var expression = VerificationRuleRules.Expression(draft);
        if (expression != rule.ExpressionJson)
        {
            if (await PhotoAlternativeAssignment.NamesAsync(context, rule.Id, today, cancellationToken).ConfigureAwait(false))
            {
                return PhotoAlternativeAssignment.Named();
            }

            rule.ExpressionJson = expression;
        }

        rule.Name = draft.Name!;

        if (context.ChangeTracker.HasChanges())
        {
            rule.Version++;
        }

        StructureWrites.Stamp(context, rule, command.Author, timeProvider);
        var changes = OrganizationAudit.VerificationRule.Changes(context.Entry(rule));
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
            return VerificationRuleRules.NameTaken();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.VerificationRuleUpdated, OrganizationAudit.Entities.VerificationRule, rule.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        var warnings = await RuleGeofenceWarnings.ForRuleAsync(context, rule.Id, VerificationRuleJson.Parse(rule.ExpressionJson).Definition!, today, cancellationToken)
            .ConfigureAwait(false);
        return VerificationRuleRules.View(rule) with { Warnings = warnings };
    }
}

internal sealed class GetVerificationRuleHandler(OrganizationDbContext context) : IQueryHandler<GetVerificationRuleQuery, VerificationRuleView>
{
    public async Task<Result<VerificationRuleView>> Handle(GetVerificationRuleQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rule = await context.VerificationRules.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.RuleId, cancellationToken).ConfigureAwait(false);
        return rule is null ? VerificationRuleRules.NotFound() : VerificationRuleRules.View(rule);
    }
}

internal sealed class ListVerificationRulesHandler(OrganizationDbContext context) : IQueryHandler<ListVerificationRulesQuery, VerificationRulePage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListVerificationRulesQuery query) => StructureQueries.Filters(("status", query.Status));

    public async Task<Result<VerificationRulePage>> Handle(ListVerificationRulesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var rules = context.VerificationRules.AsNoTracking();
        if (query.Status is { } status)
        {
            rules = rules.Where(rule => rule.Status == status);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            rules = rules.Where(rule => rule.Name.CompareTo(after.Name) > 0 || (rule.Name == after.Name && rule.Id > after.Id));
        }

        var page = await rules
            .OrderBy(static rule => rule.Name)
            .ThenBy(static rule => rule.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].Name, items[^1].Id).Encode(filters) : null;
        return new VerificationRulePage([.. items.Select(VerificationRuleRules.View)], next);
    }
}
