using System.Globalization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Identity.Activation;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Domain.Invitations;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;
using static Jornada.Modules.Organization.Employees.EmployeeVocabulary;

namespace Jornada.Modules.Organization.Invitations;

/// <summary>
/// Human resources print the activation codes of workers (RF-ADM-008, 05 §8.4: "código de activación impreso/QR"; BLK-F1-009 part 9b): each worker gets
/// a new code of 7 days, the one they had stops working, and their invitation follows it. The code exists in clear only in the response.
/// </summary>
/// <param name="Author">Who prints them.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="Draft">The workers.</param>
internal sealed record PrintInvitationsCommand(UserId Author, EmployeeScope Scope, PrintInvitationsDraft Draft) : ICommand<PrintedInvitations>;

/// <summary>The invitations of the workers of the scope (<c>GET /invitations</c>, RF-ADM-008 CA2).</summary>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="Status">Only the invitations in this state.</param>
/// <param name="OlderThanDays">Only those sent at least this many days ago (CA2: "sin activar a los 3 días").</param>
/// <param name="Limit">The size of the page (1 to 200; 50 by default).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListInvitationsQuery(EmployeeScope Scope, string? Status, int? OlderThanDays, int? Limit, string? Cursor) : IQuery<InvitationPage>;

/// <summary>The words of the invitations and the view of one.</summary>
internal static class InvitationRules
{
    /// <summary>The most workers printed at once: a sheet per worker, and every one of them a transaction of the command.</summary>
    public const int MaxPrinted = 100;

    /// <summary>The longest wait a filter asks about (a year): enough for any follow-up, short enough for the arithmetic of the instants.</summary>
    public const int MaxOlderThanDays = 366;

    /// <summary>The prefix of the content of the QR (version 1), like <c>JQR1</c> of the rotating QR of the kiosk (05 §5).</summary>
    public const string QrPrefix = "JACT1";

    /// <summary>422: a worker of the kiosk only has no account to activate (RF-ADM-006 CA1, 05 §8.4).</summary>
    public const string KioskOnlyCode = "EmployeeKioskOnly";

    /// <summary>The reason of the 409 <c>InvalidStateTransition</c> of a worker with a termination (07 §4: a code with several reasons).</summary>
    public const string TerminatedReason = "EmployeeTerminated";

    /// <summary>The reason of the 409 <c>InvalidStateTransition</c> of a worker who already activated their account.</summary>
    public const string ActivatedReason = "AccountActivated";

    /// <summary>
    /// The extension of the problem of a refused print that names the worker who stopped it, by id: the message never names them, since an error carries
    /// no personal data (it may reach a log).
    /// </summary>
    public const string EmployeeReference = "employeeId";

    /// <summary>The extension of the problem of a refused resend that names the invitation which stopped it, by id (BLK-F1-009 part 9e).</summary>
    public const string InvitationReference = "invitationId";

    /// <summary>The most invitations sent again at once (<c>POST /invitations/resend</c>), as many as a print.</summary>
    public const int MaxResent = MaxPrinted;

    /// <summary>422: the channel asked for is off in this environment (e-mail until ACS is provisioned, D58; SMS until its provider, 05 Q-02).</summary>
    public const string ChannelUnavailableCode = "InvitationChannelUnavailable";

    /// <summary>422: a worker without e-mail cannot be invited by e-mail (06 ENT-Employee <c>Email</c>).</summary>
    public const string WithoutEmailCode = "EmployeeWithoutEmail";

    /// <summary>The reason of the 409 <c>InvalidStateTransition</c> of a resend of an invitation that is no longer open (revoked).</summary>
    public const string RevokedReason = "InvitationRevoked";

    /// <summary>The reason of the 409 <c>InvalidStateTransition</c> of a resend of an invitation that did not go by e-mail (a printed one is printed again).</summary>
    public const string NotByEmailReason = "InvitationNotByEmail";

    /// <summary>
    /// The minutes between two e-mails of the invitation of a worker (<c>SUPUESTO</c>: 08 fixes no limit of the invitations; SEC-027 limits the attempts of
    /// the person who activates). Sooner, 422 <c>InvitationSentRecently</c> (<see cref="SentRecentlyCode"/>).
    /// </summary>
    public const int EmailIntervalMinutes = 15;

