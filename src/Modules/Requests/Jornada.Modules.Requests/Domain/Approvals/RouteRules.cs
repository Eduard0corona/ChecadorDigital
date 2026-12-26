using System.Collections.Frozen;
using NodaTime;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>Why a route is refused: the field, in the path of 07 (<c>levels[1].when</c>), and the message for whoever configures it.</summary>
/// <param name="Field">The field.</param>
/// <param name="Message">What is wrong, in Spanish.</param>
internal sealed record RouteViolation(string Field, string Message);

/// <summary>
/// The levels of each kind of subject and the validation of a route (06 ENT-ApprovalRoute, «Clase de nivel» and «Validación en servidor»; 02 §5.3; RN-161,
/// RN-200, RN-203; resolutions of the owner of 22-dec-2026 on <c>PA-F2-004-43</c>, <c>PA-F2-004-44</c> and <c>PA-F2-004-50</c>). Pure: the interface is
/// never the barrier, so the API of <c>/approval-routes</c> (part 4h-2) and the seed (<see cref="RouteDefaults"/>) both pass through here.
/// </summary>
/// <remarks>
/// The set of levels of each kind is closed (<c>PA-F2-004-50</c> (a)): the mandatory levels of 02 §5.3, in order, unconditional and with their assignee, and
/// at most the optional level <c>PA-F2-004-44</c> names, only with a threshold of the catalogue of its kind. Anything else is refused.
/// </remarks>
internal static class RouteRules
{
    /// <summary>
    /// The most escalations a route has (RN-203: "máximo 2 escalamientos"). A limit of the rule, not a value of a route: the windows, clocks, destinations
    /// and leads live only in <c>EscalationJson</c>.
    /// </summary>
    public const int MaxEscalations = 2;

    /// <summary>The key of the policy level 1 of <c>PunchCorrection</c> refers to (RN-161; 06 <c>"policy"</c>).</summary>
    public const string CorrectionApproverPolicy = "Correction.employee_request_approver";

    private static readonly FrozenDictionary<RouteSubjectKind, ConfiguredLevel[]> Mandatory = new Dictionary<RouteSubjectKind, ConfiguredLevel[]>
    {
        [RouteSubjectKind.LateArrivalPermission] = [Level(1, LevelAssignee.DirectManager)],
        [RouteSubjectKind.EarlyDeparture] = [Level(1, LevelAssignee.DirectManager)],
        [RouteSubjectKind.HourlyLeave] = [Level(1, LevelAssignee.DirectManager)],
        [RouteSubjectKind.Vacation] = [Level(1, LevelAssignee.DirectManager)],
        [RouteSubjectKind.Leave] = [Level(1, LevelAssignee.DirectManager), Level(2, LevelAssignee.HrOfScope)],
        [RouteSubjectKind.MedicalLeave] = [Level(1, LevelAssignee.HrOfScope)],
        [RouteSubjectKind.Overtime] = [Level(1, LevelAssignee.DirectManager)],
        [RouteSubjectKind.PunchCorrection] = [new ConfiguredLevel(1, LevelAssignee.PolicyReference, policy: CorrectionApproverPolicy)],
        [RouteSubjectKind.OvertimeRatification] = [Level(1, LevelAssignee.DirectManager)],
        [RouteSubjectKind.Justification] = [Level(1, LevelAssignee.DirectManager)],
        [RouteSubjectKind.WorkModeException] = [Level(1, LevelAssignee.DirectManager)],
        [RouteSubjectKind.BusinessTrip] = [Level(1, LevelAssignee.DirectManager)],
    }.ToFrozenDictionary();

    // PA-F2-004-44: RH in justifications and vacation, and the 2nd level of overtime, whose assignee 02 §5.3 does not fix (SUPUESTO of 06: the manager of
    // the manager, HR of the scope or a specific user; never the direct manager, already level 1, nor a reference).
    private static readonly FrozenDictionary<RouteSubjectKind, LevelAssignee[]> Optional = new Dictionary<RouteSubjectKind, LevelAssignee[]>
    {
        [RouteSubjectKind.Justification] = [LevelAssignee.HrOfScope],
        [RouteSubjectKind.Vacation] = [LevelAssignee.HrOfScope],
        [RouteSubjectKind.Overtime] = [LevelAssignee.ManagerOfManager, LevelAssignee.HrOfScope, LevelAssignee.SpecificUser],
        [RouteSubjectKind.OvertimeRatification] = [LevelAssignee.ManagerOfManager, LevelAssignee.HrOfScope, LevelAssignee.SpecificUser],
    }.ToFrozenDictionary();

