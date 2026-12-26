using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>One page of the inbox of approvals (07 API-Approvals <c>GET /approvals/inbox</c>).</summary>
/// <param name="Items">The pending steps of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record ApprovalInboxPage(IReadOnlyList<ApprovalInboxItem> Items, string? NextCursor);

/// <summary>A pending step as the inbox shows it (07 API-Approvals, element of <c>GET /approvals/inbox</c>; UX-051).</summary>
/// <param name="StepId">The step.</param>
/// <param name="SubjectType">The type of its subject (<c>PunchCorrection</c>).</param>
/// <param name="SubjectId">Its subject.</param>
/// <param name="Level">Its level in the route, from 1.</param>
/// <param name="Employee">The worker the subject is about.</param>
/// <param name="Summary">The card the module of the subject gave when the step opened (ids, codes, dates and times).</param>
/// <param name="Context">The context to decide (07: <c>LateArrivals90Days</c>…); empty until the types that have one (BLK-F2-004).</param>
/// <param name="DueAt">When it escalates (RN-203, 07 <c>Instant</c>); null only in a step of a notice without escalation (<c>NoticeOnly</c>), never due.</param>
/// <param name="Escalated">Whether it escalated (BLK-F2-004); false until then.</param>
/// <param name="DelegatedFrom">The manager whose delegate decides it (RN-202, BLK-F2-004); null until then.</param>
/// <param name="AllowedActions">What the person may do with it: <c>Approve</c>, <c>ApproveWithChanges</c> and <c>Reject</c>.</param>
/// <param name="BatchApprovable">Whether it can go in a batch approval; never a correction (RN-206).</param>
/// <param name="ETag">The version of the step, for the <c>If-Match</c> of its decision (part 19h-3); <c>etag</c> on the wire, as 07 names it.</param>
internal sealed record ApprovalInboxItem(
    Guid StepId,
    string SubjectType,
    Guid SubjectId,
    int Level,
    ApprovalEmployee Employee,
    JsonElement Summary,
    IReadOnlyList<ApprovalContextEntry> Context,
    string? DueAt,
    bool Escalated,
    Guid? DelegatedFrom,
    IReadOnlyList<string> AllowedActions,
    bool BatchApprovable,
    [property: JsonPropertyName("etag")] string ETag);

/// <summary>The worker of a step: their id, the name the tenant shows of them and its initials, for the avatar (UX-051).</summary>
/// <param name="Id">The employee.</param>
/// <param name="DisplayName">The name the tenant shows; null for an employee without a name in Organization.</param>
/// <param name="Initials">The initials of that name, up to two letters; null without a name.</param>
internal sealed record ApprovalEmployee(Guid Id, string? DisplayName, string? Initials);

/// <summary>A datum of the context to decide (07: <c>{ "code": "LateArrivals90Days", "value": 3 }</c>).</summary>
/// <param name="Code">What it is.</param>
/// <param name="Value">Its value.</param>
internal sealed record ApprovalContextEntry(string Code, int Value);

/// <summary>
/// Reads the inbox of the person (07 API-Approvals <c>GET /approvals/inbox</c>, <c>Approval.Decide</c>): the pending steps they decide, the one that
/// escalates first at the top, in pages with a cursor.
/// </summary>
/// <param name="Person">The person.</param>
/// <param name="Scope">Their scope for <c>Approval.Decide</c>: their team as a manager (T), their units as HR (O) or the whole tenant (A).</param>
/// <param name="SubjectType">Only the steps of this type of subject; null for all.</param>
/// <param name="DueToday">Only the steps that escalate in the next 24 hours; null or false for all.</param>
/// <param name="Escalated">Only the steps that escalated (true) or that did not (false); null for all.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ApprovalInboxQuery(
    UserId Person,
    EmployeeScope Scope,
    string? SubjectType,
    bool? DueToday,
    bool? Escalated,
    int? Limit,
    string? Cursor)
    : IQuery<ApprovalInboxPage>;