    /// <summary>
    /// 422: the worker got their invitation by e-mail less than <see cref="EmailIntervalMinutes"/> minutes ago. <c>SUPUESTO</c>: not a 429, which 07 §1.7
    /// keeps for its quotas (<c>x-rate-limit-policy</c>); this is a rule of the invitation of one worker, not a quota of the tenant.
    /// </summary>
    public const string SentRecentlyCode = "InvitationSentRecently";

    /// <summary><see cref="EmailIntervalMinutes"/> as a span.</summary>
    public static readonly TimeSpan EmailInterval = TimeSpan.FromMinutes(EmailIntervalMinutes);

    /// <summary>The failure of the e-mail of an invitation that the provider refused: the worker host does not retry it.</summary>
    public const string EmailRejectedCode = "InvitationEmailRejected";

    /// <summary>The failure of the e-mail of an invitation that the provider did not take for now: the worker host retries it.</summary>
    public const string EmailNotSentCode = "InvitationEmailNotSent";

    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>The states, as the API names them.</summary>
    public static readonly string[] Statuses = Enum.GetNames<InvitationStatus>();

    /// <summary>Whether an invitation in this state, with this end of its code, reads <c>Expired</c> at the instant.</summary>
    public static bool IsExpired(string status, DateTime expiresAtUtc, DateTime nowUtc) => status == nameof(InvitationStatus.Sent) && expiresAtUtc <= nowUtc;

    /// <summary>An instant of the store (UTC) in RFC 3339.</summary>
    public static string Text(DateTime utc) => Rfc3339.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    /// <summary>The content of the QR of a code: what the app needs to fill both fields, and nothing else (no tenant: the hash finds it).</summary>
    public static string QrPayload(string code, string employeeNumber) => $"{QrPrefix}:{code}:{employeeNumber}";

    /// <summary>
    /// The view of an invitation at an instant: a sent one whose code expired reads <c>Expired</c>, since nothing writes that state (the code only stops
    /// working) and printing again opens the same invitation with new days.
    /// </summary>
    public static InvitationView View(Invitation row, string displayName, DateTime nowUtc) => new(
        row.Id,
        row.EmployeeId,
        displayName,
        row.Channel,
        IsExpired(row.Status, row.ExpiresAtUtc, nowUtc) ? nameof(InvitationStatus.Expired) : row.Status,
        Text(row.SentAtUtc),
        Text(row.ExpiresAtUtc),
        row.ActivatedAtUtc is { } activated ? Text(activated) : null,
        row.ReminderCount);
}

internal sealed class PrintInvitationsValidator : IValidator<PrintInvitationsCommand>
{
    public IReadOnlyList<Error> Validate(PrintInvitationsCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft?.EmployeeIds is not { } ids || ids.Count == 0)
        {
            return [EmployerRules.Invalid("employeeIds", "Falta a quién imprimir: de 1 a 100 trabajadores.")];
        }

        if (ids.Count > InvitationRules.MaxPrinted)
        {
            return [EmployerRules.Invalid("employeeIds", $"Se imprimen hasta {InvitationRules.MaxPrinted} trabajadores a la vez.")];
        }

        if (ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Count)
        {
            return [EmployerRules.Invalid("employeeIds", "Cada trabajador va una vez y con su id.")];
        }

        return [];
    }
}

