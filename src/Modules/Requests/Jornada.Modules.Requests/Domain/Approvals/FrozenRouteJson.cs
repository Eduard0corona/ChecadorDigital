using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>
/// What a reference to a key of a policy said when the route was frozen (RN-161, RN-200; resolution of the owner on <c>PA-F2-004-43</c>): the key, the
/// <c>org.PolicyValue</c> that applied (null for the default of 03 §12.3) and its value (null when the worker had no placement that day, so no value
/// applied and 19h sends the subject to HR of the scope).
/// </summary>
/// <param name="Key">The key (<see cref="RouteRules.CorrectionApproverPolicy"/>).</param>
/// <param name="ValueId">The value of the tenant that applied, or null for the default.</param>
/// <param name="Value">The value, or null without one.</param>
internal sealed record PolicyReferenceValue(string Key, Guid? ValueId, string? Value);

/// <summary>
/// What <c>Approval.require_distinct_approvers</c> said for the worker when the instance was opened (RN-201 (3), RN-220; BLK-F2-004 part 4i-3a, recommendation
/// of the authorized assistant, comment 8218383289; <c>SUPUESTO</c> 209 of the note): its value, the <c>org.PolicyValue</c> it came from (null for the
/// default of 03 §12.3) and whether it is provisional (the worker had no placement on the date of the route, so the strictest reading, true, was taken).
/// Every resolution of the instance reads it from its frozen route, never from the policy of the day.
/// </summary>
/// <param name="ValueId">The value of the tenant that applied, or null for the default or without a placement.</param>
/// <param name="Value">Whether the same person may not decide two levels.</param>
/// <param name="Provisional">True when the worker had no placement: the value is the strictest reading, not the one of their policy.</param>
internal sealed record DistinctApproversValue(Guid? ValueId, bool Value, bool Provisional)
{
    /// <summary>The key of 03 §12.3.</summary>
    public const string Key = "Approval.require_distinct_approvers";
}

/// <summary>
/// The freezing of a route before and after the cutover of 19h to 4i (06 ENT-ApprovalRoute, «Corte de 19h a 4i»; RN-200, RN-204; BLK-F2-004 parts 4i-1
/// and 4i-3b-1). Pure.
/// </summary>
internal static class RouteFreezing
{
    /// <summary>
    /// The facts of a subject while no contract gives them (BLK-F2-004 part 4i-3b-1, <c>SUPUESTO</c> 221): none, so no condition of an optional level can be
    /// evaluated and <see cref="AfterCutover"/> fails closed on one.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, decimal> NoFacts = FrozenDictionary<string, decimal>.Empty;

