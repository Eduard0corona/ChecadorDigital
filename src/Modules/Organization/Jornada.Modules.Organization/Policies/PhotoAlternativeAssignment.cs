using System.Globalization;
using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Authorization;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Domain.Verification;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// The method alternative to the photo that human resources assign, as its own operation (D27, RF-VER-008 CA1, PRV-009; ADR-007 point 4 ter; BLK-F1-023
/// part 23f): <c>PUT /policies/Verification/rule_id</c> with <c>purpose</c> <see cref="Purpose"/>, a value of one worker, sent <b>without</b>
/// <c>changeReason</c> by whoever holds <c>Policy.Manage</c> over that worker. No reason is asked for, and none from the worker or from human resources is
/// kept: the value stores <see cref="Reason"/>, a text of the catalogue, because <c>PolicyValue.ChangeReason</c> is not null (06 ENT-PolicyValue); that
/// text is the marker of the alternative, and only this operation writes it. Who, when and which rule go to the audit log as any other value
/// (<c>PolicyChanged</c>), and from then on a punch of the worker is verified by that rule, which never asks for the photo (RN-142).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 07 gives the values to "ADM" and 07 §2.3 gives API-Admin-Policies to HR (O); D27 has human resources assign the alternative, so the
/// route takes <c>Policy.Manage</c> (HR O, ADM A) and this operation is the only one it opens to it: without <c>purpose</c> the route stays the
/// configuration of <c>Policy.Configure</c>, with its reason (<see cref="SetPolicyValueHandler"/>).
/// </remarks>
internal static class PhotoAlternativeAssignment
{
    /// <summary>The value of <c>purpose</c> that asks for this operation.</summary>
    public const string Purpose = "PhotoAlternative";

    /// <summary>
    /// What a value of the alternative keeps in <c>ChangeReason</c>: a text of the catalogue, the same for every worker, that says no reason was asked for.
    /// Never what the worker or human resources would have said (D27: "sin justificación").
    /// </summary>
    public const string Reason = "Método alternativo a la foto de evidencia (D27): se asigna sin motivo.";

    /// <summary>The rule of a worker holds the alternative from that day or later (409): a reason of the configuration does not change it (D27).</summary>
    public const string PhotoAlternativeInForce = "PhotoAlternativeInForce";

    /// <summary>The rule is the alternative of a worker, in force or future (409): its expression does not change (BLK-F1-023 part 23f, question 16).</summary>
    public const string RuleIsPhotoAlternative = "RuleIsPhotoAlternative";

    /// <summary>
    /// Whether <paramref name="text"/> reads as <see cref="Reason"/> to the database: <c>ChangeReason</c> keeps the collation of the database, which
    /// compares without case, width or kana (CI_AS) and without the spaces at the end, so a reason that only differs in those would read there as the
    /// marker of the alternative (<see cref="InForceFromAsync"/>, <see cref="NamesAsync"/>). Accents count, as in that collation.
    /// </summary>
    public static bool IsMarker(string? text) =>
        text is not null
        && CultureInfo.InvariantCulture.CompareInfo.Compare(
            text.TrimEnd(' '), Reason, CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType) == 0;

    /// <summary>Whether a value of <paramref name="policy"/>.<paramref name="key"/> at <paramref name="scopeType"/> may be the alternative: the rule of one worker.</summary>
    public static bool Fits(string policy, string key, string? scopeType)
    {
        var rule = PolicyCatalog.VerificationRule;
        return policy == rule.Area.ToString() && key == rule.Name && scopeType == PolicyValueRules.Employee;
    }

    /// <summary>
    /// Whether the series of the rule of <paramref name="employee"/> holds a value of the alternative in force on <paramref name="from"/> or later (RN-222:
    /// it ends after that day, or never).
    /// </summary>
    public static Task<bool> InForceFromAsync(OrganizationDbContext context, Guid employee, DateOnly from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (policy, key) = Series;
        return context.PolicyValues.AsNoTracking().AnyAsync(
            row => row.Policy == policy && row.Key == key && row.ScopeType == PolicyValueRules.Employee && row.ScopeId == employee
                && row.ChangeReason == Reason && (row.ValidTo == null || row.ValidTo > from),
            cancellationToken);
    }

