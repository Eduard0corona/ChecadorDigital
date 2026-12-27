using System.Data;
using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Authorization;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>A new value of <paramref name="Key"/> of <paramref name="Policy"/> at one level (07 <c>PUT /policies/{policy}/{key}</c>).</summary>
/// <param name="Author">Who sets it.</param>
/// <param name="Scope">The scope of the caller for <c>Policy.Configure</c>.</param>
/// <param name="Policy">The policy, as written in the route (<c>Attendance</c>).</param>
/// <param name="Key">The key, as written in the route (<c>grace_in_minutes</c>).</param>
/// <param name="IfMatch">The ETag of the last value of the same level, when it has one.</param>
/// <param name="Draft">The value, with its reason; without <c>purpose</c> (the method alternative to the photo is <see cref="AssignPhotoAlternativeCommand"/>).</param>
internal sealed record SetPolicyValueCommand(UserId Author, EmployeeScope Scope, string Policy, string Key, string? IfMatch, PolicyValueDraft Draft)
    : ICommand<PolicyValueView>;

/// <summary>The values of the policies of the tenant, by policy and key, by pages of a cursor (07 <c>GET /policies</c>).</summary>
/// <param name="Scope">The scope of the caller for <c>Policy.View</c>: the values of a worker out of it do not appear.</param>
/// <param name="Policy">Only the keys of this policy.</param>
/// <param name="Key">Only this key (with its policy).</param>
/// <param name="ScopeType">Only the values of this level.</param>
/// <param name="ScopeId">Only the values of this employer, work site, team, group or worker (with its level).</param>
/// <param name="Date">Only the values in force on this day, ISO.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListPolicyValuesQuery(
    EmployeeScope Scope, string? Policy, string? Key, string? ScopeType, Guid? ScopeId, string? Date, int? Limit, string? Cursor) : IQuery<PolicyValuePage>;

/// <summary>The shape of a value of a policy and the answers of its command. Never the value itself in a message (the rule of <c>IValidator</c>).</summary>
internal static class PolicyValueRules
{
    /// <summary>The level of the whole organization, the only one without a target.</summary>
    public const string Tenant = nameof(PolicyScopeType.Tenant);

    /// <summary>The level of one worker.</summary>
    public const string Employee = nameof(PolicyScopeType.Employee);

    /// <summary>A change of a value waits this long for another one of the same key and level.</summary>
    public const int LockTimeoutMilliseconds = 10_000;

    /// <summary>Another change of the same key and level held its lock for too long (409): the client may send it again.</summary>
    public const string PolicyValuesBusy = "PolicyValuesBusy";

    /// <summary>
    /// The shape of <paramref name="draft"/> on the path of the configuration: the reason of the change is always asked for, and it is never the text of the
    /// catalogue of the method alternative to the photo, which only <see cref="AssignPhotoAlternativeCommand"/> writes (D27).
    /// </summary>
    public static List<Error> Errors(PolicyDefinition? definition, PolicyValueDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta el valor: el nivel, su destino, el primer día, el valor y el motivo del cambio.")];
        }

        List<Error> errors = [];
        ScopeErrors(errors, draft.ScopeType, draft.ScopeId, required: true);
        if (EmployeeRules.Date(draft.ValidFrom) is null)
        {
            errors.Add(Invalid("validFrom", "Falta el primer día en que aplica el valor, en formato aaaa-mm-dd."));
        }

        EmployerRules.Text(errors, "changeReason", draft.ChangeReason, OrganizationDbContext.PolicyValueReasonMaxLength, "El motivo del cambio", required: true);
        if (draft.ChangeReason == PhotoAlternativeAssignment.Reason)
        {
            errors.Add(Invalid(
                "changeReason",
                "Ese texto marca el método alternativo a la foto (D27) y solo lo escribe esa operación (purpose PhotoAlternative): escribe el motivo del cambio."));
        }

