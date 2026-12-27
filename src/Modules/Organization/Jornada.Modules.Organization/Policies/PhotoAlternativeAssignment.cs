using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Domain.Verification;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// The method alternative to the photo that human resources assign (D27, RF-VER-008 CA1, PRV-009; ADR-007 point 4 ter; BLK-F1-023 part 23f): a value of
/// <c>Verification.rule_id</c> at the level of one worker, sent <b>without</b> <c>changeReason</c> by whoever holds <c>Policy.Manage</c> over that worker,
/// that names an active rule which is the alternative of <see cref="PhotoAlternative"/> to the rule in force for them that day. No reason is asked for,
/// and none from the worker or from human resources is kept: the value stores <see cref="Reason"/>, a text of the catalogue, because
/// <c>PolicyValue.ChangeReason</c> is not null (06 ENT-PolicyValue). Who, when and which rule go to the audit log as any other value
/// (<c>PolicyChanged</c>), and from then on a punch of the worker is verified by that rule, which never asks for the photo (RN-142): no
/// <c>SelfieMissing</c>, no signal and no review for it.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 07 gives the values to "ADM" and 07 §2.3 gives API-Admin-Policies to HR (O); D27 has human resources assign the alternative, so the
/// route takes <c>Policy.Manage</c> (HR O, ADM A) and the handler lets <c>Policy.Configure</c> (ADM) do everything else, as BLK-F1-005 §5d-1 announced.
/// </remarks>
internal static class PhotoAlternativeAssignment
{
    /// <summary>
    /// What a value of the alternative keeps in <c>ChangeReason</c>: a text of the catalogue, the same for every worker, that says no reason was asked for.
    /// Never what the worker or human resources would have said (D27: "sin justificación").
    /// </summary>
    public const string Reason = "Método alternativo a la foto de evidencia (D27): se asigna sin motivo.";

    /// <summary>Whether a value of <paramref name="policy"/>.<paramref name="key"/> at <paramref name="scopeType"/> may be the alternative: the rule of one worker.</summary>
    public static bool Fits(string policy, string key, string? scopeType)
    {
        var rule = PolicyCatalog.VerificationRule;
        return policy == rule.Area.ToString() && key == rule.Name && scopeType == PolicyValueRules.Employee;
    }

    /// <summary>The reason a value keeps: the one sent by whoever configures, or the text of the catalogue for the alternative.</summary>
    public static string StoredReason(PolicyValueDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return draft.ChangeReason ?? Reason;
    }

    /// <summary>A person without <c>Policy.Configure</c> sent a reason with the alternative (400): D27 asks for none, and none is kept.</summary>
    public static Error ReasonSent() => PolicyValueRules.Invalid(
        "changeReason",
        "El método alternativo a la foto se asigna sin motivo (D27): no lo pidas ni lo captures; manda el valor sin changeReason.");

    /// <summary>A person without <c>Policy.Configure</c> sent something other than the alternative (403).</summary>
    public static Error OnlyTheAlternative() => Error.Forbidden(
        ErrorCodes.Forbidden,
        "Con tu rol solo asignas a un trabajador de tu alcance el método alternativo a la foto (Verification.rule_id, sin motivo; D27). Los demás valores son de quien administra la organización.");

    /// <summary>
    /// Why the active rule <paramref name="ruleId"/> is not the alternative for <paramref name="employee"/> from <paramref name="validFrom"/>, or null when
    /// it is. The rule in force is the one of RN-220 that day, with the worker's own value if they have one: the alternative takes the photo out of what
    /// the worker has, and nothing else. Whoever configures the worker (<paramref name="configures"/>) may send the same rule with a reason (400 on
    /// <c>changeReason</c>); anybody else may not assign it (403).
    /// </summary>
    public static async Task<Error?> ErrorAsync(
        OrganizationDbContext context, Guid employee, Guid ruleId, LocalDate validFrom, bool configures, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var placement = (await PolicyPlacements.LoadAsync(context, context.Employees.Where(row => row.Id == employee).Select(static row => row.Id), validFrom, cancellationToken)
            .ConfigureAwait(false)).SingleOrDefault();
        if (placement is null)
        {
            // Fail closed: without a relation and an adscription that day there is no rule in force to take the photo out of.
            return PolicyValueRules.Invalid(
                "validFrom",
                "El trabajador no tiene relación laboral y adscripción ese día, así que no hay regla vigente con la cual comparar el método alternativo: elige un día en que las tenga.");
        }

        var inForce = await EffectiveVerificationRules.ResolveAsync(context, placement, validFrom, cancellationToken).ConfigureAwait(false);
        var expression = await context.VerificationRules.AsNoTracking().Where(rule => rule.Id == ruleId).Select(static rule => rule.ExpressionJson)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        var alternative = VerificationRuleJson.Parse(expression).Definition
            ?? throw new InvalidOperationException($"The rule of verification {ruleId} no longer reads as a rule.");
        if (PhotoAlternative.Check(inForce.Definition, alternative) is not { } refusal)
        {
            return null;
        }

        var why = Message(refusal);
        return configures
            ? PolicyValueRules.Invalid("changeReason", $"Falta el motivo del cambio: sin motivo solo se asigna el método alternativo a la foto (D27), y esta regla {why}.")
            : Error.Forbidden(
                ErrorCodes.Forbidden,
                $"Esta regla no es el método alternativo a la foto para este trabajador: {why}. Otra regla la asigna quien administra la organización.");
    }

    /// <summary>The refusal in words, with the mode and the type of punch as the form of the rules names them.</summary>
    public static string Message(PhotoAlternativeRefusal refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        var mode = refusal.Mode switch
        {
            Contracts.Verification.RuleWorkMode.OnSite => "presencial",
            Contracts.Verification.RuleWorkMode.Remote => "teletrabajo",
            _ => "en campo",
        };
        return refusal.Reason switch
        {
            PhotoAlternativeReason.AsksForPhoto => $"pide la foto de evidencia ({mode})",
            PhotoAlternativeReason.WidensChannels => $"permite un canal que la regla vigente del trabajador no permite ({mode})",
            _ => $"deja de pedir un método que la regla vigente del trabajador pide además de la foto ({mode}, {refusal.Type})",
        };
    }
}