    /// <summary>
    /// Whether a value of the alternative in force or future on <paramref name="today"/> (RN-222: it ends after today, or never) names the rule
    /// <paramref name="ruleId"/>. The values of the alternative are few: they are read and compared as ids, whatever the case of the text.
    /// </summary>
    public static async Task<bool> NamesAsync(OrganizationDbContext context, Guid ruleId, LocalDate today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (policy, key) = Series;
        var day = today.ToDateOnly();
        var values = await context.PolicyValues.AsNoTracking()
            .Where(row => row.Policy == policy && row.Key == key && row.ScopeType == PolicyValueRules.Employee && row.ChangeReason == Reason
                && (row.ValidTo == null || row.ValidTo > day))
            .Select(static row => row.ValueJson)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return values.Select(PolicyValueRules.Json).Any(value => value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var id) && id == ruleId);
    }

    /// <summary>The rule of the worker holds the alternative (409, <see cref="PhotoAlternativeInForce"/>).</summary>
    public static Error InForce() => Error.Conflict(
        PhotoAlternativeInForce,
        "Este trabajador tiene el método alternativo a la foto (D27) desde ese día o después: su regla de verificación cambia solo con otra regla sin foto, "
        + "con la operación del método alternativo (purpose PhotoAlternative). Un motivo de la administración no retira la preferencia del trabajador.");

    /// <summary>The rule is the alternative of a worker (409, <see cref="RuleIsPhotoAlternative"/>).</summary>
    public static Error Named() => Error.Conflict(
        RuleIsPhotoAlternative,
        "Esta regla es el método alternativo a la foto (D27) de al menos un trabajador, vigente o futuro: no se cambia su expresión. Crea una regla nueva "
        + "y reasigna el método alternativo.");

    /// <summary>The refusal in words, with the mode and the type of punch as the form of the rules names them.</summary>
    public static string Message(PhotoAlternativeRefusal refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        var mode = refusal.Mode switch
        {
            RuleWorkMode.OnSite => "presencial",
            RuleWorkMode.Remote => "teletrabajo",
            _ => "en campo",
        };
        var type = refusal.Type switch
        {
            RulePunchType.ClockIn => "entrada",
            RulePunchType.ClockOut => "salida",
            RulePunchType.BreakStart => "inicio de pausa",
            _ => "fin de pausa",
        };
        return refusal.Reason switch
        {
            PhotoAlternativeReason.NoPhotoToReplace =>
                "La regla vigente del trabajador ese día no pide foto ni verificación facial: no hay nada que reemplazar y no hace falta un método alternativo.",
            PhotoAlternativeReason.AsksForPhoto => Ineligible($"pide la foto de evidencia ({mode}, {type})"),
            PhotoAlternativeReason.ChangesChannels => Ineligible($"no permite exactamente los mismos canales que la regla vigente del trabajador ({mode})"),
            _ => Ineligible($"no pide exactamente los mismos métodos que la regla vigente del trabajador sin la foto ({mode}, {type})"),
        };
    }

    /// <summary>
    /// Takes, until the end of the transaction of the command, the lock of each rule of <paramref name="ruleIds"/> in ascending order (the same lock that
    /// <see cref="UpdateVerificationRuleHandler"/> takes): its expression does not change before the commit. Null with every lock held, or 409.
    /// </summary>
    public static async Task<Error?> LockRulesAsync(
        OrganizationDbContext context, ITenantContext tenantContext, IEnumerable<Guid> ruleIds, CancellationToken cancellationToken)
    {
        foreach (var ruleId in ruleIds.Distinct().Order())
        {
            if (await VerificationRuleRules.LockAsync(context, tenantContext, ruleId, cancellationToken).ConfigureAwait(false) is { } busy)
            {
                return busy;
            }
        }

        return null;
    }

    /// <summary>The policy and key of the rule of verification of a level.</summary>
    private static (string Policy, string Key) Series => (PolicyCatalog.VerificationRule.Area.ToString(), PolicyCatalog.VerificationRule.Name);

    /// <summary>A rule that is not the alternative: whoever administers corrects the configuration; the worker has nothing to do.</summary>
    private static string Ineligible(string why) =>
        $"Esta regla no es la regla vigente del trabajador sin la foto: {why}. Si ninguna regla activa lo es, quien administra la organización debe crear "
        + "una igual a la vigente pero sin la foto; el trabajador no tiene que hacer nada.";
}

/// <summary>The method alternative to the photo for one worker from a day (D27; <c>PUT /policies/Verification/rule_id</c> with <c>purpose</c>).</summary>
/// <param name="Author">Who assigns it.</param>
/// <param name="Scope">The scope of the caller for <c>Policy.Manage</c>: the workers to whom they may assign it.</param>
/// <param name="Policy">The policy, as written in the route.</param>
/// <param name="Key">The key, as written in the route.</param>
/// <param name="IfMatch">The ETag of the last value of the rule of the worker, when there is one.</param>
/// <param name="Draft">The value: the worker, the first day and the rule, with <c>purpose</c> and without a reason.</param>
internal sealed record AssignPhotoAlternativeCommand(UserId Author, EmployeeScope Scope, string Policy, string Key, string? IfMatch, PolicyValueDraft Draft)
    : ICommand<PolicyValueView>;

