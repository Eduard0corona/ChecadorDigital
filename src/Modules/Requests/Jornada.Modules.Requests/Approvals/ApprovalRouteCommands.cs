using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// A level of a route on the wire (06 ENT-ApprovalRoute <c>LevelsJson</c>): <c>{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10}}}</c>, with
/// <c>userId</c> only in a <c>SpecificUser</c> and <c>policy</c> only in a <c>PolicyReference</c>. The same shape is received and answered; what is absent
/// is not written in an answer.
/// </summary>
/// <param name="Level">Its number: 1…n in order, without gaps.</param>
/// <param name="Assignee">One of <c>DirectManager</c>, <c>ManagerOfManager</c>, <c>HrOfScope</c>, <c>SpecificUser</c> or <c>PolicyReference</c>.</param>
/// <param name="UserId">The user of a <c>SpecificUser</c>: an active member of the organization.</param>
/// <param name="Policy">The key of a <c>PolicyReference</c>: <c>Correction.employee_request_approver</c>, only in level 1 of <c>PunchCorrection</c>.</param>
/// <param name="When">The threshold of an optional level: one fact of the catalogue of the kind with <c>gt</c>, a whole number.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApprovalRouteLevel(
    int? Level,
    string? Assignee,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? UserId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Policy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, ApprovalRouteThreshold>? When);

/// <summary>A threshold of a level (06: <c>{"gt":n}</c>, strictly greater than).</summary>
/// <param name="Gt">The value the fact of the subject must exceed: a whole number from 0 to 2147483647.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApprovalRouteThreshold(decimal? Gt);

/// <summary>
/// The escalation of a route on the wire (06 ENT-ApprovalRoute <c>EscalationJson</c>): <c>{"mode":"Escalation","window":"PT48H","clock":"Business",
/// "destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":null}</c> or <c>{"mode":"NoticeOnly","notify":"HrOfScope"}</c>.
/// </summary>
/// <param name="Mode"><c>Escalation</c> or <c>NoticeOnly</c> (only <c>MedicalLeave</c>).</param>
/// <param name="Window">The window of RN-203, an ISO 8601 duration of hours and minutes (<c>PT48H</c>, <c>PT1H30M</c>); only in <c>Escalation</c>.</param>
/// <param name="Clock"><c>Natural</c> or <c>Business</c>; only in <c>Escalation</c>.</param>
/// <param name="Destinations">1 or 2 of <c>ManagerOfManager</c> and <c>HrOfScope</c>, without repeats; only in <c>Escalation</c>.</param>
/// <param name="LeadBeforeStart">The lead before the requested start (<c>PT60M</c>); only in the three permissions.</param>
/// <param name="Notify">Who a notice reaches: <c>HrOfScope</c>; only in <c>NoticeOnly</c>.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApprovalRouteEscalation(
    string? Mode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Window,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Clock,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Destinations,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LeadBeforeStart,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notify);

/// <summary>
/// The body of <c>POST /approval-routes</c>: version 1 of the route of a kind at a scope that has none (<c>SUPUESTO</c> 148 of the note: 07 names the
/// operation without its body, so it carries the columns of 06 ENT-ApprovalRoute that a person chooses).
/// </summary>
/// <param name="SubjectKind">The kind of subject, by the names of 06.</param>
/// <param name="ScopeType"><c>Tenant</c>, <c>Employer</c> or <c>PolicyGroup</c>.</param>
/// <param name="ScopeId">The employer or the group of policies; absent for the tenant.</param>
/// <param name="ValidFrom">The first day, <c>YYYY-MM-DD</c>: after today in the zone of the tenant.</param>
/// <param name="Levels">The levels.</param>
/// <param name="Escalation">The escalation or the notice.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApprovalRouteDraft(
    string? SubjectKind,
    string? ScopeType,
    Guid? ScopeId,
    string? ValidFrom,
    IReadOnlyList<ApprovalRouteLevel>? Levels,
    ApprovalRouteEscalation? Escalation);

/// <summary>The body of <c>PUT /approval-routes/{id}</c>: the next version of the route of <c>{id}</c>, with the kind and the scope of that one.</summary>
/// <param name="ValidFrom">The first day, <c>YYYY-MM-DD</c>: after today in the zone of the tenant and after the first day of the version it replaces.</param>
/// <param name="Levels">The levels.</param>
/// <param name="Escalation">The escalation or the notice.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApprovalRouteVersionDraft(string? ValidFrom, IReadOnlyList<ApprovalRouteLevel>? Levels, ApprovalRouteEscalation? Escalation);