        if (draft.Value.ValueKind == JsonValueKind.Undefined)
        {
            errors.Add(Invalid("value", "Falta el valor de la clave."));
        }
        else if (definition is not null)
        {
            // An unknown key is a 404 of the handler: the route names a resource that does not exist, whatever the value.
            if (definition.Kind.Check(draft.Value) is { } wrong)
            {
                errors.Add(Invalid("value", wrong));
            }
            else if (definition.NeedsLegalWarning(draft.Value) && !draft.AcceptLegalWarning)
            {
                errors.Add(Invalid(
                    "acceptLegalWarning",
                    $"Este valor exige aceptar la advertencia legal ({definition.Rule}): puede dejar sin contar tiempo que la ley considera de trabajo. Mándalo con acceptLegalWarning en true."));
            }
        }

        return errors;
    }

    /// <summary>A level and its target: a level of 06, and a target exactly when the level is not the whole organization.</summary>
    public static void ScopeErrors(List<Error> errors, string? scopeType, Guid? scopeId, bool required)
    {
        if (scopeType is null)
        {
            // In the list, a target without its level is looked for at every level, as the filter of the assignments of schedule.
            if (required)
            {
                errors.Add(Invalid("scopeType", "Falta el nivel: Tenant, Employer, WorkSite, Team, PolicyGroup o Employee."));
            }

            return;
        }

        if (Level(scopeType) is null)
        {
            errors.Add(Invalid("scopeType", "El nivel es Tenant, Employer, WorkSite, Team, PolicyGroup o Employee."));
        }
        else if (scopeType == Tenant && scopeId is not null)
        {
            errors.Add(Invalid("scopeId", "El nivel Tenant es toda la organización: no lleva destino."));
        }
        else if (scopeType != Tenant && required && (scopeId is null || scopeId == Guid.Empty))
        {
            errors.Add(Invalid("scopeId", "Falta el destino del nivel: la razón social, el centro, el equipo, el grupo o el trabajador."));
        }
    }

    /// <summary>The level written <paramref name="text"/>, exactly as 06 names it, or null.</summary>
    public static PolicyScopeType? Level(string? text) =>
        Enum.TryParse<PolicyScopeType>(text, ignoreCase: false, out var level) && Enum.IsDefined(level) && level.ToString() == text ? level : null;

    /// <summary>The policy written <paramref name="text"/>, exactly as 06 names it, or null.</summary>
    public static PolicyArea? Area(string? text) =>
        Enum.TryParse<PolicyArea>(text, ignoreCase: false, out var area) && Enum.IsDefined(area) && area.ToString() == text ? area : null;

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    /// <summary>
    /// Whether the employer, work site, team, group or worker <paramref name="id"/> of <paramref name="level"/> is one of the tenant (the id of another
    /// tenant does not exist here, through the row-level security of <c>org</c>). The whole organization has no target.
    /// </summary>
    public static async Task<bool> TargetExistsAsync(OrganizationDbContext context, PolicyScopeType level, Guid id, CancellationToken cancellationToken) =>
        level switch
        {
            PolicyScopeType.Employer => await context.Employers.AsNoTracking().AnyAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false),
            PolicyScopeType.WorkSite => await context.WorkSites.AsNoTracking().AnyAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false),
            PolicyScopeType.Team => await context.Teams.AsNoTracking().AnyAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false),
            PolicyScopeType.PolicyGroup => await context.PolicyGroups.AsNoTracking().AnyAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false),
            PolicyScopeType.Employee => await context.Employees.AsNoTracking().AnyAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false),
            _ => false,
        };

    /// <summary>
    /// The target of the level is one of the tenant (404 otherwise: the id of another tenant does not exist here) and the caller may configure it: a worker
    /// in their scope (403 otherwise), the other levels with the whole tenant. The checks of a new value and of its impact (part 5d-3).
    /// </summary>
    public static async Task<Error?> TargetErrorAsync(
        OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, EmployeeScope scope, string scopeType, Guid? scopeId, CancellationToken cancellationToken)
    {
        if (Level(scopeType) == PolicyScopeType.Employee)
        {
            var employee = scopeId!.Value;
            if (!await TargetExistsAsync(context, PolicyScopeType.Employee, employee, cancellationToken).ConfigureAwait(false))
            {
                return TargetMissing();
            }

            return await scope.IncludesAsync(EmployeeId.From(employee), scopeFilter, cancellationToken).ConfigureAwait(false)
                ? null
                : Error.Forbidden(ErrorCodes.Forbidden, "El trabajador está fuera de tu alcance.");
        }

        if (scopeId is { } id && !await TargetExistsAsync(context, Level(scopeType)!.Value, id, cancellationToken).ConfigureAwait(false))
        {
            return TargetMissing();
        }

        return scope.IsWholeTenant ? null : Error.Forbidden(ErrorCodes.Forbidden, "Los valores de la organización, sus razones sociales, centros, equipos y grupos son de quien la administra completa.");
    }

    /// <summary>The JSON <c>null</c>: the value of a key without one (no rule of verification of the tenant), and of a level that is only counted.</summary>
    public static readonly JsonElement NullValue = Json("null");

    /// <summary>A value as stored (<c>ValueJson</c>), detached from its document.</summary>
    public static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>
    /// Whether <paramref name="draft"/> repeats <paramref name="last"/> exactly (its first day, value, <paramref name="reason"/> and warning): a <c>PUT</c>
    /// sent again, as a retry after a lost answer, then changes nothing and answers the value it already made. The reason is the one of the draft, or the
    /// text of the catalogue for the method alternative to the photo.
    /// </summary>
    public static bool Repeats(PolicyValue last, PolicyValueDraft draft, DateOnly from, bool warned, string reason)
    {
        using var stored = JsonDocument.Parse(last.ValueJson);
        return last.ValidFrom == from
            && last.ChangeReason == reason
            && (last.LegalWarningAcceptedByUserId is not null) == warned
            && JsonElement.DeepEquals(stored.RootElement, draft.Value);
    }

    public static Error UnknownKey() => Error.NotFound(ErrorCodes.NotFound, "La política no tiene esa clave.");

    public static Error TargetMissing() => Error.NotFound(ErrorCodes.NotFound, "El destino del valor no existe.");

    public static Error Busy() =>
        Error.Conflict(PolicyValuesBusy, "Otro cambio de la misma clave y nivel está en curso: vuelve a intentarlo en unos segundos.");

    public static PolicyValueView View(PolicyValue value)
    {
        using var document = JsonDocument.Parse(value.ValueJson);
        return new PolicyValueView(
            value.Id,
            value.Policy,
            value.Key,
            value.ScopeType,
            value.ScopeId,
            document.RootElement.Clone(),
            EmployeeRules.Text(value.ValidFrom),
            value.ValidTo is { } end ? EmployeeRules.Text(end) : null,
            value.ChangeReason,
            value.LegalWarningAcceptedByUserId is not null,
            EntityTags.Format(value.RowVersion));
    }

    /// <summary>The event of a new value: the first day the effective policy of its level may change (07 §5.2).</summary>
    public static PolicyChangedV1 Changed(PolicyValue value) => new(
        value.Id,
        Enum.Parse<PolicyValueArea>(value.Policy),
        LocalDate.FromDateOnly(value.ValidFrom),
        Enum.Parse<PolicyValueScope>(value.ScopeType),
        value.ScopeId);

    /// <summary>
    /// Takes, until the end of the transaction of the command, the lock of one series: a key at a level and a target. Two new values at once would both
    /// read the same last one and both close it. Returns null with the lock held, or <see cref="PolicyValuesBusy"/> (409) when the wait ran out.
    /// </summary>
    public static async Task<Error?> LockAsync(
        OrganizationDbContext context, ITenantContext tenantContext, string policy, string key, string scopeType, Guid? scopeId, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The values of the policies are of one tenant: a command runs with its tenant in scope.");
        var resource = $"org.PolicyValue/{tenant.Value:N}/{policy}.{key}/{scopeType}/{(scopeId is { } id ? id.ToString("N") : "-")}";
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {LockTimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (timeout, cancellation, deadlock victim, bad call) does not, and the command touches nothing.
        return result.Value is int granted && granted >= 0 ? null : Busy();
    }

    /// <summary>The last value of one series (the one that starts last), tracked: a new value closes it.</summary>
    public static Task<PolicyValue?> LastAsync(
        OrganizationDbContext context, string policy, string key, string scopeType, Guid? scopeId, CancellationToken cancellationToken) =>
        context.PolicyValues
            .Where(row => row.Policy == policy && row.Key == key && row.ScopeType == scopeType && row.ScopeId == scopeId)
            .OrderByDescending(static row => row.ValidFrom)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// 07 §1.6 for a series: its first value needs no <c>If-Match</c> (there is nothing to have read, and a tag then names nothing: 412); every later one
    /// needs the ETag of the last value (428 without it, 412 when it is another). Then the new value starts after the last one (409): history is never
    /// rewritten.
    /// </summary>
    public static Error? Precondition(PolicyValue? last, string? ifMatch, DateOnly from)
    {
        if (last is null)
        {
            return string.IsNullOrWhiteSpace(ifMatch) ? null : StructureWrites.Stale();
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return Error.PreconditionRequired(
                ErrorCodes.PreconditionRequired,
                "Esta clave ya tiene un valor en este nivel: manda en If-Match la ETag del último (el que no tiene validTo).");
        }

        if (StructureWrites.Expect(last, ifMatch) is { } stale)
        {
            return stale;
        }

        return last.ValidFrom >= from || last.ValidTo > from
            ? Error.Conflict(
                EmployeeVocabulary.EffectiveDateConflict,
                $"El valor de este nivel en vigor empieza el {EmployeeRules.Text(last.ValidFrom)}: el nuevo empieza después; la historia no se reescribe.")
            : null;
    }
}

