using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// The body of <c>POST /approval-delegations</c> (07 API-Approvals; RN-202, RF-ADM-010). <c>SUPUESTO</c> 49 of the note: 07 names the operation without its
/// body, so it carries the columns of 06 ENT-ApprovalDelegation that a person chooses, and never <c>isDefault</c> (an unknown member is refused).
/// </summary>
/// <param name="DelegatorEmployeeId">The manager who delegates; null or absent for the own record of the caller (a manager delegates their own approvals).</param>
/// <param name="DelegateEmployeeId">Who decides in their place.</param>
/// <param name="StartDate">The first day, <c>YYYY-MM-DD</c> in the zone of the delegator; today or later.</param>
/// <param name="EndDate">The last day, included; the same day or later.</param>
/// <param name="SubjectKinds">The kinds it covers, by the names of 06 ENT-ApprovalRoute <c>SubjectKind</c>: at least one.</param>
/// <param name="ReassignPending">Whether the steps already pending go to the delegate too (RN-202); false when absent. Stored as sent: part 4c-2 moves them.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApprovalDelegationDraft(
    Guid? DelegatorEmployeeId,
    Guid? DelegateEmployeeId,
    string? StartDate,
    string? EndDate,
    IReadOnlyList<string>? SubjectKinds,
    bool? ReassignPending);

/// <summary>A delegation as the API gives it (07 API-Approvals <c>/approval-delegations</c>).</summary>
/// <param name="Id">The delegation.</param>
/// <param name="Delegator">The manager who delegates.</param>
/// <param name="Delegate">Who decides in their place.</param>
/// <param name="StartDate">The first day (<c>YYYY-MM-DD</c>, in the zone of the delegator).</param>
/// <param name="EndDate">The last day, included.</param>
/// <param name="SubjectKinds">The kinds it covers, in ordinal order.</param>
/// <param name="ReassignPending">Whether the steps already pending go to the delegate too.</param>
/// <param name="Status"><c>Active</c> or <c>Ended</c> (ended before its last day); the dates tell whether an active one is current, scheduled or past.</param>
/// <param name="ETag">The version of the row, for the <c>If-Match</c> of its end; <c>etag</c> on the wire.</param>
internal sealed record ApprovalDelegationView(
    Guid Id,
    ApprovalDelegationParty Delegator,
    ApprovalDelegationParty Delegate,
    string StartDate,
    string EndDate,
    IReadOnlyList<string> SubjectKinds,
    bool ReassignPending,
    string Status,
    [property: JsonPropertyName("etag")] string ETag);

/// <summary>A person of a delegation: their employee record and the name the tenant shows of them (null without a name in Organization).</summary>
/// <param name="Id">The employee.</param>
/// <param name="DisplayName">The name the tenant shows.</param>
internal sealed record ApprovalDelegationParty(Guid Id, string? DisplayName);

/// <summary>One page of the delegations the person sees.</summary>
/// <param name="Items">The delegations, the latest first day first.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record ApprovalDelegationPage(IReadOnlyList<ApprovalDelegationView> Items, string? NextCursor);

/// <summary>Creates a delegation (07 API-Approvals <c>POST /approval-delegations</c>, <c>Approval.Decide</c>; BLK-F2-004 part 4c-1).</summary>
/// <param name="Person">Who creates it.</param>
/// <param name="Scope">Their scope for <c>Approval.Decide</c>: their team as a manager (T), their units as HR (O) or the whole tenant (A).</param>
/// <param name="Draft">The body.</param>
internal sealed record CreateApprovalDelegationCommand(UserId Person, EmployeeScope Scope, ApprovalDelegationDraft Draft) : ICommand<ApprovalDelegationView>;

/// <summary>Ends a delegation before its last day (07 API-Approvals <c>POST /approval-delegations/{id}/end</c>).</summary>
/// <param name="Person">Who ends it.</param>
/// <param name="Scope">Their scope for <c>Approval.Decide</c>.</param>
/// <param name="DelegationId">The delegation.</param>
/// <param name="IfMatch">The <c>etag</c> the person read (07 §1.6: mandatory).</param>
internal sealed record EndApprovalDelegationCommand(UserId Person, EmployeeScope Scope, Guid DelegationId, string? IfMatch) : ICommand<ApprovalDelegationView>;