/// <summary>A version of a route as the API gives it (07 API-Admin-Policies <c>/approval-routes</c>).</summary>
/// <param name="Id">The version.</param>
/// <param name="SubjectKind">The kind of subject.</param>
/// <param name="ScopeType">The kind of scope.</param>
/// <param name="ScopeId">The employer or the group; null for the tenant.</param>
/// <param name="Version">1, 2, … within its kind and scope.</param>
/// <param name="ValidFrom">The first day it applies (<c>YYYY-MM-DD</c>).</param>
/// <param name="ValidTo">The first day it no longer applies, or null while it is the last one.</param>
/// <param name="Levels">Its levels, in the canonical form.</param>
/// <param name="Escalation">Its escalation or notice, in the canonical form.</param>
/// <param name="AppliesAfterCutover">
/// Whether it activates an optional level that applies only to the flows opened after the cutover from 19h to 4i (06 ENT-ApprovalRoute, «Configuración
/// antes de la marca»).
/// </param>
/// <param name="Note">The note of <paramref name="AppliesAfterCutover"/>, in Spanish; null when it is false.</param>
/// <param name="ETag">The version of the row, for the <c>If-Match</c> of the next version; <c>etag</c> on the wire.</param>
internal sealed record ApprovalRouteView(
    Guid Id,
    string SubjectKind,
    string ScopeType,
    Guid? ScopeId,
    int Version,
    string ValidFrom,
    string? ValidTo,
    IReadOnlyList<ApprovalRouteLevel> Levels,
    ApprovalRouteEscalation Escalation,
    bool AppliesAfterCutover,
    string? Note,
    [property: JsonPropertyName("etag")] string ETag);

/// <summary>One page of versions of routes.</summary>
/// <param name="Items">The versions by kind, scope, first day and id.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record ApprovalRoutePage(IReadOnlyList<ApprovalRouteView> Items, string? NextCursor);

/// <summary>Creates version 1 of the route of a kind at a scope (07 <c>POST /approval-routes</c>, <c>Policy.Configure</c>; BLK-F2-004 part 4h-2a).</summary>
/// <param name="Person">Who creates it.</param>
/// <param name="Draft">The body.</param>
internal sealed record CreateApprovalRouteCommand(UserId Person, ApprovalRouteDraft Draft) : ICommand<ApprovalRouteView>;

/// <summary>Creates the next version of the route of <paramref name="RouteId"/> and closes it (07 <c>PUT /approval-routes/{id}</c>).</summary>
/// <param name="Person">Who creates it.</param>
/// <param name="RouteId">The last version of the route.</param>
/// <param name="IfMatch">The <c>etag</c> of that version (07 §1.6: mandatory).</param>
/// <param name="Draft">The body.</param>
internal sealed record CreateApprovalRouteVersionCommand(UserId Person, Guid RouteId, string? IfMatch, ApprovalRouteVersionDraft Draft) : ICommand<ApprovalRouteView>;

/// <summary>Reads the versions of the routes (07 <c>GET /approval-routes</c>).</summary>
/// <param name="SubjectKind">Only this kind.</param>
/// <param name="ScopeType">Only this kind of scope.</param>
/// <param name="ScopeId">Only this employer or group.</param>
/// <param name="Date">Only the versions in force that day (<c>YYYY-MM-DD</c>).</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListApprovalRoutesQuery(string? SubjectKind, string? ScopeType, Guid? ScopeId, string? Date, int? Limit, string? Cursor) : IQuery<ApprovalRoutePage>;

/// <summary>
/// What the commands and the query of the routes share: reading the wire into a <see cref="RouteConfiguration"/> (the API normalizes what it receives and
/// stores the canonical text, <c>SUPUESTO</c> 140), the first day a new version may take, and the view of a row.
/// </summary>
internal static partial class ApprovalRouteRules
{
    public const string SubjectKindField = "subjectKind";
    public const string ScopeTypeField = "scopeType";
    public const string ScopeIdField = "scopeId";
    public const string ValidFromField = "validFrom";

    /// <summary>409: the kind already has a route at that scope; a change is a new version (<c>PUT</c>). <c>SUPUESTO</c> 150: new, proposed in 07 §1.3.</summary>
    public const string RouteExists = "ApprovalRouteExists";

    /// <summary>409: the first day is not after the one of the version it replaces, as the policies answer (<c>EffectiveDateConflict</c>).</summary>
    public const string EffectiveDateConflict = "EffectiveDateConflict";

    /// <summary>
    /// 409: version 1 of the scope <c>Tenant</c> of a kind before the seed, starting after the date of creation of the tenant (part 4h-2b-3b; resolution of
    /// <c>PA-F2-004-58</c>). The seed would then skip the kind and the days in between would have no route. New, proposed in 07 §1.3.
    /// </summary>
    public const string RoutesNotProvisioned = "ApprovalRoutesNotProvisioned";

    /// <summary>07 §1.3: <c>{id}</c> already has a later version.</summary>
    public const string InvalidStateTransition = "InvalidStateTransition";

    /// <summary>The note of a version that activates an optional level before the cutover (06 ENT-ApprovalRoute, «Configuración antes de la marca»).</summary>
    public const string CutoverNote =
        "El nivel opcional se guarda en esta versión y se aplica solo a los flujos que se abran después del corte de aprobaciones de varios niveles.";