/// <summary>
/// The write of a new value of a series, shared by the configuration (<see cref="SetPolicyValueHandler"/>) and the method alternative to the photo
/// (<see cref="AssignPhotoAlternativeHandler"/>): closes the last value on the first day of the new one, saves it, publishes
/// <see cref="PolicyChangedV1"/> and audits both rows (<c>PolicyValueEnded</c>, <c>PolicyChanged</c>). The caller holds the lock of the series and checked
/// the precondition.
/// </summary>
internal sealed class PolicyValueWriter(OrganizationDbContext context, IOutbox outbox, IAuditTrail audit, TimeProvider timeProvider)
{
    /// <summary>Saves the value of <paramref name="draft"/> from <paramref name="from"/> with <paramref name="reason"/>, after <paramref name="last"/>.</summary>
    public async Task<Result<PolicyValueView>> WriteAsync(
        UserId author,
        string policy,
        string key,
        string scopeType,
        Guid? scopeId,
        PolicyValueDraft draft,
        DateOnly from,
        string reason,
        bool warned,
        PolicyValue? last,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        List<AuditChange>? closed = null;
        if (last is { ValidTo: null })
        {
            last.ValidTo = from;
            last.UpdatedAtUtc = now.UtcDateTime;
            last.UpdatedByUserId = author;
            closed = OrganizationAudit.PolicyValue.Changes(context.Entry(last));
        }

        var value = new PolicyValue
        {
            Id = Guid.CreateVersion7(now),
            Policy = policy,
            Key = key,
            ScopeType = scopeType,
            ScopeId = scopeId,
            ValueJson = JsonSerializer.Serialize(draft.Value),
            ValidFrom = from,
            ChangeReason = reason,
            LegalWarningAcceptedByUserId = warned ? author : null,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = author,
        };
        context.PolicyValues.Add(value);
        var changes = OrganizationAudit.PolicyValue.Changes(context.Entry(value));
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
            // The lock keeps two values of one series apart; a duplicate means another one took the day between the read and the save anyway.
            return PolicyValueRules.Busy();
        }