    /// <summary>
    /// The route of <paramref name="route"/> frozen with its mandatory levels only (06: "antes de la marca, 4i congela cada ruta solo con sus niveles
    /// obligatorios"): the first ones of the closed set of its kind (<see cref="RouteRules.MandatoryLevels"/>), which have no condition, so no fact of the
    /// subject decides anything; an optional level a tenant configured is kept in its version and not applied.
    /// </summary>
    /// <param name="route">The version of the route in force on the date of creation of the subject.</param>
    /// <param name="policyApprover">What the key of a <see cref="LevelAssignee.PolicyReference"/> level says, resolved by the caller; null without one.</param>
    /// <param name="context">The worker, the requester, the chart and the policy of distinct approvers.</param>
    /// <exception cref="ArgumentException">The route does not start with the mandatory levels of its kind.</exception>
    public static FrozenRoute BeforeCutover(RouteConfiguration route, ApproverSpec? policyApprover, RouteContext context)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(context);
        var mandatory = StartsWithMandatory(route);
        var definition = (route with { Levels = [.. route.Levels.Take(mandatory)] }).ToDefinition(policyApprover);
        return ApprovalRoutes.Freeze(definition, NoFacts, context);
    }

    /// <summary>
    /// The route of <paramref name="route"/> frozen after the cutover (06: "después de la marca, los flujos nuevos se congelan con sus niveles opcionales
    /// activos"; part 4i-3b-1): its mandatory levels and the optional ones whose condition holds for <paramref name="facts"/>, numbered again from 1, with
    /// <see cref="ApprovalRoutes.Freeze"/>.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> 221 of the note: a condition whose fact <paramref name="facts"/> does not give is never guessed nor left out in silence (as
    /// <see cref="RouteThreshold.HoldsFor"/> would, by applying the level): the route is not frozen and the opening fails closed, with the containment of
    /// every other failure of the freezing (nothing is written and the delivery is retried until operations resumes it).
    /// </remarks>
    /// <param name="route">The version of the route in force on the date of creation of the subject.</param>
    /// <param name="policyApprover">What the key of a <see cref="LevelAssignee.PolicyReference"/> level says, resolved by the caller; null without one.</param>
    /// <param name="facts">The facts of the subject when it was created (<see cref="NoFacts"/> while no contract gives them).</param>
    /// <param name="context">The worker, the requester, the chart and the policy of distinct approvers.</param>
    /// <exception cref="ArgumentException">The route does not start with the mandatory levels of its kind.</exception>
    /// <exception cref="InvalidOperationException">An optional level has a condition on a fact the subject does not give.</exception>
    public static FrozenRoute AfterCutover(RouteConfiguration route, ApproverSpec? policyApprover, IReadOnlyDictionary<string, decimal> facts, RouteContext context)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(context);
        var mandatory = StartsWithMandatory(route);
        if (route.Levels.Skip(mandatory).Any(level => level.When is { } when && !facts.ContainsKey(when.Fact)))
        {
            throw new InvalidOperationException("An optional level of the route has a condition the facts of the subject cannot evaluate; the route is not frozen.");
        }

        return ApprovalRoutes.Freeze(route.ToDefinition(policyApprover), facts, context);
    }

    // The number of mandatory levels the route starts with; fails closed otherwise (a version saved by the API or the seed always starts with them,
    // RouteRules.Validate; anything else was written by nobody).
    private static int StartsWithMandatory(RouteConfiguration route)
    {
        var mandatory = RouteRules.MandatoryLevels(route.Kind);
        if (route.Levels.Count < mandatory.Count || route.Levels.Take(mandatory.Count).Zip(mandatory).Any(static pair => !Same(pair.First, pair.Second)))
        {
            throw new ArgumentException("A route starts with the mandatory levels of its kind, unconditional.", nameof(route));
        }

        return mandatory.Count;
    }

    private static bool Same(ConfiguredLevel level, ConfiguredLevel mandatory) =>
        level.Level == mandatory.Level && level.Assignee == mandatory.Assignee && level.User == mandatory.User
        && string.Equals(level.Policy, mandatory.Policy, StringComparison.Ordinal) && level.When is null;
}

/// <summary>
/// The canonical text of a frozen route (06 ENT-ApprovalRouteSnapshot <c>RouteJson</c>, the same shape <c>Request.RouteSnapshotJson</c> will take; BLK-F2-004
/// part 4i-1, <c>SUPUESTO</c> 189 of the note): one text for each value, without spaces, with the properties in this order.
/// </summary>
/// <remarks>
/// <c>{"levels":[{"level":1,"route":"DirectManager","policy":{"key":"Correction.employee_request_approver","valueId":null,"value":"direct_manager"},
/// "assignee":"DirectManager","employeeId":"…","userId":null}],"escalation":{…EscalationJson…},"optionalLevelsDeferred":true}</c>. <c>route</c> is what the
/// level says after its reference is resolved (what RN-205 resolves again), <c>assignee</c>, <c>employeeId</c> and <c>userId</c> who it was resolved to
/// (HR of the scope with neither id), <c>policy</c> only on the level that refers to a key, and <c>escalation</c> the canonical text of
/// <see cref="RouteJson.WriteEscalation"/>. Only ids and enumerations: never a name nor free text.
/// </remarks>
internal static class FrozenRouteJson
{
    /// <summary>The mark of a revision 0 built from the steps of a flow of 19h (06: <c>"backfilled": true</c>).</summary>
    public const string BackfilledMark = "backfilled";

    /// <summary>The mark of a revision a backfill reconstructed for a reassignment of 19h (06: <c>"reconstructed": true</c>).</summary>
    public const string ReconstructedMark = "reconstructed";

    /// <summary>The property of <c>Approval.require_distinct_approvers</c> frozen with the instance (part 4i-3a, <c>SUPUESTO</c> 209).</summary>
    public const string DistinctApproversProperty = "distinctApprovers";