/// <summary>The shape of the filters; never the values in the messages.</summary>
internal sealed class ApprovalInboxValidator : IValidator<ApprovalInboxQuery>
{
    public IReadOnlyList<Error> Validate(ApprovalInboxQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.SubjectType is not null && !RequestsVocabulary.SubjectTypes.Contains(instance.SubjectType, StringComparer.Ordinal))
        {
            errors.Add(Invalid("subjectType", "El tipo de solicitud no es uno de la bandeja."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && ApprovalInboxHandler.After(instance) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una búsqueda con otros filtros."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Reads one page of the inbox: the pending steps assigned to the person as a manager, when they hold the permission for their team (T) or for the whole
/// tenant (A), the ones reassigned to the person as a specific user (part 4d-2), and every pending step whose worker is in the units the person reaches as
/// HR or in the whole tenant (A-2, A-4); never a step about the person themselves (A-1, RN-201). The step that escalates first comes first, then by id.
/// Who sees a step is <see cref="ApprovalVisibility"/>, which the detail of a step shares (part 4f-2).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> HR of the scope sees every pending step of the workers it reaches, also the ones assigned to a manager, because it may resolve any
/// request of its scope (A-4). Until the escalation of BLK-F2-004 that is what keeps a step whose manager cannot decide it (without a user or without
/// the permission) from waiting where nobody sees it.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> <c>dueToday</c> keeps the steps that escalate in the next 24 hours (07 does not say in which zone "today" is), and <c>escalated=true</c>
/// gives none until the escalation of BLK-F2-004.
/// </para>
/// <para>
/// A step without <c>DueAtUtc</c> (a notice without escalation, <c>NoticeOnly</c>; 07 API-Approvals, BLK-F2-004 part 4h-2b-2) is never due: <c>dueToday</c>
/// leaves it out, and the inbox puts it after every step with a date, by when it was created and then by id. Nothing writes one yet (part 4i).
/// </para>
/// </remarks>
internal sealed class ApprovalInboxHandler(
    RequestsDbContext context,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    IClock clock)
    : IQueryHandler<ApprovalInboxQuery, ApprovalInboxPage>
{
    /// <summary>What the person may do with a step of one level (07: <c>Approve</c>, <c>ApproveWithChanges</c>, <c>Reject</c>).</summary>
    internal static ImmutableArray<string> Actions { get; } = ["Approve", "ApproveWithChanges", "Reject"];

    private static readonly Duration DueSoon = Duration.FromHours(24);

    // 07 Instant: UTC with milliseconds and Z.
    private static readonly InstantPattern DueText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    public async Task<Result<ApprovalInboxPage>> Handle(ApprovalInboxQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var visibility = await ApprovalVisibility.ResolveAsync(query.Person, query.Scope, members, scopeFilter, cancellationToken).ConfigureAwait(false);
        if (query.Escalated == true)
        {
            return new ApprovalInboxPage([], NextCursor: null);
        }

        var steps = visibility.Apply(context.ApprovalSteps.AsNoTracking().Where(static step => step.Status == RequestsVocabulary.Pending));
        if (query.SubjectType is { } type)
        {
            steps = steps.Where(step => step.SubjectType == type);
        }

        if (query.DueToday == true)
        {
            var until = (clock.GetCurrentInstant() + DueSoon).ToDateTimeUtc();
            steps = steps.Where(step => step.DueAtUtc <= until);
        }

        if (After(query) is { } after)
        {
            // Keyset: the steps after the last one of the previous page in the same order. The ids are compared by SQL Server, as it sorts them. After a step
            // with a date come the later ones with a date and every one without; after a step without, only the later ones without.
            var mark = after.Mark;
            steps = after.Dated
                ? steps.Where(step => step.DueAtUtc == null || step.DueAtUtc > mark || (step.DueAtUtc == mark && step.Id > after.Id))
                : steps.Where(step => step.DueAtUtc == null && (step.CreatedAtUtc > mark || (step.CreatedAtUtc == mark && step.Id > after.Id)));
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var page = await steps
            .OrderBy(static step => step.DueAtUtc == null)
            .ThenBy(static step => step.DueAtUtc ?? step.CreatedAtUtc)
            .ThenBy(static step => step.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var kept = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(Mark(kept[^1]), kept[^1].Id).Encode(Filters(query)) : null;
        var names = kept.Count == 0
            ? new Dictionary<EmployeeId, string>()
            : await organization.GetEmployeeDisplayNamesAsync([.. kept.Select(static step => step.SubjectEmployeeId).Distinct()], cancellationToken).ConfigureAwait(false);
        return new ApprovalInboxPage([.. kept.Select(step => Item(step, names.GetValueOrDefault(step.SubjectEmployeeId)))], next);
    }

    /// <summary>The filters of the inbox as its cursor keeps them: a cursor of another search is refused.</summary>
    internal static string Filters(ApprovalInboxQuery query) =>
        string.Join(
            '&',
            "subjectType=" + query.SubjectType,
            "dueToday=" + (query.DueToday == true ? "true" : string.Empty),
            "escalated=" + query.Escalated?.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Where the previous page ended, or null when the cursor does not decode or is of another search: the <c>DueAtUtc</c> of a step with a date (the ticks,
    /// as the cursors before part 4h-2b-2 wrote them), or the <c>CreatedAtUtc</c> of a step without one (<see cref="UndatedMark"/> and its ticks).
    /// </summary>
    internal static (bool Dated, DateTime Mark, Guid Id)? After(ApprovalInboxQuery query)
    {
        if (NameCursor.Decode(query.Cursor, Filters(query)) is not { } cursor)
        {
            return null;
        }

        var dated = !cursor.Name.StartsWith(UndatedMark, StringComparison.Ordinal);
        var digits = dated ? cursor.Name : cursor.Name[UndatedMark.Length..];
        if (digits.Length is 0 or > 19
            || !digits.All(char.IsAsciiDigit)
            || !long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks > DateTime.MaxValue.Ticks)
        {
            return null;
        }

        return (dated, new DateTime(ticks, DateTimeKind.Utc), cursor.Id);
    }

    /// <summary>The initials of a name: the first letter of its first two words, in capitals (<c>Lupita García</c> → <c>LG</c>).</summary>
    internal static string? Initials(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return null;
        }

        var letters = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(2)
            .Select(static word => char.ToUpper(word[0], CultureInfo.GetCultureInfo("es-MX")));
        return string.Concat(letters);
    }

    // HR of the scope is the scope without the team and without the own records: the units (O), or the whole tenant (A).
    internal static EmployeeScope HrScope(EmployeeScope scope) =>
        scope.IsWholeTenant ? EmployeeScope.WholeTenant : scope.Units.Aggregate(EmployeeScope.Nothing, static (union, unit) => union.Union(EmployeeScope.Within(unit)));

    /// <summary>The prefix of the mark of a cursor that ends on a step without <c>DueAtUtc</c>.</summary>
    internal const string UndatedMark = "n";

    private static string Mark(ApprovalStep step) =>
        step.DueAtUtc is { } due ? due.Ticks.ToString(CultureInfo.InvariantCulture) : UndatedMark + step.CreatedAtUtc.Ticks.ToString(CultureInfo.InvariantCulture);

    /// <summary>An instant of a column of <c>req</c> as 07 writes it: UTC with milliseconds and <c>Z</c>.</summary>
    internal static string Text(DateTime utc) => DueText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    /// <summary>An instant of a nullable column of <c>req</c> as 07 writes it, or null.</summary>
    internal static string? Text(DateTime? utc) => utc is { } value ? Text(value) : null;

    /// <summary>A step as the inbox shows it, with the name of its worker; the detail of a step (part 4f-2) starts from it.</summary>
    internal static ApprovalInboxItem Item(ApprovalStep step, string? displayName) =>
        new(
            step.Id,
            step.SubjectType,
            step.SubjectId,
            step.Level,
            new ApprovalEmployee(step.SubjectEmployeeId.Value, displayName, Initials(displayName)),
            JsonDocument.Parse(step.SummaryJson).RootElement.Clone(),
            [],
            Text(step.DueAtUtc),
            Escalated: step.EscalationLevel > 0,
            step.DelegatedFromEmployeeId?.Value,
            Actions,
            BatchApprovable: step.SubjectType != nameof(ApprovalSubjectType.PunchCorrection),
            EntityTags.Format(step.RowVersion));
}