    // The facts a threshold may name, with their unit in the name (06: "el catálogo lo define 4h"). SUPUESTO (part 4h-1): the days of a vacation (RF-ADM-009
    // CA2) and the minutes of overtime. A justification has no fact yet, so its optional level cannot be activated (limitation in the note of the block).
    private static readonly FrozenDictionary<RouteSubjectKind, string[]> Facts = new Dictionary<RouteSubjectKind, string[]>
    {
        [RouteSubjectKind.Vacation] = ["days"],
        [RouteSubjectKind.Overtime] = ["minutes"],
        [RouteSubjectKind.OvertimeRatification] = ["minutes"],
    }.ToFrozenDictionary();

    private static readonly RouteSubjectKind[] KindsWithLead =
        [RouteSubjectKind.LateArrivalPermission, RouteSubjectKind.EarlyDeparture, RouteSubjectKind.HourlyLeave];

    /// <summary>The mandatory levels of a kind (02 §5.3), in order: every route of the kind starts with exactly these.</summary>
    public static IReadOnlyList<ConfiguredLevel> MandatoryLevels(RouteSubjectKind kind) => Mandatory[kind];

    /// <summary>Who may decide the optional level of a kind (<c>PA-F2-004-44</c>); empty when the kind has none.</summary>
    public static IReadOnlyList<LevelAssignee> OptionalAssignees(RouteSubjectKind kind) => Optional.TryGetValue(kind, out var assignees) ? assignees : [];

    /// <summary>The facts a threshold of a kind may name; empty when the kind has none.</summary>
    public static IReadOnlyList<string> ThresholdFacts(RouteSubjectKind kind) => Facts.TryGetValue(kind, out var facts) ? facts : [];

    /// <summary>Why <paramref name="route"/> is refused; empty when it is valid for its kind.</summary>
    /// <remarks>
    /// The user of a <c>SpecificUser</c> level being a user of the tenant, and the validity without overlaps, need the database: whoever saves the version
    /// checks them (<c>/approval-routes</c>, part 4h-2a). Every route accepted here is written by <see cref="RouteJson"/> and read back the same.
    /// </remarks>
    public static IReadOnlyList<RouteViolation> Validate(RouteConfiguration route)
    {
        ArgumentNullException.ThrowIfNull(route);
        List<RouteViolation> violations = [];
        if (!Enum.IsDefined(route.Kind))
        {
            return [new RouteViolation("subjectKind", "El tipo de solicitud no es uno de los de 06 ENT-ApprovalRoute.")];
        }

        ValidateLevels(route, violations);
        ValidateEscalation(route, violations);
        return violations;
    }

    private static void ValidateLevels(RouteConfiguration route, List<RouteViolation> violations)
    {
        var mandatory = Mandatory[route.Kind];
        var levels = route.Levels;
        if (levels.Count == 0)
        {
            violations.Add(new RouteViolation("levels", "Una ruta tiene al menos un nivel."));
            return;
        }

        for (var index = 0; index < levels.Count; index++)
        {
            var level = levels[index];
            var field = $"levels[{index}]";
            if (level.Level != index + 1)
            {
                violations.Add(new RouteViolation($"{field}.level", "Los niveles se numeran 1…n en orden y sin huecos."));
            }
            else if (index < mandatory.Length)
            {
                // A mandatory level is never removed, replaced or changed of assignee, and never takes a condition (PA-F2-004-50 (a), PA-F2-004-44).
                if (level.Assignee != mandatory[index].Assignee || !string.Equals(level.Policy, mandatory[index].Policy, StringComparison.Ordinal))
                {
                    violations.Add(new RouteViolation($"{field}.assignee", $"El nivel {index + 1} es obligatorio en {route.Kind} y su aprobador es {Describe(mandatory[index])}."));
                }
                else if (level.When is not null)
                {
                    violations.Add(new RouteViolation($"{field}.when", "Un nivel obligatorio no lleva umbral."));
                }
            }
            else if (index == mandatory.Length && Optional.TryGetValue(route.Kind, out var assignees))
            {
                ValidateOptional(route.Kind, level, field, assignees, violations);
            }
            else
            {
                violations.Add(new RouteViolation(field, $"{route.Kind} no admite el nivel {index + 1}: solo sus niveles obligatorios y el opcional de su tipo."));
            }
        }

        if (levels.Count < mandatory.Length)
        {
            violations.Add(new RouteViolation("levels", $"Falta el nivel obligatorio {levels.Count + 1} de {route.Kind}."));
        }
    }