/// <summary>
/// The shape of the operation: <c>purpose</c> <see cref="PhotoAlternativeAssignment.Purpose"/> for <c>Verification.rule_id</c> of one worker (400 on
/// <c>purpose</c> otherwise), a first day, the id of a rule and never a reason (400 on <c>changeReason</c>: D27 asks for none).
/// </summary>
internal sealed class AssignPhotoAlternativeValidator : IValidator<AssignPhotoAlternativeCommand>
{
    public IReadOnlyList<Error> Validate(AssignPhotoAlternativeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [PolicyValueRules.Invalid("body", "Falta el valor: el trabajador, el primer día y la regla sin foto.")];
        }

        List<Error> errors = [];
        if (draft.Purpose != PhotoAlternativeAssignment.Purpose)
        {
            errors.Add(PolicyValueRules.Invalid("purpose", "El único propósito es PhotoAlternative: el método alternativo a la foto (D27)."));
        }
        else if (!PhotoAlternativeAssignment.Fits(instance.Policy, instance.Key, draft.ScopeType))
        {
            errors.Add(PolicyValueRules.Invalid(
                "purpose",
                "El método alternativo a la foto (D27) es solo la regla de verificación de un trabajador: Verification.rule_id con scopeType Employee."));
        }

        PolicyValueRules.ScopeErrors(errors, draft.ScopeType, draft.ScopeId, required: true);
        if (EmployeeRules.Date(draft.ValidFrom) is null)
        {
            errors.Add(PolicyValueRules.Invalid("validFrom", "Falta el primer día en que aplica el método alternativo, en formato aaaa-mm-dd."));
        }

        if (draft.ChangeReason is not null)
        {
            errors.Add(PolicyValueRules.Invalid(
                "changeReason",
                "El método alternativo a la foto se asigna sin motivo (D27): no lo pidas ni lo captures; manda el valor sin changeReason."));
        }

        if (draft.Value.ValueKind == JsonValueKind.Undefined)
        {
            errors.Add(PolicyValueRules.Invalid("value", "Falta la regla sin foto."));
        }
        else if (PolicyCatalog.Find(PolicyCatalog.VerificationRule.Area.ToString(), PolicyCatalog.VerificationRule.Name)!.Kind.Check(draft.Value) is { } wrong)
        {
            errors.Add(PolicyValueRules.Invalid("value", wrong));
        }

        return errors;
    }
}