    private static readonly FrozenDictionary<string, RouteSubjectKind> Kinds =
        Enum.GetValues<RouteSubjectKind>().ToFrozenDictionary(static kind => kind.ToString(), StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, RouteScopeType> Scopes =
        Enum.GetValues<RouteScopeType>().ToFrozenDictionary(static scope => scope.ToString(), StringComparer.Ordinal);

    /// <summary>A kind by its exact name, or null.</summary>
    public static RouteSubjectKind? Kind(string? name) => name is not null && Kinds.TryGetValue(name, out var kind) ? kind : null;

    /// <summary>A kind of scope by its exact name, or null.</summary>
    public static RouteScopeType? Scope(string? name) => name is not null && Scopes.TryGetValue(name, out var scope) ? scope : null;

    /// <summary>
    /// The levels and the escalation of the wire as a route of <paramref name="kind"/>, with every reason it is refused in the field of 07 (the shape here,
    /// then <see cref="RouteRules.Validate"/>); the route is null when it has any.
    /// </summary>
    public static (RouteConfiguration? Route, List<Error> Errors) Read(RouteSubjectKind kind, IReadOnlyList<ApprovalRouteLevel>? levels, ApprovalRouteEscalation? escalation)
    {
        List<Error> errors = [];
        var configured = ReadLevels(levels, errors);
        var rule = ReadEscalation(escalation, errors);
        if (configured is null || rule is null || errors.Count > 0)
        {
            return (null, errors);
        }

        var route = new RouteConfiguration(kind, configured, rule);
        errors.AddRange(RouteRules.Validate(route).Select(static violation => Invalid(violation.Field, violation.Message)));
        return (errors.Count == 0 ? route : null, errors);
    }

    /// <summary>Whether the route activates a level beyond its mandatory ones (<c>PA-F2-004-44</c>), which applies only after the cutover.</summary>
    public static bool ActivatesOptional(RouteConfiguration route) => route.Levels.Count > RouteRules.MandatoryLevels(route.Kind).Count;

    /// <summary>The view of a row, which holds the canonical texts (a row that does not fails closed).</summary>
    public static ApprovalRouteView View(ApprovalRouteRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var kind = Enum.Parse<RouteSubjectKind>(row.SubjectKind);
        var levels = RouteJson.ReadLevels(row.LevelsJson);
        var escalation = RouteJson.ReadEscalation(row.EscalationJson);
        if (levels is null || escalation is null)
        {
            throw new InvalidOperationException($"The route {row.Id} does not hold the canonical texts of 06 ENT-ApprovalRoute.");
        }

        var after = ActivatesOptional(new RouteConfiguration(kind, levels, escalation));
        return new ApprovalRouteView(
            row.Id,
            row.SubjectKind,
            row.ScopeType,
            row.ScopeId,
            row.Version,
            ApprovalDelegationRules.Text(ApprovalDelegationRules.Local(row.ValidFrom)),
            row.ValidTo is { } end ? ApprovalDelegationRules.Text(ApprovalDelegationRules.Local(end)) : null,
            [.. levels.Select(Wire)],
            Wire(escalation),
            after,
            after ? CutoverNote : null,
            EntityTags.Format(row.RowVersion));
    }

    /// <summary>The lock of one route (a kind at a scope), so reading its last version and inserting the next one are one step.</summary>
    public static string Lock(TenantId tenant, string kind, string scopeType, Guid? scopeId) =>
        string.Create(CultureInfo.InvariantCulture, $"req.ApprovalRoute/{tenant.Value:N}/{kind}/{scopeType}/{(scopeId is { } id ? id.ToString("N") : "-")}");

    /// <summary>The users of the <c>SpecificUser</c> levels, with the index of their level.</summary>
    public static IEnumerable<(int Index, UserId User)> Users(RouteConfiguration route) =>
        route.Levels.Select(static (level, index) => (index, level.User)).Where(static pair => pair.User.HasValue).Select(static pair => (pair.index, pair.User!.Value));

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    /// <summary>Several errors of fields as one answer, as the validators of a command give them (400 <c>ValidationFailed</c>).</summary>
    public static Error Merge(IEnumerable<Error> errors) => Error.Validation(
        ErrorCodes.ValidationFailed,
        "Uno o más campos no son válidos.",
        errors.SelectMany(static error => error.FieldErrors ?? new Dictionary<string, string[]>())
            .GroupBy(static pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.SelectMany(static pair => pair.Value).ToArray(), StringComparer.Ordinal));

    /// <summary>The audit of a new version: ids, codes, dates and the canonical texts, which name no person but by id.</summary>
    public static AuditRecord Created(ApprovalRouteRecord row) => new(ApprovalRouteCreatedAction, "ApprovalRoute", row.Id.ToString("D"))
    {
        Scope = new JsonObject { ["subjectKind"] = row.SubjectKind, ["scopeType"] = row.ScopeType, ["scopeId"] = row.ScopeId?.ToString("D") },
        Changes =
        [
            AuditChange.Plain("Version", null, row.Version),
            AuditChange.Plain("ValidFrom", null, ApprovalDelegationRules.Text(ApprovalDelegationRules.Local(row.ValidFrom))),
            AuditChange.Plain("LevelsJson", null, row.LevelsJson),
            AuditChange.Plain("EscalationJson", null, row.EscalationJson),
        ],
    };

    /// <summary>The action of 06 ENT-AuditEntry for a new version of a route.</summary>
    public const string ApprovalRouteCreatedAction = "ApprovalRouteCreated";

    /// <summary>The action of 06 ENT-AuditEntry for a version closed by the next one.</summary>
    public const string ApprovalRouteEndedAction = "ApprovalRouteEnded";

    private static List<ConfiguredLevel>? ReadLevels(IReadOnlyList<ApprovalRouteLevel>? levels, List<Error> errors)
    {
        if (levels is not { Count: > 0 })
        {
            errors.Add(Invalid("levels", "Una ruta tiene al menos un nivel."));
            return null;
        }

        List<ConfiguredLevel> configured = [];
        for (var index = 0; index < levels.Count; index++)
        {
            var field = $"levels[{index}]";
            if (levels[index] is not { } level)
            {
                errors.Add(Invalid(field, "Cada nivel es un objeto."));
                continue;
            }

            var before = errors.Count;
            if (level.Level is not (>= 1 and <= byte.MaxValue))
            {
                errors.Add(Invalid($"{field}.level", "El número del nivel es 1, 2, …"));
            }

            var assignee = Exact<LevelAssignee>(level.Assignee);
            if (assignee is null)
            {
                errors.Add(Invalid($"{field}.assignee", $"El aprobador es uno de: {string.Join(", ", Enum.GetNames<LevelAssignee>())}."));
            }
            else
            {
                if (level.UserId == Guid.Empty)
                {
                    errors.Add(Invalid($"{field}.userId", "El userId no puede ser el UUID vacío."));
                }
                else if ((assignee == LevelAssignee.SpecificUser) != level.UserId.HasValue)
                {
                    errors.Add(Invalid($"{field}.userId", "Solo un nivel SpecificUser lleva userId, y siempre."));
                }

                if (level.Policy is { Length: 0 })
                {
                    errors.Add(Invalid($"{field}.policy", "La policy no puede ir vacía."));
                }
                else if ((assignee == LevelAssignee.PolicyReference) != level.Policy is not null)
                {
                    errors.Add(Invalid($"{field}.policy", "Solo un nivel PolicyReference lleva policy, y siempre."));
                }
            }

            RouteThreshold? when = null;
            if (level.When is { } condition)
            {
                if (condition.Count != 1 || condition.Single() is not { Value.Gt: { } gt } fact || fact.Key.Length == 0)
                {
                    errors.Add(Invalid($"{field}.when", "El umbral es {\"<dato>\":{\"gt\":n}}, con un solo dato."));
                }
                else
                {
                    when = new RouteThreshold(fact.Key, gt);
                }
            }

            if (errors.Count == before)
            {
                configured.Add(new ConfiguredLevel(
                    (byte)level.Level!.Value, assignee!.Value, level.UserId is { } id ? SharedKernel.UserId.From(id) : null, level.Policy, when));
            }
        }

        return configured;
    }

    private static EscalationRule? ReadEscalation(ApprovalRouteEscalation? escalation, List<Error> errors)
    {
        if (escalation is null)
        {
            errors.Add(Invalid("escalation", "Falta el escalamiento de la ruta."));
            return null;
        }

        if (escalation.Mode == nameof(EscalationMode.NoticeOnly))
        {
            if (escalation.Window is not null || escalation.Clock is not null || escalation.Destinations is not null || escalation.LeadBeforeStart is not null)
            {
                errors.Add(Invalid("escalation.mode", "El aviso sin escalamiento (NoticeOnly) no lleva window, clock, destinations ni leadBeforeStart."));
                return null;
            }

            if (Approver(escalation.Notify) is not { } notify)
            {
                errors.Add(Invalid("escalation.notify", "El aviso dice a quién llega: HrOfScope."));
                return null;
            }

            return EscalationRule.NoticeOnly(new ApproverSpec(notify));
        }

        if (escalation.Mode != nameof(EscalationMode.Escalation))
        {
            errors.Add(Invalid("escalation.mode", "El modo es Escalation o NoticeOnly."));
            return null;
        }

        var before = errors.Count;
        if (escalation.Notify is not null)
        {
            errors.Add(Invalid("escalation.notify", "Solo el aviso sin escalamiento (NoticeOnly) lleva notify."));
        }

        var window = Duration(escalation.Window);
        if (window is null)
        {
            errors.Add(Invalid("escalation.window", "El plazo es una duración ISO 8601 de horas y minutos, como PT48H o PT1H30M."));
        }
        else if (window <= NodaTime.Duration.Zero)
        {
            errors.Add(Invalid("escalation.window", "El plazo es una duración positiva."));
        }

        var clock = Exact<EscalationClock>(escalation.Clock);
        if (clock is null)
        {
            errors.Add(Invalid("escalation.clock", "El reloj es Natural o Business."));
        }

        List<ApproverSpec> destinations = [];
        foreach (var name in escalation.Destinations ?? [])
        {
            if (Approver(name) is { } destination)
            {
                destinations.Add(new ApproverSpec(destination));
            }
            else
            {
                errors.Add(Invalid("escalation.destinations", "Los destinos son ManagerOfManager y HrOfScope."));
                break;
            }
        }

        var lead = escalation.LeadBeforeStart is null ? null : Duration(escalation.LeadBeforeStart);
        if (escalation.LeadBeforeStart is not null && lead is null)
        {
            errors.Add(Invalid("escalation.leadBeforeStart", "La anticipación es una duración ISO 8601 de minutos, como PT60M."));
        }

        return errors.Count == before ? new EscalationRule(window!.Value, clock!.Value, destinations, lead) : null;
    }

    // A destination or a notice names a kind, never a person: a specific user is not one of them (06 names only ManagerOfManager and HrOfScope).
    private static ApproverKind? Approver(string? name) => Exact<ApproverKind>(name) is { } kind and not ApproverKind.SpecificUser ? kind : null;

    // A value of a vocabulary by its exact name only: Enum.TryParse would also take a number, another case, spaces or "A, B" (the syntax of flags).
    private static T? Exact<T>(string? name)
        where T : struct, Enum =>
        name is not null && Enum.GetNames<T>().Contains(name, StringComparer.Ordinal) ? Enum.Parse<T>(name) : null;

    // An ISO 8601 duration of hours, minutes and seconds (PT48H, PT1H30M, PT60M, PT90S), each with at most nine digits so it never overflows. The seconds
    // are read so the validation says the window or the lead is whole minutes (RouteRules) instead of a mistake of format; days are not hours of a clock.
    private static Duration? Duration(string? text)
    {
        if (text is null || DurationText().Match(text) is not { Success: true } match || text == "PT")
        {
            return null;
        }

        long Part(string name) => match.Groups[name].Success ? long.Parse(match.Groups[name].Value, CultureInfo.InvariantCulture) : 0;
        return NodaTime.Duration.FromHours(Part("h")) + NodaTime.Duration.FromMinutes(Part("m")) + NodaTime.Duration.FromSeconds(Part("s"));
    }

    [GeneratedRegex(@"^PT(?:(?<h>[0-9]{1,9})H)?(?:(?<m>[0-9]{1,9})M)?(?:(?<s>[0-9]{1,9})S)?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex DurationText();

    /// <summary>A configured level on the wire, as the API answers it.</summary>
    public static ApprovalRouteLevel Wire(ConfiguredLevel level) => new(
        level.Level,
        level.Assignee.ToString(),
        level.User?.Value,
        level.Policy,
        level.When is { } when ? new Dictionary<string, ApprovalRouteThreshold>(StringComparer.Ordinal) { [when.Fact] = new(when.GreaterThan) } : null);

    /// <summary>An escalation or a notice on the wire, as the API answers it.</summary>
    public static ApprovalRouteEscalation Wire(EscalationRule rule) => rule.Mode == EscalationMode.NoticeOnly
        ? new(rule.Mode.ToString(), null, null, null, null, rule.Notify!.Kind.ToString())
        : new(
            rule.Mode.ToString(),
            RouteJson.WriteWindow(rule.Window),
            rule.Clock.ToString(),
            [.. rule.Destinations.Select(static destination => destination.Kind.ToString())],
            rule.LeadBeforeStart is { } lead ? RouteJson.WriteLead(lead) : null,
            null);
}

/// <summary>The shape of a new route; the messages are in es-MX and never repeat what was sent.</summary>
internal sealed class CreateApprovalRouteValidator : IValidator<CreateApprovalRouteCommand>
{
    public IReadOnlyList<Error> Validate(CreateApprovalRouteCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [ApprovalRouteRules.Invalid("body", "Falta el cuerpo de la ruta.")];
        }

        List<Error> errors = [];
        var kind = ApprovalRouteRules.Kind(draft.SubjectKind);
        if (kind is null)
        {
            errors.Add(ApprovalRouteRules.Invalid(ApprovalRouteRules.SubjectKindField, "El tipo de solicitud es uno de los de la ruta, por su nombre exacto."));
        }

        switch (ApprovalRouteRules.Scope(draft.ScopeType))
        {
            case null:
                errors.Add(ApprovalRouteRules.Invalid(ApprovalRouteRules.ScopeTypeField, "El alcance es Tenant, Employer o PolicyGroup."));
                break;
            case RouteScopeType.Tenant when draft.ScopeId is not null:
                errors.Add(ApprovalRouteRules.Invalid(ApprovalRouteRules.ScopeIdField, "La ruta de la organización no lleva scopeId."));
                break;
            case not RouteScopeType.Tenant when draft.ScopeId is not { } id || id == Guid.Empty:
                errors.Add(ApprovalRouteRules.Invalid(ApprovalRouteRules.ScopeIdField, "Indica la razón social o el grupo de políticas (scopeId)."));
                break;
        }

        if (ApprovalDelegationRules.Date(draft.ValidFrom) is not { Year: >= 1 })
        {
            errors.Add(ApprovalRouteRules.Invalid(ApprovalRouteRules.ValidFromField, "El primer día debe ser una fecha AAAA-MM-DD."));
        }

        if (kind is { } known)
        {
            errors.AddRange(ApprovalRouteRules.Read(known, draft.Levels, draft.Escalation).Errors);
        }

        return errors;
    }
}

/// <summary>The shape of a new version: its kind is the one of the route of <c>{id}</c>, so the levels are checked by the handler.</summary>
internal sealed class CreateApprovalRouteVersionValidator : IValidator<CreateApprovalRouteVersionCommand>
{
    public IReadOnlyList<Error> Validate(CreateApprovalRouteVersionCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [ApprovalRouteRules.Invalid("body", "Falta el cuerpo de la versión.")];
        }

        return ApprovalDelegationRules.Date(draft.ValidFrom) is not { Year: >= 1 }
            ? [ApprovalRouteRules.Invalid(ApprovalRouteRules.ValidFromField, "El primer día debe ser una fecha AAAA-MM-DD.")]
            : [];
    }
}

/// <summary>
/// Saves versions of the routes of approval (RF-ADM-009, RN-200, RN-203; 06 ENT-ApprovalRoute, «Versiones y vigencias» and «Validación en servidor»): the
/// shape and the class of each level (<see cref="RouteRules"/>), the employer or the group of the scope (404 when it is not of the tenant), the user of a
/// <c>SpecificUser</c> (404 when it is not an active member), and the first day after today in the zone of the tenant (<see cref="TenantCalendar"/>,
/// part 4h-2b-1). Under the lock of the route, a new
/// version follows the last one, closes it on its first day (only <c>ValidTo</c>, <c>UpdatedAtUtc</c> and <c>UpdatedByUserId</c> change) and never
/// overlaps it; the entries of the audit log, last.
/// </summary>
internal sealed class ApprovalRouteWriter(
    RequestsDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IOrganizationQueries organization,
    IAuditTrail audit,
    TenantCalendar calendar,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<CreateApprovalRouteCommand, ApprovalRouteView>, ICommandHandler<CreateApprovalRouteVersionCommand, ApprovalRouteView>
{
    public async Task<Result<ApprovalRouteView>> Handle(CreateApprovalRouteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var kind = ApprovalRouteRules.Kind(draft.SubjectKind)!.Value;
        var scope = ApprovalRouteRules.Scope(draft.ScopeType)!.Value;
        var scopeId = scope == RouteScopeType.Tenant ? null : draft.ScopeId;
        var exists = scope switch
        {
            RouteScopeType.Employer => await organization.EmployerExistsAsync(scopeId!.Value, cancellationToken).ConfigureAwait(false),
            RouteScopeType.PolicyGroup => await organization.PolicyGroupExistsAsync(scopeId!.Value, cancellationToken).ConfigureAwait(false),
            _ => true,
        };
        if (!exists)
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay una razón social o un grupo de políticas con ese id.");
        }

        var (route, _) = ApprovalRouteRules.Read(kind, draft.Levels, draft.Escalation);
        return await SaveAsync(command.Person, route!, scope, scopeId, draft.ValidFrom, previous: null, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<ApprovalRouteView>> Handle(CreateApprovalRouteVersionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var target = await context.ApprovalRoutes.AsNoTracking().SingleOrDefaultAsync(row => row.Id == command.RouteId, cancellationToken).ConfigureAwait(false);
        if (target is null)
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay una ruta con ese id.");
        }

        var kind = Enum.Parse<RouteSubjectKind>(target.SubjectKind);
        var (route, errors) = ApprovalRouteRules.Read(kind, command.Draft.Levels, command.Draft.Escalation);
        if (route is null)
        {
            return ApprovalRouteRules.Merge(errors);
        }

        return await SaveAsync(
            command.Person, route, Enum.Parse<RouteScopeType>(target.ScopeType), target.ScopeId, command.Draft.ValidFrom, (target.Id, command.IfMatch), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<Result<ApprovalRouteView>> SaveAsync(
        UserId person, RouteConfiguration route, RouteScopeType scope, Guid? scopeId, string? validFrom, (Guid Id, string? IfMatch)? previous, CancellationToken cancellationToken)
    {
        foreach (var (index, user) in ApprovalRouteRules.Users(route))
        {
            if (await members.GetStatusAsync(user, cancellationToken).ConfigureAwait(false) != TenantMemberStatus.Active)
            {
                // A user of another tenant, or of nobody, does not exist here (07 §2.3); the field says which level names it.
                return Error.NotFound(ErrorCodes.NotFound, $"El usuario del nivel {index + 1} no es un miembro activo de la organización.");
            }
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A route is of one tenant: the command runs with its tenant in scope.");

        // The zone of the tenant, or nothing is written (it fails closed, PA-F2-004-54); the date is taken under the lock, below.
        var zone = await calendar.ZoneAsync(cancellationToken).ConfigureAwait(false);
        var kindName = route.Kind.ToString();
        var scopeName = scope.ToString();
        if (!await RequestsLocks.AcquireAsync(context, ApprovalRouteRules.Lock(tenant, kindName, scopeName, scopeId), cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The lock of the route was not granted.");
        }

        var last = await context.ApprovalRoutes
            .Where(row => row.SubjectKind == kindName && row.ScopeType == scopeName && row.ScopeId == scopeId)
            .OrderByDescending(static row => row.Version)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        var levels = RouteJson.WriteLevels(route.Levels);
        var escalation = RouteJson.WriteEscalation(route.Escalation);
        var from = ApprovalDelegationRules.Date(validFrom)!.Value.ToDateOnly();
        if (previous is not { } replaced)
        {
            if (last is not null)
            {
                return Error.Conflict(
                    ApprovalRouteRules.RouteExists, "Este tipo de solicitud ya tiene una ruta en ese alcance: crea una versión nueva de ella (PUT).");
            }
        }
        else
        {
            if (last!.Id != replaced.Id)
            {
                return Error.Conflict(ApprovalRouteRules.InvalidStateTransition, "Esta versión ya tiene una posterior: crea la nueva sobre la última.");
            }

            if (last.ValidFrom == from && last.LevelsJson == levels && last.EscalationJson == escalation)
            {
                // Repeating exactly the last version on its own id changes nothing and answers it, as the values of the policies. This is not a retry of a lost answer:
                // repeating a PUT over the version it replaced is refused above (409), and the client reads the list again (review 5056529001).
                return ApprovalRouteRules.View(last);
            }

            if (EntityTags.Parse(replaced.IfMatch) is not { } expected || !expected.AsSpan().SequenceEqual(last.RowVersion))
            {
                return Stale();
            }
        }

        // Under the lock of the route, with the clock of the server, in the zone of the tenant (PA-F2-004-54): tomorrow there, never today.
        var firstDay = TenantCalendar.FirstDay(clock.GetCurrentInstant(), zone);
        if (LocalDate.FromDateOnly(from) < firstDay)
        {
            return ApprovalRouteRules.Invalid(
                ApprovalRouteRules.ValidFromField, "Una versión empieza mañana o después: la historia de una ruta no se reescribe.");
        }

        if (last is null && scope == RouteScopeType.Tenant && LocalDate.FromDateOnly(from) > await calendar.CreatedOnAsync(cancellationToken).ConfigureAwait(false))
        {
            // Part 4h-2b-3b (PA-F2-004-58): version 1 of the tenant is the seed's, from the date of creation of the tenant (06 «Rutas iniciales»). One that
            // starts later would make the insert-only seed skip the kind and leave the days in between without a route, which no retry repairs. With the
            // first day after today, this is every version 1 of the tenant before the seed: it is refused, and the administrator versions the seeded one.
            return Error.Conflict(
                ApprovalRouteRules.RoutesNotProvisioned,
                "Las rutas de la organización todavía no están listas: la primera ruta de la organización de cada tipo la crea el aprovisionamiento desde " +
                "la fecha de alta. Vuelve a intentarlo más tarde y crea una versión nueva de la sembrada.");
        }

        if (last is not null && (last.ValidFrom >= from || last.ValidTo > from))
        {
            return Error.Conflict(
                ApprovalRouteRules.EffectiveDateConflict,
                $"La versión que reemplazas empieza el {ApprovalDelegationRules.Text(ApprovalDelegationRules.Local(last.ValidFrom))}: la nueva empieza después.");
        }

        var now = timeProvider.GetUtcNow();
        DateOnly? closedTo = null;
        if (last is { ValidTo: null })
        {
            last.ValidTo = from;
            last.UpdatedAtUtc = now.UtcDateTime;
            last.UpdatedByUserId = person;
            closedTo = from;
        }

        var row = new ApprovalRouteRecord
        {
            Id = Guid.CreateVersion7(now),
            SubjectKind = kindName,
            ScopeType = scopeName,
            ScopeId = scopeId,
            LevelsJson = levels,
            EscalationJson = escalation,
            Version = (last?.Version ?? 0) + 1,
            ValidFrom = from,
            CreatedByUserId = person,
        };
        context.ApprovalRoutes.Add(row);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale();
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // The lock keeps two versions of one route apart; a duplicate means another one took the version or the day anyway.
            return Error.Conflict(ApprovalRouteRules.EffectiveDateConflict, "Otra versión de esta ruta se guardó al mismo tiempo: vuelve a leerla.");
        }

        // IAuditTrail: last. Ids, codes, dates and the canonical texts (SUPUESTO 154): never a name.
        if (closedTo is { } end)
        {
            await audit.RecordAsync(
                new AuditRecord(ApprovalRouteRules.ApprovalRouteEndedAction, "ApprovalRoute", last!.Id.ToString("D"))
                {
                    Scope = new JsonObject { ["subjectKind"] = kindName, ["scopeType"] = scopeName, ["scopeId"] = scopeId?.ToString("D") },
                    Changes = [AuditChange.Plain("ValidTo", null, ApprovalDelegationRules.Text(ApprovalDelegationRules.Local(end)))],
                },
                cancellationToken).ConfigureAwait(false);
        }

        await audit.RecordAsync(ApprovalRouteRules.Created(row), cancellationToken).ConfigureAwait(false);
        return ApprovalRouteRules.View(row);
    }

    private static Error Stale() =>
        Error.PreconditionFailed(ErrorCodes.ConcurrencyConflict, "La ruta cambió desde que la consultaste: vuelve a leerla.");
}

/// <summary>The shape of the page and of the filters; never the values in the messages.</summary>
internal sealed class ListApprovalRoutesValidator : IValidator<ListApprovalRoutesQuery>
{
    public IReadOnlyList<Error> Validate(ListApprovalRoutesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.SubjectKind is not null && ApprovalRouteRules.Kind(instance.SubjectKind) is null)
        {
            errors.Add(ApprovalRouteRules.Invalid(ApprovalRouteRules.SubjectKindField, "El tipo de solicitud es uno de los de la ruta, por su nombre exacto."));
        }

        if (instance.ScopeType is not null && ApprovalRouteRules.Scope(instance.ScopeType) is null)
        {
            errors.Add(ApprovalRouteRules.Invalid(ApprovalRouteRules.ScopeTypeField, "El alcance es Tenant, Employer o PolicyGroup."));
        }

        if (instance.Date is not null && ApprovalDelegationRules.Date(instance.Date) is not { Year: >= 1 })
        {
            errors.Add(ApprovalRouteRules.Invalid("date", "La fecha va en formato AAAA-MM-DD."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(ApprovalRouteRules.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.ScopeId is not null && instance.ScopeType == nameof(RouteScopeType.Tenant))
        {
            errors.Add(ApprovalRouteRules.Invalid(ApprovalRouteRules.ScopeIdField, "La ruta de la organización no lleva scopeId."));
        }

        if (instance.Cursor is not null && ListApprovalRoutesHandler.After(instance) is null)
        {
            errors.Add(ApprovalRouteRules.Invalid("cursor", "El cursor no es válido."));
        }

        return errors;
    }
}

/// <summary>
/// The versions of the routes of the tenant, by kind, kind of scope, first day and id, with their periods: the history of every route (06: a change is a
/// new version, so the list keeps the ones before it). Configuration without data of a holder: a <c>SpecificUser</c> level names its user by id.
/// </summary>
internal sealed class ListApprovalRoutesHandler(RequestsDbContext context, IOrganizationQueries organization) : IQueryHandler<ListApprovalRoutesQuery, ApprovalRoutePage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListApprovalRoutesQuery query) =>
        string.Create(CultureInfo.InvariantCulture, $"approval-routes|{query.SubjectKind}|{query.ScopeType}|{query.ScopeId:D}|{query.Date}");

    /// <summary>Where the previous page ended (kind, kind of scope, first day and id), or null when the cursor is not one of this list with these filters.</summary>
    internal static (string Kind, string Scope, DateOnly Day, Guid Id)? After(ListApprovalRoutesQuery query) =>
        NameCursor.Decode(query.Cursor, Filters(query)) is { } after
        && after.Name.Split('.') is [var kind, var scope, var day]
        && ApprovalRouteRules.Kind(kind) is not null && ApprovalRouteRules.Scope(scope) is not null
        && ApprovalDelegationRules.Date(day) is { Year: >= 1 } first
            ? (kind, scope, first.ToDateOnly(), after.Id)
            : null;

    public async Task<Result<ApprovalRoutePage>> Handle(ListApprovalRoutesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = context.ApprovalRoutes.AsNoTracking();
        if (query.SubjectKind is { } kind)
        {
            rows = rows.Where(row => row.SubjectKind == kind);
        }

        if (query.ScopeType is { } scope)
        {
            rows = rows.Where(row => row.ScopeType == scope);
        }

        if (query.ScopeId is { } scopeId)
        {
            // The id of the scope names an employer or a group of policies of the tenant (as the kind of scope says, if it says it), or nothing (404, SEC-003).
            var exists = (query.ScopeType != nameof(RouteScopeType.PolicyGroup)
                    && await organization.EmployerExistsAsync(scopeId, cancellationToken).ConfigureAwait(false))
                || (query.ScopeType != nameof(RouteScopeType.Employer)
                    && await organization.PolicyGroupExistsAsync(scopeId, cancellationToken).ConfigureAwait(false));
            if (!exists)
            {
                return Error.NotFound(ErrorCodes.NotFound, "No hay una razón social o un grupo de políticas con ese id.");
            }

            rows = rows.Where(row => row.ScopeId == scopeId);
        }

        if (ApprovalDelegationRules.Date(query.Date) is { Year: >= 1 } date)
        {
            var day = date.ToDateOnly();
            rows = rows.Where(row => row.ValidFrom <= day && (row.ValidTo == null || row.ValidTo > day));
        }

        if (After(query) is var (afterKind, afterScope, afterDay, afterId))
        {
            rows = rows.Where(row =>
                row.SubjectKind.CompareTo(afterKind) > 0
                || (row.SubjectKind == afterKind && row.ScopeType.CompareTo(afterScope) > 0)
                || (row.SubjectKind == afterKind && row.ScopeType == afterScope && row.ValidFrom > afterDay)
                || (row.SubjectKind == afterKind && row.ScopeType == afterScope && row.ValidFrom == afterDay && row.Id > afterId));
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var page = await rows
            .OrderBy(static row => row.SubjectKind)
            .ThenBy(static row => row.ScopeType)
            .ThenBy(static row => row.ValidFrom)
            .ThenBy(static row => row.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit
            ? new NameCursor(
                $"{items[^1].SubjectKind}.{items[^1].ScopeType}.{ApprovalDelegationRules.Text(ApprovalDelegationRules.Local(items[^1].ValidFrom))}", items[^1].Id)
                .Encode(Filters(query))
            : null;
        return new ApprovalRoutePage([.. items.Select(ApprovalRouteRules.View)], next);
    }
}