    private static void ValidateOptional(RouteSubjectKind kind, ConfiguredLevel level, string field, LevelAssignee[] assignees, List<RouteViolation> violations)
    {
        if (!assignees.Contains(level.Assignee))
        {
            violations.Add(new RouteViolation($"{field}.assignee", $"El nivel opcional de {kind} lo decide {string.Join(", ", assignees)}."));
        }

        var facts = ThresholdFacts(kind);
        if (facts.Count == 0)
        {
            violations.Add(new RouteViolation($"{field}.when", $"{kind} no tiene un umbral aplicable: su nivel opcional no se puede activar."));
        }
        else if (level.When is not { } when)
        {
            violations.Add(new RouteViolation($"{field}.when", "Un nivel opcional se activa solo con un umbral."));
        }
        else if (!facts.Contains(when.Fact, StringComparer.Ordinal))
        {
            violations.Add(new RouteViolation($"{field}.when", $"El umbral de {kind} es uno de: {string.Join(", ", facts)}."));
        }
        else if (!RouteJson.IsWritableThreshold(when.GreaterThan))
        {
            // The limits of the canonical text (RouteJson): a threshold the writer refuses would be a 500, never a violation (MINOR 5054822198 of #532).
            violations.Add(new RouteViolation($"{field}.when", $"El umbral es un número entero de 0 a {int.MaxValue}."));
        }
    }

    private static void ValidateEscalation(RouteConfiguration route, List<RouteViolation> violations)
    {
        var rule = route.Escalation;
        if (route.Kind == RouteSubjectKind.MedicalLeave)
        {
            // MedicalLeave has no row in RN-203: its notice to HR of the scope, with no window that nobody defined (PA-F2-004-50).
            if (rule.Mode != EscalationMode.NoticeOnly || rule.Notify?.Kind != ApproverKind.HrOfScope)
            {
                violations.Add(new RouteViolation("escalation.mode", "MedicalLeave lleva el aviso a RH del alcance sin escalamiento (NoticeOnly)."));
            }

            return;
        }

        if (rule.Mode != EscalationMode.Escalation)
        {
            violations.Add(new RouteViolation("escalation.mode", "El aviso sin escalamiento (NoticeOnly) solo existe en MedicalLeave."));
            return;
        }

        if (rule.Window <= Duration.Zero)
        {
            violations.Add(new RouteViolation("escalation.window", "El plazo es una duración positiva."));
        }
        else if (!RouteJson.IsWritableWindow(rule.Window))
        {
            // A window with seconds, or of more than six digits of hours, would not be written or read back (MINOR 5054822198 of #532).
            violations.Add(new RouteViolation("escalation.window", $"El plazo es de minutos enteros y de a lo más {RouteJson.MaxDurationComponent} horas."));
        }

        var kinds = rule.Destinations.Select(static destination => destination.Kind).ToList();
        if (kinds.Count == 0 || kinds.Count > MaxEscalations || kinds.Distinct().Count() != kinds.Count
            || kinds.Any(static kind => kind is not (ApproverKind.ManagerOfManager or ApproverKind.HrOfScope)))
        {
            violations.Add(new RouteViolation(
                "escalation.destinations",
                $"De 1 a {MaxEscalations} destinos sin repetir (RN-203), entre ManagerOfManager y HrOfScope."));
        }

        if (rule.LeadBeforeStart is { } lead && (lead < Duration.Zero || !KindsWithLead.Contains(route.Kind)))
        {
            violations.Add(new RouteViolation(
                "escalation.leadBeforeStart",
                "La anticipación al inicio, nunca negativa, solo existe en LateArrivalPermission, EarlyDeparture y HourlyLeave."));
        }
        else if (rule.LeadBeforeStart is { } writable && !RouteJson.IsWritableLead(writable))
        {
            violations.Add(new RouteViolation(
                "escalation.leadBeforeStart", $"La anticipación es de minutos enteros y de a lo más {RouteJson.MaxDurationComponent} minutos."));
        }
    }

    private static string Describe(ConfiguredLevel level) => level.Policy is { } policy ? $"la referencia a {policy}" : level.Assignee.ToString();

    private static ConfiguredLevel Level(byte level, LevelAssignee assignee) => new(level, assignee);
}