/// <summary>
/// Assigns the method alternative to the photo. The target is a worker of the tenant (404) in the scope of <c>Policy.Manage</c> (403). Then, in the
/// transaction of the write and in this order, so that nothing it checks changes before the commit: the lock of the series of the rule of the worker (and
/// under it the repetition, <c>If-Match</c> and the first day, as any value); the lock of the series that gives the rule in force that day, when it is
/// another; and the lock of the alternative rule and of the rule in force, in ascending order of id (the lock that a change of a rule takes,
/// <see cref="UpdateVerificationRuleHandler"/>). Only then the rule in force is resolved again and every check runs: the rule exists (404) and is active,
/// the placement of that day is the current one (400 on <c>validFrom</c>), the series and the rule in force are those locked (409
/// <see cref="PolicyValueRules.PolicyValuesBusy"/> otherwise: the client may send it again) and the rule is the alternative of
/// <see cref="PhotoAlternative.Check"/> (400 on <c>value</c>). The write is the one of any value, with <see cref="PhotoAlternativeAssignment.Reason"/>.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the rule in force that an alternative replaces is the one of RN-220 on its first day, but a value of the alternative of the worker
/// stands for the value it replaced (the last value of the series without the marker, or the levels of the organization when there is none): a new
/// alternative replaces the old one against what the worker would have without their preference, never against the old alternative, which asks for no
/// photo. A change of adscription, team or group between the check and the commit is not locked here: the placement of that day must be the current one,
/// and the reevaluation of question 17 is a precondition before enabling.
/// </remarks>
internal sealed class AssignPhotoAlternativeHandler(
    OrganizationDbContext context,
    IEmployeeScopeFilter scopeFilter,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider)
    : ICommandHandler<AssignPhotoAlternativeCommand, PolicyValueView>
{
    public async Task<Result<PolicyValueView>> Handle(AssignPhotoAlternativeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var employee = draft.ScopeId!.Value;
        var validFrom = EmployeeRules.Date(draft.ValidFrom)!.Value;
        var from = validFrom.ToDateOnly();
        var ruleId = Guid.ParseExact(draft.Value.GetString()!, "D");
        var (policy, key, worker) = (command.Policy, command.Key, PolicyValueRules.Employee);
        if (await PolicyValueRules.TargetErrorAsync(context, scopeFilter, command.Scope, worker, employee, cancellationToken).ConfigureAwait(false) is { } target)
        {
            return target;
        }

        // 1. The series of the worker, and under its lock what any value checks.
        if (await PolicyValueRules.LockAsync(context, tenantContext, policy, key, worker, employee, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var writer = new PolicyValueWriter(context, outbox, audit, timeProvider);
        var last = await PolicyValueRules.LastAsync(context, policy, key, worker, employee, cancellationToken).ConfigureAwait(false);
        if (last is not null && PolicyValueRules.Repeats(last, draft, from, warned: false, PhotoAlternativeAssignment.Reason))
        {
            // Nothing to lose by repeating what is already the last value: no precondition, no write, no event, no audit, and the same ETag.
            return await writer.WithWarningsAsync(last, cancellationToken).ConfigureAwait(false);
        }

        if (PolicyValueRules.Precondition(last, command.IfMatch, from) is { } precondition)
        {
            return precondition;
        }

        // 2. The series that gives the rule in force that day, when it is not the one of the worker; 3. the alternative rule and the rule in force.
        var locked = await InForceAsync(employee, validFrom, cancellationToken).ConfigureAwait(false);
        if (locked.Source is { Level: not PolicyValueRules.Employee } source
            && await PolicyValueRules.LockAsync(context, tenantContext, policy, key, source.Level, source.ScopeId, cancellationToken).ConfigureAwait(false) is { } sourceBusy)
        {
            return sourceBusy;
        }

        Guid[] rules = locked.RuleId is { } inForceId ? [ruleId, inForceId] : [ruleId];
        if (await PhotoAlternativeAssignment.LockRulesAsync(context, tenantContext, rules, cancellationToken).ConfigureAwait(false) is { } ruleBusy)
        {
            return ruleBusy;
        }

        // 4. Every check, against what the locks keep: nothing is written on a check made before them.
        var alternative = await context.VerificationRules.AsNoTracking().Where(rule => rule.Id == ruleId)
            .Select(static rule => new { rule.Status, rule.ExpressionJson }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (alternative is null)
        {
            return Error.NotFound(ErrorCodes.NotFound, "La regla de verificación no existe.");
        }

        if (alternative.Status != StructureVocabulary.Active)
        {
            return PolicyValueRules.Invalid("value", "La regla de verificación está inactiva: asigna una activa.");
        }

        var current = await InForceAsync(employee, validFrom, cancellationToken).ConfigureAwait(false);
        if (current.Placement is not { } placement)
        {
            // Fail closed: without a relation and an adscription that day there is no rule in force to take the photo out of.
            return PolicyValueRules.Invalid(
                "validFrom",
                "El trabajador no tiene relación laboral y adscripción ese día, así que no hay regla vigente con la cual comparar el método alternativo: elige un día en que las tenga.");
        }

        var today = Instant.FromDateTimeOffset(timeProvider.GetUtcNow()).InZone(AssignedRolesReader.ValidityZone).Date;
        if (!await IsCurrentAsync(placement, validFrom, today, cancellationToken).ConfigureAwait(false))
        {
            return PolicyValueRules.Invalid(
                "validFrom",
                "Ese día el trabajador tiene otra adscripción, relación laboral, equipo o grupo que hoy: elige una fecha dentro de la adscripción actual.");
        }

        if (current.Source != locked.Source || current.RuleId != locked.RuleId)
        {
            // What gives the rule in force changed between the read and the locks: nothing is checked against a rule that is not locked.
            return PolicyValueRules.Busy();
        }

        var definition = VerificationRuleJson.Parse(alternative.ExpressionJson).Definition
            ?? throw new InvalidOperationException($"The rule of verification {ruleId} no longer reads as a rule.");
        if (PhotoAlternative.Check(current.Rule!, definition) is { } refusal)
        {
            return PolicyValueRules.Invalid("value", PhotoAlternativeAssignment.Message(refusal));
        }

        // 5. The write, the audit and the event, in the same transaction as the locks.
        return await writer.WriteAsync(command.Author, policy, key, worker, employee, draft, from, PhotoAlternativeAssignment.Reason, warned: false, last, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The rule in force for <paramref name="employee"/> on <paramref name="day"/> that an alternative replaces (RN-220), and the series that gives it. A
    /// value of the alternative of the worker in force that day stands for the last value of their series without the marker; when there is none, it does
    /// not count and the levels of the organization give the rule. No placement, no rule.
    /// </summary>
    private async Task<InForceRule> InForceAsync(Guid employee, LocalDate day, CancellationToken cancellationToken)
    {
        var placement = (await PolicyPlacements.LoadAsync(context, context.Employees.Where(row => row.Id == employee).Select(static row => row.Id), day, cancellationToken)
            .ConfigureAwait(false)).SingleOrDefault();
        if (placement is null)
        {
            return new InForceRule(null, null, null, null);
        }

        var key = PolicyCatalog.VerificationRule;
        var candidates = await PolicyPlacements.CandidatesAsync(context, placement, day, key.Area, key.Name, cancellationToken).ConfigureAwait(false);
        if (candidates.TryGetValue(key.ToString(), out var values) && values.FirstOrDefault(static value => value.ScopeType == PolicyScopeType.Employee) is { } own
            && await context.PolicyValues.AsNoTracking().AnyAsync(row => row.Id == own.Id && row.ChangeReason == PhotoAlternativeAssignment.Reason, cancellationToken)
                .ConfigureAwait(false))
        {
            var (policy, name, before) = (key.Area.ToString(), key.Name, own.ValidFrom.ToDateOnly());
            var replaced = await context.PolicyValues.AsNoTracking()
                .Where(row => row.Policy == policy && row.Key == name && row.ScopeType == PolicyValueRules.Employee && row.ScopeId == employee
                    && row.ValidFrom < before && row.ChangeReason != PhotoAlternativeAssignment.Reason)
                .OrderByDescending(static row => row.ValidFrom)
                .Select(static row => new { row.Id, row.ValueJson })
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            values.Remove(own);
            if (replaced is not null)
            {
                values.Add(own with { Id = replaced.Id, Value = PolicyValueRules.Json(replaced.ValueJson) });
            }
        }

        var rule = await EffectiveVerificationRules.ResolveAsync(context, placement, day, candidates, cancellationToken).ConfigureAwait(false);
        var source = rule.Level is { } level ? new RuleSource(level.ToString(), rule.ScopeId) : null;
        return new InForceRule(placement, rule.RuleId, rule.Definition, source);
    }

    /// <summary>
    /// Whether <paramref name="placement"/>, the one of <paramref name="day"/>, is the current one: the same labour relation and the same adscription (the
    /// same rows, those <see cref="PolicyPlacements"/> takes), the same teams and the same groups as <paramref name="today"/>.
    /// </summary>
    private async Task<bool> IsCurrentAsync(PolicyPlacement placement, LocalDate day, LocalDate today, CancellationToken cancellationToken)
    {
        var employee = placement.EmployeeId;
        var now = (await PolicyPlacements.LoadAsync(context, context.Employees.Where(row => row.Id == employee).Select(static row => row.Id), today, cancellationToken)
            .ConfigureAwait(false)).SingleOrDefault();
        return now is not null
            && now.EmployerId == placement.EmployerId
            && now.WorkSiteId == placement.WorkSiteId
            && now.TeamIds.ToHashSet().SetEquals(placement.TeamIds)
            && now.Groups.ToHashSet().SetEquals(placement.Groups)
            && await RowsAsync(employee, day, cancellationToken).ConfigureAwait(false) == await RowsAsync(employee, today, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The labour relation and the adscription of the worker in force on <paramref name="day"/>: the ones that started last, as in the placement.</summary>
    private async Task<(Guid Employment, Guid Assignment)> RowsAsync(Guid employee, LocalDate day, CancellationToken cancellationToken)
    {
        var date = day.ToDateOnly();
        var employment = await context.Employments.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.HireDate <= date && (row.TerminationDate == null || date <= row.TerminationDate))
            .OrderByDescending(static row => row.HireDate).Select(static row => row.Id)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var assignment = await context.EmployeeAssignments.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.ValidFrom <= date && (row.ValidTo == null || date < row.ValidTo))
            .OrderByDescending(static row => row.ValidFrom).Select(static row => row.Id)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return (employment, assignment);
    }

    /// <summary>A series of <c>Verification.rule_id</c>: its level and its target (none for the organization).</summary>
    private sealed record RuleSource(string Level, Guid? ScopeId);

    /// <summary>The placement of the day, the rule in force (its id: none for the default of the platform) and the series that gives it.</summary>
    private sealed record InForceRule(PolicyPlacement? Placement, Guid? RuleId, VerificationRuleDefinition? Rule, RuleSource? Source);
}