/// <summary>
/// Prints the codes of the workers, all or none, under the lock of each worker (06 §1.4): each one exists (404) and is in the scope of the caller (403);
/// none is of the kiosk only (422 <c>EmployeeKioskOnly</c>), has a termination or already activated their account (409). For each one: the open codes are
/// revoked and a new one is issued with the employee number in force today (<see cref="NumberInForce"/>); the open invitation follows the new code, with
/// its 7 days and one more reminder, or a new invitation opens. Then the audit log records each invitation.
/// </summary>
/// <remarks>
/// SUPUESTO (07 lists <c>POST /employees/{employeeId}/invitations</c> with <c>Idempotency-Key</c>): printing has no <c>Idempotency-Key</c>, because the
/// store of the keys keeps the response for 24 hours (07 §1.4) and the response is the codes in clear. A repeat prints new codes and the sheets of the
/// first one stop working; the worker still has one open invitation (its filtered unique key).
/// </remarks>
internal sealed class PrintInvitationsHandler(
    OrganizationDbContext context,
    IEmployeeScopeFilter scopeFilter,
    IActivationCodeIssuer issuer,
    IAuditTrail audit,
    TimeProvider timeProvider,
    IClock clock,
    IDpaStatus dpa)
    : ICommandHandler<PrintInvitationsCommand, PrintedInvitations>
{
    private const string Channel = nameof(ActivationChannel.Printed);
    private const string Sent = nameof(InvitationStatus.Sent);

    public async Task<Result<PrintedInvitations>> Handle(PrintInvitationsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await DpaGuard.RefusalAsync(dpa, cancellationToken).ConfigureAwait(false) is { } noDpa)
        {
            return noDpa;
        }

        var ids = command.Draft.EmployeeIds!;

        // The locks in one order, so two prints of the same workers never wait on each other in a cycle.
        foreach (var id in ids.Order())
        {
            if (!await EmploymentMoves.LockAsync(context, id, cancellationToken).ConfigureAwait(false))
            {
                return EmployeeRules.NotFound();
            }
        }

        foreach (var id in ids)
        {
            if (!await command.Scope.IncludesAsync(EmployeeId.From(id), scopeFilter, cancellationToken).ConfigureAwait(false))
            {
                return EmployeeRules.OutOfScope();
            }
        }

        var workers = await context.Employees.AsNoTracking().Where(row => ids.Contains(row.Id))
            .Select(static row => new { row.Id, row.DisplayName, row.UsesKioskOnly })
            .ToDictionaryAsync(static row => row.Id, cancellationToken).ConfigureAwait(false);
        // The messages never name the worker (an Error carries no personal data: it may reach a log); the problem answers their id as employeeId, so
        // human resources knows which one to fix.
        if (ids.FirstOrDefault(id => workers[id].UsesKioskOnly) is var kiosk && kiosk != Guid.Empty)
        {
            return Error.BusinessRule(
                    InvitationRules.KioskOnlyCode, "Un trabajador del lote marca solo en el kiosco, sin correo ni celular: no tiene cuenta que activar.")
                .WithReference(InvitationRules.EmployeeReference, kiosk);
        }

        var employments = (await context.Employments.AsNoTracking().Where(row => ids.Contains(row.EmployeeId)).ToListAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(static row => row.EmployeeId)
            .ToDictionary(static group => group.Key, static group => group.ToList());

        // A termination ends the last relation (a transfer always opens another); one on a later day counts too: the worker is leaving.
        if (ids.FirstOrDefault(id => employments[id].MaxBy(static row => row.HireDate)!.TerminationDate is not null) is var terminated && terminated != Guid.Empty)
        {
            return Error.Conflict(InvalidStateTransition, "Un trabajador del lote está dado de baja: no recibe código de activación.")
                .WithReason(InvitationRules.TerminatedReason)
                .WithReference(InvitationRules.EmployeeReference, terminated);
        }

        var invitations = await context.Invitations.Where(row => ids.Contains(row.EmployeeId)).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (ids.FirstOrDefault(id => invitations.Exists(row => row.EmployeeId == id && row.Status == nameof(InvitationStatus.Activated))) is var activated
            && activated != Guid.Empty)
        {
            return Error.Conflict(InvalidStateTransition, "Un trabajador del lote ya activó su cuenta.")
                .WithReason(InvitationRules.ActivatedReason)
                .WithReference(InvitationRules.EmployeeReference, activated);
        }

        var today = await TodayOfAsync(context, clock, ids, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        var printed = new List<PrintedInvitation>(ids.Count);
        var rows = new List<Invitation>(ids.Count);
        foreach (var id in ids)
        {
            var inForce = NumberInForce(employments[id], today[id]);
            if (!ActivationCodes.TryNormalizeEmployeeNumber(inForce, out var number) || number != inForce)
            {
                throw new InvalidOperationException("An employee number outside the rule of EmployeeVocabulary.EmployeeNumber().");
            }

            var issued = await issuer.IssueAsync(id, number, ActivationChannel.Printed, now.UtcDateTime, cancellationToken).ConfigureAwait(false);
            var invitation = invitations.Find(row => row.EmployeeId == id && row.Status == Sent);
            if (invitation is null)
            {
                invitation = new Invitation
                {
                    Id = Guid.CreateVersion7(now),
                    EmployeeId = id,
                    Status = Sent,
                    CreatedAtUtc = now.UtcDateTime,
                    CreatedByUserId = command.Author,
                };
                context.Invitations.Add(invitation);
            }
            else
            {
                invitation.ReminderCount++;
                StructureWrites.Stamp(context, invitation, command.Author, timeProvider);
            }

            invitation.Channel = Channel;
            invitation.ActivationCodeId = issued.Id;
            invitation.SentAtUtc = now.UtcDateTime;
            invitation.ExpiresAtUtc = issued.ExpiresAtUtc;
            rows.Add(invitation);
            printed.Add(new PrintedInvitation(
                invitation.Id,
                id,
                workers[id].DisplayName,
                number,
                ActivationCodes.Display(issued.Code),
                InvitationRules.QrPayload(issued.Code, number),
                InvitationRules.Text(issued.ExpiresAtUtc)));
        }

        var changes = rows.Select(row => (row, OrganizationAudit.Invitation.Changes(context.Entry(row)))).ToList();
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            // The locks of the workers serialize the prints; the filtered unique key of the open invitations is the second barrier.
            return Error.Conflict(InvalidStateTransition, "Otro envío de la invitación de uno de los trabajadores terminó antes: vuelve a imprimir.");
        }

        foreach (var (row, rowChanges) in changes)
        {
            await audit.RecordAsync(OrganizationAudit.Actions.InvitationSent, OrganizationAudit.Entities.Invitation, row.Id, rowChanges, cancellationToken)
                .ConfigureAwait(false);
        }

        return new PrintedInvitations(printed);
    }

    /// <summary>
    /// The employee number of the sheet: the one of the labour relation in force today (from its hire date to its last day, both included), the one the
    /// worker uses at the kiosk; the number of a transfer on a later day is not theirs yet, and their code expires before it. A worker who starts later
    /// (a hire or a rehire on a later day) has none in force: theirs is the relation that starts.
    /// </summary>
    internal static string NumberInForce(IReadOnlyList<Employment> employments, DateOnly today) =>
        (employments.Where(row => row.HireDate <= today && (row.TerminationDate is not { } last || today <= last)).MaxBy(static row => row.HireDate)
            ?? employments.MaxBy(static row => row.HireDate)!).EmployeeNumber;

    /// <summary>Today for each worker in the zone of the work site of their adscription of today, as their view shows it, with one instant for all.</summary>
    internal static async Task<Dictionary<Guid, DateOnly>> TodayOfAsync(OrganizationDbContext context, IClock clock, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var instant = new EmployeeData.FixedClock(clock.GetCurrentInstant());
        var snapshots = await EmployeeData.TodayAsync(context, instant, ids, cancellationToken).ConfigureAwait(false);
        var sites = ids.ToDictionary(
            static id => id,
            id => snapshots[id].Assignment?.WorkSiteId ?? throw new InvalidOperationException("A worker without an adscription: a worker is registered with one."));
        var siteIds = sites.Values.Distinct().ToList();
        var zones = await context.WorkSites.AsNoTracking().Where(site => siteIds.Contains(site.Id))
            .ToDictionaryAsync(static site => site.Id, static site => site.TimeZone, cancellationToken).ConfigureAwait(false);
        return ids.ToDictionary(static id => id, id => WorkSiteRules.Today(instant, zones[sites[id]]).ToDateOnly());
    }
}