        outbox.Add(PolicyValueRules.Changed(value));
        if (closed is not null)
        {
            await audit.RecordAsync(OrganizationAudit.Actions.PolicyValueEnded, OrganizationAudit.Entities.PolicyValue, last!.Id, closed, cancellationToken)
                .ConfigureAwait(false);
        }

        await audit.RecordAsync(OrganizationAudit.Actions.PolicyChanged, OrganizationAudit.Entities.PolicyValue, value.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return await WithWarningsAsync(value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The value with its warnings: for <c>Verification.rule_id</c>, the work sites it reaches without the geofence its rule asks for (RF-ADM-003 CA2). Read
    /// after the save, so the value is among those in force; it warns and keeps what was saved.
    /// </summary>
    public async Task<PolicyValueView> WithWarningsAsync(PolicyValue value, CancellationToken cancellationToken)
    {
        var today = Instant.FromDateTimeOffset(timeProvider.GetUtcNow()).InZone(AssignedRolesReader.ValidityZone).Date;
        var warnings = await RuleGeofenceWarnings.ForValueAsync(context, value, today, cancellationToken).ConfigureAwait(false);
        return PolicyValueRules.View(value) with { Warnings = warnings };
    }
}

internal sealed class SetPolicyValueValidator : IValidator<SetPolicyValueCommand>
{
    public IReadOnlyList<Error> Validate(SetPolicyValueCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return PolicyValueRules.Errors(PolicyCatalog.Find(instance.Policy, instance.Key), instance.Draft);
    }
}

internal sealed class ListPolicyValuesValidator : IValidator<ListPolicyValuesQuery>
{
    public IReadOnlyList<Error> Validate(ListPolicyValuesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var errors = StructureQueries.PageErrors(null, instance.Limit, instance.Cursor, ListPolicyValuesHandler.Filters(instance));
        if (instance.Policy is not null && PolicyValueRules.Area(instance.Policy) is null)
        {
            errors.Add(PolicyValueRules.Invalid("policy", $"La política es una de: {string.Join(", ", Enum.GetNames<PolicyArea>())}."));
        }
        else if (instance.Key is not null && (instance.Policy is null || PolicyCatalog.Find(instance.Policy, instance.Key) is null))
        {
            errors.Add(PolicyValueRules.Invalid("key", "La clave va con su política (policy) y debe ser una clave de esa política."));
        }

        PolicyValueRules.ScopeErrors(errors, instance.ScopeType, instance.ScopeId, required: false);
        if (instance.Date is not null && EmployeeRules.Date(instance.Date) is null)
        {
            errors.Add(PolicyValueRules.Invalid("date", "La fecha va en formato aaaa-mm-dd."));
        }

        return errors;
    }
}

/// <summary>
/// Saves a new value of a key at a level and a target from a day (RN-222), with its reason: checks the key (404), the caller (<c>Policy.Configure</c>), the
/// target (404), what the value names (a rule of verification) and the legal minimum of an improvement (RN-221, against the legal version in force on its
/// first day). Under the lock of the series, the last value of it must be the one the client read (<c>If-Match</c>: 428 without it, 412 when another came
/// in between) and start before the new one (409); it closes on the first day of the new one, and history is never rewritten. The rule of a worker who
/// holds the method alternative to the photo from that day or later is not changed here (409 <see cref="PhotoAlternativeAssignment.PhotoAlternativeInForce"/>,
/// D27): a reason of the administrator does not withdraw the preference of the worker. Publishes <see cref="PolicyChangedV1"/> and audits both rows.
/// </summary>
internal sealed class SetPolicyValueHandler(
    OrganizationDbContext context,
    IEmployeeScopeFilter scopeFilter,
    ILegalImprovements legalImprovements,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider)
    : ICommandHandler<SetPolicyValueCommand, PolicyValueView>
{
    public async Task<Result<PolicyValueView>> Handle(SetPolicyValueCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (PolicyCatalog.Find(command.Policy, command.Key) is not { } definition)
        {
            return PolicyValueRules.UnknownKey();
        }

        var draft = command.Draft;
        var scopeType = draft.ScopeType!;
        var scopeId = scopeType == PolicyValueRules.Tenant ? null : draft.ScopeId;
        var validFrom = EmployeeRules.Date(draft.ValidFrom)!.Value;
        if (await PolicyValueRules.TargetErrorAsync(context, scopeFilter, command.Scope, scopeType, scopeId, cancellationToken).ConfigureAwait(false) is { } target)
        {
            return target;
        }

        if (await ValueErrorAsync(definition, draft.Value, validFrom, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var policy = command.Policy;
        var key = command.Key;
        if (await PolicyValueRules.LockAsync(context, tenantContext, policy, key, scopeType, scopeId, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var writer = new PolicyValueWriter(context, outbox, audit, timeProvider);
        var last = await PolicyValueRules.LastAsync(context, policy, key, scopeType, scopeId, cancellationToken).ConfigureAwait(false);
        var from = validFrom.ToDateOnly();
        var warned = definition.NeedsLegalWarning(draft.Value);
        if (last is not null && PolicyValueRules.Repeats(last, draft, from, warned, draft.ChangeReason!))
        {
            // Nothing to lose by repeating what is already the last value: no precondition, no write, no event, no audit, and the same ETag.
            return await writer.WithWarningsAsync(last, cancellationToken).ConfigureAwait(false);
        }

        // Under the lock of the series: the method alternative to the photo of the worker, from that day or later, stays until another alternative (D27).
        if (PhotoAlternativeAssignment.Fits(policy, key, scopeType)
            && await PhotoAlternativeAssignment.InForceFromAsync(context, scopeId!.Value, from, cancellationToken).ConfigureAwait(false))
        {
            return PhotoAlternativeAssignment.InForce();
        }

        if (PolicyValueRules.Precondition(last, command.IfMatch, from) is { } precondition)
        {
            return precondition;
        }

        return await writer.WriteAsync(command.Author, policy, key, scopeType, scopeId, draft, from, draft.ChangeReason!, warned, last, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>What the value names exists (a rule of verification, active) and an improvement of a legal parameter does not go below the law (RN-221).</summary>
    private async Task<Error?> ValueErrorAsync(PolicyDefinition definition, JsonElement value, LocalDate validFrom, CancellationToken cancellationToken)
    {
        switch (definition.Kind)
        {
            case RuleReferenceKind:
                var ruleId = Guid.ParseExact(value.GetString()!, "D");
                var status = await context.VerificationRules.AsNoTracking().Where(rule => rule.Id == ruleId).Select(static rule => rule.Status)
                    .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
                return status switch
                {
                    null => Error.NotFound(ErrorCodes.NotFound, "La regla de verificación no existe."),
                    StructureVocabulary.Active => null,
                    _ => PolicyValueRules.Invalid("value", "La regla de verificación está inactiva: asigna una activa."),
                };
            case LegalImprovementKind improvement:
                var check = await legalImprovements.CheckAsync(improvement.LegalKey, value, validFrom, cancellationToken).ConfigureAwait(false);
                return check.Outcome switch
                {
                    // A day before the first version of the key in the catalogue has no law to compare with, and the value would stay open into the years
                    // that do have one: it is never accepted unchecked (RN-221).
                    LegalImprovementOutcome.Accepted when check.Legal is null => PolicyValueRules.Invalid(
                        "validFrom",
                        "El catálogo legal no tiene una versión de esta clave ese día, así que no se puede comprobar el mínimo legal: elige un primer día con ley vigente."),
                    LegalImprovementOutcome.Accepted => null,
                    LegalImprovementOutcome.Locked => Error.Forbidden(check.ErrorCode!, check.Message!),
                    _ => Error.BusinessRule(check.ErrorCode!, check.Message!),
                };
            default:
                return null;
        }
    }
}

/// <summary>
/// The values of the policies by policy, key, first day and id, with their periods: the history of every key at every level, in the order of its days (the
/// id alone would not do: SQL Server orders a <c>uniqueidentifier</c> by its last bytes, the random ones of a UUIDv7). The values of a worker appear only
/// to whoever reaches that worker (07 §2.3); the values of the other levels are configuration without personal data.
/// </summary>
internal sealed class ListPolicyValuesHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter) : IQueryHandler<ListPolicyValuesQuery, PolicyValuePage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListPolicyValuesQuery query) => StructureQueries.Filters(
        ("policy", query.Policy),
        ("key", query.Key),
        ("scopeType", query.ScopeType),
        ("scopeId", query.ScopeId?.ToString("D")),
        ("date", query.Date));

    public async Task<Result<PolicyValuePage>> Handle(ListPolicyValuesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.ScopeId is { } target && !await VisibleAsync(query.Scope, PolicyValueRules.Level(query.ScopeType), target, cancellationToken).ConfigureAwait(false))
        {
            return PolicyValueRules.TargetMissing();
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var values = context.PolicyValues.AsNoTracking();
        if (query.Policy is { } policy)
        {
            values = values.Where(value => value.Policy == policy);
        }

        if (query.Key is { } key)
        {
            values = values.Where(value => value.Key == key);
        }

        if (query.ScopeType is { } scopeType)
        {
            values = values.Where(value => value.ScopeType == scopeType);
        }

        if (query.ScopeId is { } scopeId)
        {
            values = values.Where(value => value.ScopeId == scopeId);
        }

        if (EmployeeRules.Date(query.Date) is { } date)
        {
            var day = date.ToDateOnly();
            values = values.Where(value => value.ValidFrom <= day && (value.ValidTo == null || value.ValidTo > day));
        }

        if (!query.Scope.IsWholeTenant)
        {
            var reached = context.Employees.AsNoTracking().WhereInScope(query.Scope, scopeFilter, static employee => EmployeeId.From(employee.Id))
                .Select(static employee => (Guid?)employee.Id);
            values = values.Where(value => value.ScopeType != PolicyValueRules.Employee || reached.Contains(value.ScopeId));
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after && Split(after.Name) is var (afterPolicy, afterKey, afterDay))
        {
            var id = after.Id;
            values = values.Where(value =>
                value.Policy.CompareTo(afterPolicy) > 0
                || (value.Policy == afterPolicy && value.Key.CompareTo(afterKey) > 0)
                || (value.Policy == afterPolicy && value.Key == afterKey && value.ValidFrom > afterDay)
                || (value.Policy == afterPolicy && value.Key == afterKey && value.ValidFrom == afterDay && value.Id > id));
        }

        var page = await values
            .OrderBy(static value => value.Policy)
            .ThenBy(static value => value.Key)
            .ThenBy(static value => value.ValidFrom)
            .ThenBy(static value => value.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit
            ? new NameCursor($"{items[^1].Policy}.{items[^1].Key}.{EmployeeRules.Text(items[^1].ValidFrom)}", items[^1].Id).Encode(filters)
            : null;
        return new PolicyValuePage([.. items.Select(PolicyValueRules.View)], next);
    }

    /// <summary>
    /// Whether the target of the filter exists for the caller: an employer, work site, team or group of the tenant, or a worker in their scope. A worker out
    /// of the scope is as absent as one of another tenant (07 §1.3, §2.2: 404), so the filter never tells whether the id is of a worker of the tenant.
    /// </summary>
    private async Task<bool> VisibleAsync(EmployeeScope scope, PolicyScopeType? level, Guid target, CancellationToken cancellationToken)
    {
        if (level is { } only and not PolicyScopeType.Employee)
        {
            return await PolicyValueRules.TargetExistsAsync(context, only, target, cancellationToken).ConfigureAwait(false);
        }

        if (level is null)
        {
            foreach (var structure in new[] { PolicyScopeType.Employer, PolicyScopeType.WorkSite, PolicyScopeType.Team, PolicyScopeType.PolicyGroup })
            {
                if (await PolicyValueRules.TargetExistsAsync(context, structure, target, cancellationToken).ConfigureAwait(false))
                {
                    return true;
                }
            }
        }

        return await PolicyValueRules.TargetExistsAsync(context, PolicyScopeType.Employee, target, cancellationToken).ConfigureAwait(false)
            && await scope.IncludesAsync(EmployeeId.From(target), scopeFilter, cancellationToken).ConfigureAwait(false);
    }

    // The policy, the key and the first day of a cursor; a cursor this list did not write starts from the beginning (a policy and a key have no dot).
    private static (string Policy, string Key, DateOnly Day)? Split(string name) =>
        name.Split('.') is [{ Length: > 0 } policy, { Length: > 0 } key, var day] && EmployeeRules.Date(day) is { } first
            ? (policy, key, first.ToDateOnly())
            : null;
}