/// <summary>Reads the delegations the person sees (07 API-Approvals <c>GET /approval-delegations</c>).</summary>
/// <param name="Person">The person.</param>
/// <param name="Scope">Their scope for <c>Approval.Decide</c>.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListApprovalDelegationsQuery(UserId Person, EmployeeScope Scope, int? Limit, string? Cursor) : IQuery<ApprovalDelegationPage>;

/// <summary>What the commands and the query of the delegations share: the names of the body, the reading of its values and the reach of a person.</summary>
internal static class ApprovalDelegationRules
{
    public const string DelegatorField = "delegatorEmployeeId";
    public const string DelegateField = "delegateEmployeeId";
    public const string StartDateField = "startDate";
    public const string EndDateField = "endDate";
    public const string SubjectKindsField = "subjectKinds";

    /// <summary>
    /// 409: the delegation shares a kind and a day with another active one of the same manager. <c>SUPUESTO</c> 51: 07 §1.3 has no code for it, so it is
    /// new and proposed there (as <c>ScheduleAssignmentOverlap</c>).
    /// </summary>
    public const string Overlap = "ApprovalDelegationOverlap";

    /// <summary>07 §1.3: the delegation already ended, or a person of it has no labour relation in force.</summary>
    public const string InvalidStateTransition = "InvalidStateTransition";

    private static readonly FrozenDictionary<string, RouteSubjectKind> KindsByName =
        Enum.GetValues<RouteSubjectKind>().ToFrozenDictionary(static kind => kind.ToString(), StringComparer.Ordinal);

    /// <summary>A date of 07 (<c>YYYY-MM-DD</c>, exactly), or null.</summary>
    public static LocalDate? Date(string? text) =>
        text is { Length: 10 } && LocalDatePattern.Iso.Parse(text) is { Success: true } parsed ? parsed.Value : null;

    /// <summary>The kinds of the body by their exact names (no number, no other case), each once; null when one is not a kind or there is none.</summary>
    public static IReadOnlySet<RouteSubjectKind>? Kinds(IReadOnlyList<string>? names)
    {
        if (names is not { Count: > 0 })
        {
            return null;
        }

        var kinds = new HashSet<RouteSubjectKind>();
        foreach (var name in names)
        {
            if (name is null || !KindsByName.TryGetValue(name, out var kind))
            {
                return null;
            }

            kinds.Add(kind);
        }

        return kinds;
    }

    /// <summary>The text of a date as 07 writes it.</summary>
    public static string Text(LocalDate date) => LocalDatePattern.Iso.Format(date);

    /// <summary>The date of a row as NodaTime reads it.</summary>
    public static LocalDate Local(DateOnly date) => new(date.Year, date.Month, date.Day);

    /// <summary>
    /// The delegation a row holds, for the pure rules. Kinds that are not the canonical text (a row edited by hand, SUPUESTO 32) count as every kind:
    /// the overlap fails closed instead of letting two delegates meet.
    /// </summary>
    public static ApprovalDelegation Of(ApprovalDelegationRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var kinds = SubjectKindsJson.Read(row.SubjectKindsJson) ?? KindsByName.Values.ToFrozenSet();
        return new ApprovalDelegation(
            row.Id,
            row.DelegatorEmployeeId,
            row.DelegateEmployeeId,
            Local(row.StartDate),
            Local(row.EndDate),
            kinds,
            row.ReassignPending,
            ended: row.Status == RequestsVocabulary.DelegationEnded);
    }