internal sealed class ListInvitationsValidator : IValidator<ListInvitationsQuery>
{
    public IReadOnlyList<Error> Validate(ListInvitationsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var errors = StructureQueries.PageErrors(status: null, instance.Limit, instance.Cursor, ListInvitationsHandler.Filters(instance));
        if (instance.Status is { } status && !InvitationRules.Statuses.Contains(status, StringComparer.Ordinal))
        {
            errors.Add(EmployerRules.Invalid("status", "El estado de una invitación es Sent, Activated, Expired o Revoked."));
        }

        if (instance.OlderThanDays is < 0 or > InvitationRules.MaxOlderThanDays)
        {
            errors.Add(EmployerRules.Invalid("olderThanDays", $"Los días desde el envío van de 0 a {InvitationRules.MaxOlderThanDays}."));
        }

        // The cursor is not signed (SUPUESTO of NameCursor): one made by hand with the fingerprint of the filters decodes, so its name must still be an
        // instant written by this list, or the query would fail (07 §1.5: an invalid cursor is a 400).
        if (NameCursor.Decode(instance.Cursor, ListInvitationsHandler.Filters(instance)) is { } after && !ListInvitationsHandler.TryReadSentAt(after.Name, out _))
        {
            errors.Add(EmployerRules.Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }
}

/// <summary>
/// The invitations of the workers of the scope, the oldest sending first (the ones to remind), then by id; with the name of each worker. The scope
/// applies to the worker of each invitation, and row-level security to the tenant. A sent invitation whose code expired is filtered and shown as
/// <c>Expired</c>, never as <c>Sent</c> (<see cref="InvitationRules.IsExpired"/>).
/// </summary>
internal sealed class ListInvitationsHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, TimeProvider timeProvider)
    : IQueryHandler<ListInvitationsQuery, InvitationPage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListInvitationsQuery query) =>
        StructureQueries.Filters(("status", query.Status), ("olderThanDays", query.OlderThanDays?.ToString(CultureInfo.InvariantCulture)));

    /// <summary>
    /// The sending instant in the name of a cursor of this list, written as the list writes it: the round-trip format in UTC (<c>…Z</c>). A name with an
    /// offset or without a zone is not one of its cursors.
    /// </summary>
    public static bool TryReadSentAt(string name, out DateTime sentAt) =>
        DateTime.TryParseExact(name, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out sentAt) && sentAt.Kind == DateTimeKind.Utc;

    private const string Sent = nameof(InvitationStatus.Sent);
    private const string Expired = nameof(InvitationStatus.Expired);

    public async Task<Result<InvitationPage>> Handle(ListInvitationsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var invitations = context.Invitations.AsNoTracking().WhereInScope(query.Scope, scopeFilter, static row => EmployeeId.From(row.EmployeeId));
        invitations = query.Status switch
        {
            null => invitations,
            Sent => invitations.Where(row => row.Status == Sent && row.ExpiresAtUtc > now),
            Expired => invitations.Where(row => row.Status == Expired || (row.Status == Sent && row.ExpiresAtUtc <= now)),
            var status => invitations.Where(row => row.Status == status),
        };

        if (query.OlderThanDays is { } days)
        {
            var sentBy = now.AddDays(-days);
            invitations = invitations.Where(row => row.SentAtUtc <= sentBy);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after && TryReadSentAt(after.Name, out var sentAt))
        {
            invitations = invitations.Where(row => row.SentAtUtc > sentAt || (row.SentAtUtc == sentAt && row.Id > after.Id));
        }

        // The join goes before the order and the page, so the order is the one of the outer query and not of a subquery that SQL may reorder.
        var page = await invitations
            .Join(context.Employees, static row => row.EmployeeId, static employee => employee.Id, static (row, employee) => new { row, employee.DisplayName })
            .OrderBy(static item => item.row.SentAtUtc)
            .ThenBy(static item => item.row.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).Select(item => InvitationRules.View(item.row, item.DisplayName, now)).ToList();
        var next = page.Count > limit
            ? new NameCursor(DateTime.SpecifyKind(page[limit - 1].row.SentAtUtc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture), page[limit - 1].row.Id)
                .Encode(filters)
            : null;
        return new InvitationPage(items, next);
    }
}