    /// <summary>The canonical text of <paramref name="frozen"/>.</summary>
    /// <param name="frozen">The frozen route.</param>
    /// <param name="referenceLevel">The level of <paramref name="frozen"/> that refers to a key of a policy, or null.</param>
    /// <param name="reference">What the key said; required with <paramref name="referenceLevel"/>, and only with it.</param>
    /// <param name="optionalLevelsDeferred">True before the cutover: the optional levels were not applied (06 «Corte de 19h a 4i»).</param>
    /// <param name="distinctApprovers">
    /// <c>Approval.require_distinct_approvers</c> of the instance (part 4i-3a), written last as <c>"distinctApprovers"</c>; null leaves it out (the texts
    /// only for the texts of the tests of earlier parts: a revision 0 <c>Opened</c> without it fails closed when decided, <see cref="RequireDistinctApprovers"/>).
    /// </param>
    /// <exception cref="ArgumentException">A reference without its level, a level without its reference, or a provisional value that is not true without a valueId.</exception>
    public static string Write(
        FrozenRoute frozen, byte? referenceLevel, PolicyReferenceValue? reference, bool optionalLevelsDeferred, DistinctApproversValue? distinctApprovers = null)
    {
        ArgumentNullException.ThrowIfNull(frozen);
        if (referenceLevel.HasValue != reference is not null || (referenceLevel is { } at && frozen.Levels.All(level => level.Level != at)))
        {
            throw new ArgumentException("A reference to a policy names its level of the frozen route.", nameof(reference));
        }

        if (distinctApprovers is { Provisional: true } && (!distinctApprovers.Value || distinctApprovers.ValueId is not null))
        {
            // Part 4i-3a (comment 8230320059): the shape RequireDistinctApprovers accredits; ApprovalRoute.DistinctApprovers never gives another one.
            throw new ArgumentException("A provisional require_distinct_approvers is true without a valueId.", nameof(distinctApprovers));
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("levels");
            foreach (var level in frozen.Levels)
            {
                writer.WriteStartObject();
                writer.WriteNumber("level", level.Level);
                writer.WriteString("route", level.Spec.Kind.ToString());
                if (level.Spec.SpecificUser?.User is { } named)
                {
                    writer.WriteString("routeUserId", Id(named.Value));
                }

                if (level.Level == referenceLevel)
                {
                    writer.WriteStartObject("policy");
                    writer.WriteString("key", reference!.Key);
                    Nullable(writer, "valueId", reference.ValueId is { } valueId ? Id(valueId) : null);
                    Nullable(writer, "value", reference.Value);
                    writer.WriteEndObject();
                }

                writer.WriteString("assignee", level.Assignment.Kind.ToString());
                var person = level.Assignment.Kind == ApproverKind.HrOfScope ? null : level.Assignment.Approver;
                Nullable(writer, "employeeId", person?.Employee is { } employee ? Id(employee.Value) : null);
                Nullable(writer, "userId", person?.User is { } user ? Id(user.Value) : null);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WritePropertyName("escalation");
            writer.WriteRawValue(RouteJson.WriteEscalation(frozen.Escalation), skipInputValidation: true);
            writer.WriteBoolean("optionalLevelsDeferred", optionalLevelsDeferred);
            if (distinctApprovers is not null)
            {
                writer.WriteStartObject(DistinctApproversProperty);
                writer.WriteString("key", DistinctApproversValue.Key);
                Nullable(writer, "valueId", distinctApprovers.ValueId is { } valueId ? Id(valueId) : null);
                writer.WriteBoolean("value", distinctApprovers.Value);
                writer.WriteBoolean("provisional", distinctApprovers.Provisional);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// <c>Approval.require_distinct_approvers</c> of an instance, as its frozen route keeps it (part 4i-3a, <c>SUPUESTO</c> 209 and 216 of the note;
    /// recommendation of the authorized assistant, comment 8230320059): always read from the revision 0, never from a later one, and accredited whole. The
    /// <c>"distinctApprovers"</c> of the revision 0 is an object with exactly <c>key</c> (<see cref="DistinctApproversValue.Key"/>), <c>valueId</c> (null or
    /// an id), <c>value</c> and <c>provisional</c> (booleans), where a provisional value is <c>true</c> without <c>valueId</c> and a value with
    /// <c>valueId</c> is not provisional; every later revision carries the identical object (the same value and provenance) or, when the revision 0 has
    /// none, none. Only a revision 0 <c>Backfilled</c> (the accredited shape of the backfill, with its mark) may lack it, and then it reads <c>true</c>, the
    /// strictest reading (RN-201 (3)); a revision 0 <c>Opened</c> without it, or a <c>Backfilled</c> one with it, fails closed (no environment turned
    /// <c>Approvals:FreezeRoutes</c> on before part 4i-3a, and the backfill never writes it). Pure.
    /// </summary>
    /// <param name="rootJson">The canonical text of the revision 0 of the instance.</param>
    /// <param name="rootBackfilled">Whether the revision 0 is <c>Backfilled</c> (otherwise <c>Opened</c>).</param>
    /// <param name="laterRevisions">The canonical texts of every later revision of the instance.</param>
    /// <exception cref="ArgumentException">Any shape other than the accredited ones (it fails closed).</exception>
    public static bool RequireDistinctApprovers(string rootJson, bool rootBackfilled, IEnumerable<string> laterRevisions)
    {
        ArgumentNullException.ThrowIfNull(laterRevisions);
        var root = Root(rootJson);
        var marked = root.TryGetPropertyValue(BackfilledMark, out var mark) && mark is JsonValue flag && flag.GetValueKind() == JsonValueKind.True;
        if (marked != rootBackfilled || (!marked && root.ContainsKey(BackfilledMark)))
        {
            throw new ArgumentException("The revision 0 of an instance carries the mark of the backfill exactly when it is Backfilled.", nameof(rootJson));
        }

        var frozen = DistinctApproversOf(root);
        if (frozen is null != rootBackfilled)
        {
            throw new ArgumentException("Only a revision 0 Backfilled lacks the frozen require_distinct_approvers, and it never carries it.", nameof(rootJson));
        }

        if (laterRevisions.Any(text => DistinctApproversOf(Root(text)) != frozen))
        {
            throw new ArgumentException("Every revision of an instance keeps the require_distinct_approvers of its revision 0.", nameof(laterRevisions));
        }

        return frozen?.Value ?? true;
    }

    // The "distinctApprovers" of a frozen route, accredited whole, or null without it.
    private static DistinctApproversValue? DistinctApproversOf(JsonObject root)
    {
        if (!root.TryGetPropertyValue(DistinctApproversProperty, out var node))
        {
            return null;
        }

        if (node is not JsonObject distinct || distinct.Count != 4
            || distinct["key"] is not JsonValue key || key.GetValueKind() != JsonValueKind.String
            || !string.Equals(key.GetValue<string>(), DistinctApproversValue.Key, StringComparison.Ordinal)
            || !distinct.TryGetPropertyValue("valueId", out var valueIdNode)
            || Boolean(distinct["value"]) is not { } value
            || Boolean(distinct["provisional"]) is not { } provisional)
        {
            throw new ArgumentException("The frozen require_distinct_approvers has exactly its key, valueId, boolean value and boolean provisional.");
        }

        Guid? valueId = valueIdNode switch
        {
            null => null,
            JsonValue text when text.GetValueKind() == JsonValueKind.String && Guid.TryParseExact(text.GetValue<string>(), "D", out var id) => id,
            _ => throw new ArgumentException("The valueId of the frozen require_distinct_approvers is an id or null."),
        };
        if (provisional && (!value || valueId is not null))
        {
            throw new ArgumentException("A provisional require_distinct_approvers is true without a valueId, and one with a valueId is not provisional.");
        }

        return new DistinctApproversValue(valueId, value, provisional);
    }

    private static bool? Boolean(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? value.GetValue<bool>() : null;

    private static JsonObject Root(string routeJson)
    {
        ArgumentNullException.ThrowIfNull(routeJson);
        return JsonNode.Parse(routeJson) as JsonObject ?? throw new ArgumentException("A frozen route is an object.", nameof(routeJson));
    }

    /// <summary>
    /// The canonical text of the next revision of a frozen route after a resolution again of RN-205 (06 ENT-ApprovalRouteSnapshot, "copia sin cambios los
    /// niveles ya decididos [...] y solo resuelve otra vez los pendientes"; BLK-F2-004 part 4i-2a, <c>SUPUESTO</c> 198 of the note): the text of the
    /// revision before, with only <c>assignee</c>, <c>employeeId</c> and <c>userId</c> of <paramref name="level"/> changed to <paramref name="next"/>. What
    /// the level says (<c>route</c>, <c>routeUserId</c>, <c>policy</c>), the other levels, the rule of escalation and <c>optionalLevelsDeferred</c> stay as
    /// they were, in the same order, so the text is the one <see cref="Write"/> gives for the same route with that approver. Pure.
    /// </summary>
    /// <param name="routeJson">The canonical text of the current revision (<see cref="Write"/>).</param>
    /// <param name="level">The level of the pending step that is replaced.</param>
    /// <param name="next">Who the new step waits for; a frozen route never keeps a delegation.</param>
    /// <exception cref="ArgumentException">A text that is not a frozen route, or one without <paramref name="level"/> (it fails closed).</exception>
    public static string Reassign(string routeJson, byte level, Assignment next)
    {
        ArgumentNullException.ThrowIfNull(routeJson);
        ArgumentNullException.ThrowIfNull(next);
        var root = JsonNode.Parse(routeJson) as JsonObject ?? throw new ArgumentException("A frozen route is an object.", nameof(routeJson));
        var matches = (root["levels"] as JsonArray)?.OfType<JsonObject>()
            .Where(node => node["level"] is JsonValue value && value.TryGetValue<int>(out var number) && number == level)
            .Take(2)
            .ToList();
        if (matches is not [var target])
        {
            throw new ArgumentException("The frozen route has the level of the step once.", nameof(level));
        }

        var person = next.Kind == ApproverKind.HrOfScope ? null : next.Approver;
        target["assignee"] = next.Kind.ToString();
        target["employeeId"] = person?.Employee is { } employee ? Id(employee.Value) : null;
        target["userId"] = person?.User is { } user ? Id(user.Value) : null;

        // A revision ManagerChanged is observed, never reconstructed (part 4i-2b, SUPUESTO 205): the mark of a reconstruction says how its own row was made.
        root.Remove(ReconstructedMark);
        return root.ToJsonString();
    }

    /// <summary>
    /// The canonical text of the revision 0 <c>Backfilled</c> of a flow that 19h opened (06 ENT-ApprovalStep, «Flujos en curso al desplegar 4i»; BLK-F2-004
    /// part 4i-2b, <c>SUPUESTO</c> 203 of the note): built only from the pending steps that already exist, each level with its <c>assignee</c>,
    /// <c>employeeId</c> and <c>userId</c>, and <c>"backfilled":true</c>; no <c>route</c> (the configured route of then is not reconstructed), no rule of
    /// escalation and no <c>policy</c> (06: "sin <c>Id</c> de <c>org.PolicyValue</c> ni valor"). Pure.
    /// </summary>
    /// <remarks><c>{"levels":[{"level":1,"assignee":"DirectManager","employeeId":"…","userId":null}],"backfilled":true}</c>.</remarks>
    /// <param name="levels">Each level with who its step waits for, without its delegation; at least one, each level once.</param>
    /// <exception cref="ArgumentException">No level, or a level twice.</exception>
    public static string Backfilled(IReadOnlyList<(byte Level, Assignment Assignment)> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        if (levels.Count == 0 || levels.Select(static level => level.Level).Distinct().Count() != levels.Count)
        {
            throw new ArgumentException("A backfilled route has each level of its pending steps once.", nameof(levels));
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("levels");
            foreach (var (level, assignment) in levels.OrderBy(static level => level.Level))
            {
                writer.WriteStartObject();
                writer.WriteNumber("level", level);
                writer.WriteString("assignee", assignment.Kind.ToString());
                var person = assignment.Kind == ApproverKind.HrOfScope ? null : assignment.Approver;
                Nullable(writer, "employeeId", person?.Employee is { } employee ? Id(employee.Value) : null);
                Nullable(writer, "userId", person?.User is { } user ? Id(user.Value) : null);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteBoolean(BackfilledMark, true);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// The canonical text of a revision <c>BackfilledReassignment</c> (06 ENT-ApprovalStep, «La ruta congelada se conserva»; BLK-F2-004 part 4i-2b): the
    /// text of the revision before copied whole, with only the approver of <paramref name="level"/> changed to <paramref name="next"/> (as
    /// <see cref="Reassign"/>), and <c>"reconstructed":true</c> last. The rule of escalation, the reference to the policy, the other levels and
    /// <c>"backfilled"</c> stay as they were: a revision before without a rule (a <c>Backfilled</c> one) stays without it. Pure.
    /// </summary>
    /// <exception cref="ArgumentException">A text that is not a frozen route, or one without <paramref name="level"/> (it fails closed).</exception>
    public static string Reconstruct(string routeJson, byte level, Assignment next)
    {
        var root = (JsonObject)JsonNode.Parse(Reassign(routeJson, level, next))!;
        root[ReconstructedMark] = true;
        return root.ToJsonString();
    }

    private static string Id(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static void Nullable(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }
}