    /// <summary>
    /// Whether the person reaches the delegations of <paramref name="delegator"/> (RF-ADM-010, 07 §2.3 API-Approvals): their own as a manager who holds
    /// the permission for their team (T), and those of any manager in the units they reach as HR (O) or in the whole tenant (A). The delegate of a
    /// delegation does not end it.
    /// </summary>
    public static async ValueTask<bool> ReachesAsync(EmployeeScope scope, EmployeeId delegator, IEmployeeScopeFilter scopeFilter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(scopeFilter);
        if (scope.IncludesTeam && scope.Employee == delegator)
        {
            return true;
        }

        var hr = ApprovalInboxHandler.HrScope(scope);
        return !hr.IsNothing && await scopeFilter.ContainsAsync(hr, delegator, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The view of a row, with the names the tenant shows of its two persons.</summary>
    public static ApprovalDelegationView View(ApprovalDelegationRecord row, IReadOnlyDictionary<EmployeeId, string> names)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(names);
        var kinds = SubjectKindsJson.Read(row.SubjectKindsJson) is { } read
            ? read.Select(static kind => kind.ToString()).Order(StringComparer.Ordinal).ToList()
            : throw new InvalidOperationException("A delegation keeps its kinds in the canonical text (SubjectKindsJson.Write).");
        return new ApprovalDelegationView(
            row.Id,
            new ApprovalDelegationParty(row.DelegatorEmployeeId.Value, names.GetValueOrDefault(row.DelegatorEmployeeId)),
            new ApprovalDelegationParty(row.DelegateEmployeeId.Value, names.GetValueOrDefault(row.DelegateEmployeeId)),
            Text(Local(row.StartDate)),
            Text(Local(row.EndDate)),
            kinds,
            row.ReassignPending,
            row.Status,
            EntityTags.Format(row.RowVersion));
    }

    /// <summary>The names of the persons of some delegations, in calls of at most 200 (<see cref="IOrganizationQueries.GetEmployeeDisplayNamesAsync"/>).</summary>
    public static async Task<IReadOnlyDictionary<EmployeeId, string>> NamesAsync(
        IOrganizationQueries organization, IEnumerable<ApprovalDelegationRecord> rows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        var people = rows.SelectMany(static row => new[] { row.DelegatorEmployeeId, row.DelegateEmployeeId }).Distinct().ToList();
        Dictionary<EmployeeId, string> names = [];
        foreach (var chunk in people.Chunk(NameCursor.MaxLimit))
        {
            foreach (var (employee, name) in await organization.GetEmployeeDisplayNamesAsync(chunk, cancellationToken).ConfigureAwait(false))
            {
                names[employee] = name;
            }
        }

        return names;
    }
}

/// <summary>The shape of the body of a new delegation; the messages are in es-MX and never repeat what was sent.</summary>
internal sealed class CreateApprovalDelegationValidator : IValidator<CreateApprovalDelegationCommand>
{
    public IReadOnlyList<Error> Validate(CreateApprovalDelegationCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var draft = instance.Draft;
        List<Error> errors = [];
        if (draft is null)
        {
            return [Invalid("body", "Falta el cuerpo de la delegación.")];
        }

        if (draft.DelegatorEmployeeId == Guid.Empty)
        {
            errors.Add(Invalid(ApprovalDelegationRules.DelegatorField, "El jefe que delega no es un id válido."));
        }

        if (draft.DelegateEmployeeId is not { } @delegate || @delegate == Guid.Empty)
        {
            errors.Add(Invalid(ApprovalDelegationRules.DelegateField, "Indica a quién delegas."));
        }
        else if (draft.DelegatorEmployeeId == @delegate)
        {
            errors.Add(Invalid(ApprovalDelegationRules.DelegateField, "Delega en otra persona: nadie es su propio delegado."));
        }

        var start = ApprovalDelegationRules.Date(draft.StartDate);
        var end = ApprovalDelegationRules.Date(draft.EndDate);
        if (start is null)
        {
            errors.Add(Invalid(ApprovalDelegationRules.StartDateField, "El primer día debe ser una fecha AAAA-MM-DD."));
        }

        if (end is null)
        {
            errors.Add(Invalid(ApprovalDelegationRules.EndDateField, "El último día debe ser una fecha AAAA-MM-DD."));
        }
        else if (start is { } first && end < first)
        {
            errors.Add(Invalid(ApprovalDelegationRules.EndDateField, "El último día es el primero o uno posterior."));
        }

        if (ApprovalDelegationRules.Kinds(draft.SubjectKinds) is null)
        {
            errors.Add(Invalid(ApprovalDelegationRules.SubjectKindsField, "Indica al menos un tipo de solicitud, por su nombre exacto."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Creates a delegation of approvals (RN-202, RF-ADM-010; 06 ENT-ApprovalDelegation): a manager for themselves, or HR (or the administrator) of their scope
/// on behalf of a manager. In one transaction, under a lock of the delegator so two creations do not both pass the check: the row <c>Active</c>, never a
/// default one (SUPUESTO 31), and the entry of the audit log, last.
/// </summary>
/// <remarks>
/// <para>
/// A delegator out of reach, or an employee of the tenant that does not exist, is 404 (07 §2.3); the delegate needs no reach (a manager delegates to a peer)
/// but must exist (404). Both need a labour relation in force (409 <c>InvalidStateTransition</c>), and the dates are in the zone of the work site of the
/// delegator (SUPUESTO 30): the first day is today there or later (400). A delegation that shares a kind and a day with another active one of the same
/// manager is 409 <c>ApprovalDelegationOverlap</c> (06: no overlap per delegator and kind).
/// </para>
/// <para>
/// Part 4c-1 only keeps the delegation: who decides an opening step (<see cref="ApprovalDelegations.Apply"/>), the move of the pending steps with
/// <c>ReassignPending</c>, the authority of the delegate and the notice to the delegate and the team are part 4c-2.
/// </para>
/// </remarks>
internal sealed class CreateApprovalDelegationHandler(
    RequestsDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<CreateApprovalDelegationCommand, ApprovalDelegationView>
{
    /// <summary>The action of 06 ENT-AuditEntry for a new delegation.</summary>
    public const string CreatedAction = "ApprovalDelegationCreated";

    public async Task<Result<ApprovalDelegationView>> Handle(CreateApprovalDelegationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A delegation is of one tenant: the command runs with its tenant in scope.");
        var draft = command.Draft;
        var delegator = draft.DelegatorEmployeeId is { } given
            ? EmployeeId.From(given)
            : await members.GetEmployeeAsync(command.Person, cancellationToken).ConfigureAwait(false);
        if (delegator is not { } manager)
        {
            return Error.InvalidField(
                ApprovalDelegationRules.DelegatorField, ErrorCodes.ValidationFailed, "No tienes un expediente de trabajador: indica de qué jefe es la delegación.");
        }

        // The scope filter reads the employees of the tenant: a manager that does not exist here is out of reach as well.
        if (!await ApprovalDelegationRules.ReachesAsync(command.Scope, manager, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay un jefe con ese id a tu alcance.");
        }

        var @delegate = EmployeeId.From(draft.DelegateEmployeeId!.Value);
        if (!await organization.EmployeeExistsAsync(@delegate, cancellationToken).ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay un trabajador con ese id para delegarle.");
        }

        if (@delegate == manager)
        {
            return Error.InvalidField(ApprovalDelegationRules.DelegateField, ErrorCodes.ValidationFailed, "Delega en otra persona: nadie es su propio delegado.");
        }

        var now = clock.GetCurrentInstant();
        if (await organization.GetPunchContextAsync(manager, now, cancellationToken).ConfigureAwait(false) is not { } managerContext)
        {
            return Error.Conflict(ApprovalDelegationRules.InvalidStateTransition, "El jefe no tiene una relación laboral vigente: no delega aprobaciones.");
        }

        if (await organization.GetPunchContextAsync(@delegate, now, cancellationToken).ConfigureAwait(false) is null)
        {
            return Error.Conflict(ApprovalDelegationRules.InvalidStateTransition, "La persona delegada no tiene una relación laboral vigente.");
        }

        var start = ApprovalDelegationRules.Date(draft.StartDate)!.Value;
        var end = ApprovalDelegationRules.Date(draft.EndDate)!.Value;
        if (start < managerContext.Date)
        {
            return Error.InvalidField(
                ApprovalDelegationRules.StartDateField, ErrorCodes.ValidationFailed, "La delegación empieza hoy o después, en la zona del centro de trabajo del jefe.");
        }

        if (!await RequestsLocks.AcquireAsync(context, Lock(tenant, manager), cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The lock of the delegations of the manager was not granted.");
        }

        var kinds = ApprovalDelegationRules.Kinds(draft.SubjectKinds)!;
        var from = new DateOnly(start.Year, start.Month, start.Day);
        var until = new DateOnly(end.Year, end.Month, end.Day);
        var candidates = await context.ApprovalDelegations.AsNoTracking()
            .Where(row => row.DelegatorEmployeeId == manager && row.Status == RequestsVocabulary.DelegationActive && row.StartDate <= until && row.EndDate >= from)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (candidates.Any(row => ApprovalDelegations.Overlaps(ApprovalDelegationRules.Of(row), manager, start, end, kinds)))
        {
            return Error.Conflict(
                ApprovalDelegationRules.Overlap, "El jefe ya delega uno de esos tipos en alguno de esos días: termina esa delegación o elige otras fechas o tipos.");
        }

        var row = new ApprovalDelegationRecord
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            DelegatorEmployeeId = manager,
            DelegateEmployeeId = @delegate,
            StartDate = from,
            EndDate = until,
            SubjectKindsJson = SubjectKindsJson.Write(kinds),
            ReassignPending = draft.ReassignPending ?? false,
            IsDefault = false,
            Status = RequestsVocabulary.DelegationActive,
            CreatedByUserId = command.Person,
        };
        context.ApprovalDelegations.Add(row);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // IAuditTrail: last. Ids, dates and codes only (SUPUESTO 34): never a name.
        await audit.RecordAsync(
            new AuditRecord(CreatedAction, nameof(ApprovalDelegation), row.Id.ToString("D"))
            {
                Scope = new JsonObject
                {
                    ["delegatorEmployeeId"] = manager.Value.ToString("D"),
                    ["delegateEmployeeId"] = @delegate.Value.ToString("D"),
                },
                Changes =
                [
                    AuditChange.Plain("Status", null, row.Status),
                    AuditChange.Plain("StartDate", null, ApprovalDelegationRules.Text(start)),
                    AuditChange.Plain("EndDate", null, ApprovalDelegationRules.Text(end)),
                    AuditChange.Plain("SubjectKinds", null, new JsonArray([.. kinds.Select(static kind => kind.ToString()).Order(StringComparer.Ordinal).Select(static name => JsonValue.Create(name))])),
                    AuditChange.Plain("ReassignPending", null, row.ReassignPending),
                ],
            },
            cancellationToken).ConfigureAwait(false);

        return ApprovalDelegationRules.View(row, await ApprovalDelegationRules.NamesAsync(organization, [row], cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The lock of the delegations of one manager, so the check of the overlap and the insert are one step.</summary>
    internal static string Lock(TenantId tenant, EmployeeId delegator) =>
        string.Create(CultureInfo.InvariantCulture, $"req.ApprovalDelegation/{tenant.Value:N}/{delegator.Value:N}");
}

/// <summary>
/// Ends a delegation before its last day (07 <c>POST /approval-delegations/{id}/end</c>; RF-ADM-010): its manager, or HR (or the administrator) of their
/// scope. The row goes to <c>Ended</c> and keeps its dates; the entry of the audit log, last.
/// </summary>
/// <remarks>
/// Out of reach or nonexistent, 404; already ended or past its last day in the zone of the manager (the reference zone of the country when the manager
/// no longer has a labour relation in force), 409 <c>InvalidStateTransition</c>; an <c>If-Match</c> that is not the version in force, or a change that
/// lands between the read and the save, 412.
/// </remarks>
internal sealed class EndApprovalDelegationHandler(
    RequestsDbContext context,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<EndApprovalDelegationCommand, ApprovalDelegationView>
{
    /// <summary>The action of 06 ENT-AuditEntry for a delegation ended before its last day.</summary>
    public const string EndedAction = "ApprovalDelegationEnded";

    // 03 §12: the reference zone of the country, for a manager without a work site in force.
    private static readonly DateTimeZone ReferenceZone = JornadaTzdb.Provider["America/Mexico_City"];

    public async Task<Result<ApprovalDelegationView>> Handle(EndApprovalDelegationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var row = await context.ApprovalDelegations.SingleOrDefaultAsync(delegation => delegation.Id == command.DelegationId, cancellationToken).ConfigureAwait(false);
        if (row is null || !await ApprovalDelegationRules.ReachesAsync(command.Scope, row.DelegatorEmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay una delegación con ese id a tu alcance.");
        }

        var now = clock.GetCurrentInstant();
        var today = (await organization.GetPunchContextAsync(row.DelegatorEmployeeId, now, cancellationToken).ConfigureAwait(false))?.Date
            ?? now.InZone(ReferenceZone).Date;
        if (!ApprovalDelegations.MayEnd(ApprovalDelegationRules.Of(row), today))
        {
            return Error.Conflict(ApprovalDelegationRules.InvalidStateTransition, "La delegación ya terminó.");
        }

        if (EntityTags.Parse(command.IfMatch) is not { } expected || !expected.AsSpan().SequenceEqual(row.RowVersion))
        {
            return Stale();
        }

        var from = row.Status;
        row.Status = RequestsVocabulary.DelegationEnded;
        row.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        row.UpdatedByUserId = command.Person;
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale();
        }

        await audit.RecordAsync(
            new AuditRecord(EndedAction, nameof(ApprovalDelegation), row.Id.ToString("D"))
            {
                Scope = new JsonObject
                {
                    ["delegatorEmployeeId"] = row.DelegatorEmployeeId.Value.ToString("D"),
                    ["delegateEmployeeId"] = row.DelegateEmployeeId.Value.ToString("D"),
                },
                Changes = [AuditChange.Plain("Status", from, row.Status)],
            },
            cancellationToken).ConfigureAwait(false);

        return ApprovalDelegationRules.View(row, await ApprovalDelegationRules.NamesAsync(organization, [row], cancellationToken).ConfigureAwait(false));
    }

    private static Error Stale() =>
        Error.PreconditionFailed(ErrorCodes.ConcurrencyConflict, "La delegación cambió desde que la consultaste: vuelve a leerla.");
}

/// <summary>The shape of the page; never the values in the messages.</summary>
internal sealed class ListApprovalDelegationsValidator : IValidator<ListApprovalDelegationsQuery>
{
    public IReadOnlyList<Error> Validate(ListApprovalDelegationsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Error.InvalidField("limit", ErrorCodes.ValidationFailed, "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && ListApprovalDelegationsHandler.After(instance.Cursor) is null)
        {
            errors.Add(Error.InvalidField("cursor", ErrorCodes.ValidationFailed, "El cursor no es válido."));
        }

        return errors;
    }
}

/// <summary>
/// Reads the delegations the person sees (07 API-Approvals: "delegaciones propias (o de un jefe, por RH)"): those they give or receive, and, as HR, those
/// of the managers in the units they reach or in the whole tenant (A). Active, scheduled, past and ended ones, the latest first day first, then by id.
/// </summary>
internal sealed class ListApprovalDelegationsHandler(
    RequestsDbContext context,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization)
    : IQueryHandler<ListApprovalDelegationsQuery, ApprovalDelegationPage>
{
    // The cursor carries no filter: the list has none.
    private const string Filters = "approval-delegations";

    public async Task<Result<ApprovalDelegationPage>> Handle(ListApprovalDelegationsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var me = await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false);
        var hr = ApprovalInboxHandler.HrScope(query.Scope);
        var reached = hr.IsNothing ? [] : await hr.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);
        if (me is null && reached is { Count: 0 })
        {
            return new ApprovalDelegationPage([], NextCursor: null);
        }

        var hrAll = reached is null;
        var managers = reached?.ToList() ?? [];
        var rows = context.ApprovalDelegations.AsNoTracking().Where(row =>
            (me != null && (row.DelegatorEmployeeId == me || row.DelegateEmployeeId == me)) || hrAll || managers.Contains(row.DelegatorEmployeeId));
        if (query.Cursor is not null && After(query.Cursor) is { } after)
        {
            // Keyset: the rows after the last one of the previous page in the same order. The ids are compared by SQL Server, as it sorts them.
            rows = rows.Where(row => row.StartDate < after.StartDate || (row.StartDate == after.StartDate && row.Id < after.Id));
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var page = await rows
            .OrderByDescending(static row => row.StartDate)
            .ThenByDescending(static row => row.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var kept = page.Take(limit).ToList();
        var next = page.Count > limit
            ? new NameCursor(ApprovalDelegationRules.Text(ApprovalDelegationRules.Local(kept[^1].StartDate)), kept[^1].Id).Encode(Filters)
            : null;
        var names = await ApprovalDelegationRules.NamesAsync(organization, kept, cancellationToken).ConfigureAwait(false);
        return new ApprovalDelegationPage([.. kept.Select(row => ApprovalDelegationRules.View(row, names))], next);
    }

    /// <summary>
    /// Where the previous page ended, or null when the cursor does not decode. The year 0 reads as a valid ISO date
    /// but has no <see cref="DateOnly"/>, so a hand-made cursor with it is a bad cursor (400), not a 500.
    /// </summary>
    internal static (DateOnly StartDate, Guid Id)? After(string cursor) =>
        NameCursor.Decode(cursor, Filters) is { } decoded && ApprovalDelegationRules.Date(decoded.Name) is { Year: >= 1 } date
            ? (new DateOnly(date.Year, date.Month, date.Day), decoded.Id)
            : null;
}
