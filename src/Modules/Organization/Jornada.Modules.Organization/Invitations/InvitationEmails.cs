using System.Globalization;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Identity;
using Jornada.Modules.Notifications.Contracts.NotificationRequests;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Domain.Invitations;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Organization.Employees.EmployeeVocabulary;

namespace Jornada.Modules.Organization.Invitations;

/// <summary>
/// Human resources invite a worker by e-mail (<c>POST /employees/{employeeId}/invitations</c>, RF-ADM-008, 05 §8.4 step 1, D58; BLK-F1-009 part 9e). The
/// API issues no code: it checks the worker and asks the worker host (<see cref="InvitationEmailRequestedV1"/>), which issues the code and sends it.
/// </summary>
/// <param name="Author">Who invites.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Draft">The channel.</param>
internal sealed record InviteEmployeeCommand(UserId Author, EmployeeScope Scope, Guid EmployeeId, InviteEmployeeDraft Draft) : ICommand<RequestedInvitations>;

/// <summary>Human resources send open invitations by e-mail again, in a batch (<c>POST /invitations/resend</c>, RF-ADM-008 CA2: "puede reenviar en lote").</summary>
/// <param name="Author">Who sends them.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="Draft">The invitations.</param>
internal sealed record ResendInvitationsCommand(UserId Author, EmployeeScope Scope, ResendInvitationsDraft Draft) : ICommand<RequestedInvitations>;

internal sealed class InviteEmployeeValidator : IValidator<InviteEmployeeCommand>
{
    public IReadOnlyList<Error> Validate(InviteEmployeeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.Draft?.Channel switch
        {
            nameof(ActivationChannel.Email) or nameof(ActivationChannel.Sms) => [],
            nameof(ActivationChannel.Printed) => [EmployerRules.Invalid("channel", "El código impreso se pide con POST /invitations/print: su respuesta lleva el código.")],
            _ => [EmployerRules.Invalid("channel", "El canal de la invitación es Email o Sms.")],
        };
    }
}

internal sealed class ResendInvitationsValidator : IValidator<ResendInvitationsCommand>
{
    public IReadOnlyList<Error> Validate(ResendInvitationsCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft?.InvitationIds is not { } ids || ids.Count == 0)
        {
            return [EmployerRules.Invalid("invitationIds", $"Falta qué reenviar: de 1 a {InvitationRules.MaxResent} invitaciones.")];
        }

        if (ids.Count > InvitationRules.MaxResent)
        {
            return [EmployerRules.Invalid("invitationIds", $"Se reenvían hasta {InvitationRules.MaxResent} invitaciones a la vez.")];
        }

        if (ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Count)
        {
            return [EmployerRules.Invalid("invitationIds", "Cada invitación va una vez y con su id.")];
        }

        return [];
    }
}

/// <summary>
/// Invites one worker by e-mail: the checks of <see cref="InvitationEmailRequests"/>, then the request to the worker host. An invitation by SMS is refused
/// (422 <c>InvitationChannelUnavailable</c>) until its provider exists (05 Q-02; BLK-F1-009 part 9k).
/// </summary>
internal sealed class InviteEmployeeHandler(
    OrganizationDbContext context,
    IEmployeeScopeFilter scopeFilter,
    INotificationRequests notifications,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider,
    IDpaStatus dpa)
    : ICommandHandler<InviteEmployeeCommand, RequestedInvitations>
{
    public async Task<Result<RequestedInvitations>> Handle(InviteEmployeeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Draft.Channel == nameof(ActivationChannel.Sms))
        {
            return InvitationEmailRequests.ChannelUnavailable("El envío por SMS todavía no está disponible: imprime el código o invita por correo.");
        }

        var requests = new InvitationEmailRequests(context, scopeFilter, notifications, outbox, audit, timeProvider, dpa);
        if (await requests.RefusalBeforeLocksAsync(cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (await requests.LockInScopeAsync(command.Scope, [command.EmployeeId], cancellationToken).ConfigureAwait(false) is { } outside)
        {
            return outside;
        }

        return await requests.RequestAsync(command.Author, [command.EmployeeId], cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Sends open invitations by e-mail again, all or none: each one exists (404), its worker is in the scope of the caller (403), and it is still open
/// (<c>Sent</c>, also once its code expired: it reads <c>Expired</c>) and went by e-mail (409 <c>InvalidStateTransition</c> with the reason
/// <c>AccountActivated</c>, <c>InvitationRevoked</c> or <c>InvitationNotByEmail</c>). Then the checks of <see cref="InvitationEmailRequests"/>.
/// </summary>
/// <remarks>
/// SUPUESTO (07 does not define the body): the invitations by their ids, as <c>GET /invitations</c> lists them. A printed invitation is sent again by
/// printing it (<c>POST /invitations/print</c>, part 9i-1), or by e-mail with <c>POST /employees/{employeeId}/invitations</c>, which moves it to e-mail.
/// </remarks>
internal sealed class ResendInvitationsHandler(
    OrganizationDbContext context,
    IEmployeeScopeFilter scopeFilter,
    INotificationRequests notifications,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider,
    IDpaStatus dpa)
    : ICommandHandler<ResendInvitationsCommand, RequestedInvitations>
{
    private const string Email = nameof(ActivationChannel.Email);

    public async Task<Result<RequestedInvitations>> Handle(ResendInvitationsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var requests = new InvitationEmailRequests(context, scopeFilter, notifications, outbox, audit, timeProvider, dpa);
        if (await requests.RefusalBeforeLocksAsync(cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var ids = command.Draft.InvitationIds!;
        var workers = await context.Invitations.AsNoTracking().Where(row => ids.Contains(row.Id))
            .ToDictionaryAsync(static row => row.Id, static row => row.EmployeeId, cancellationToken).ConfigureAwait(false);
        if (ids.FirstOrDefault(id => !workers.ContainsKey(id)) is var missing && missing != Guid.Empty)
        {
            return Error.NotFound(ErrorCodes.NotFound, "Una invitación del lote no existe.").WithReference(InvitationRules.InvitationReference, missing);
        }

        var employeeIds = ids.Select(id => workers[id]).Distinct().ToList();
        if (await requests.LockInScopeAsync(command.Scope, employeeIds, cancellationToken).ConfigureAwait(false) is { } outside)
        {
            return outside;
        }

        // Read again under the locks of their workers: a print or an activation that ended meanwhile is seen.
        var invitations = await context.Invitations.AsNoTracking().Where(row => ids.Contains(row.Id))
            .ToDictionaryAsync(static row => row.Id, cancellationToken).ConfigureAwait(false);
        foreach (var id in ids)
        {
            var (reason, message) = invitations[id] switch
            {
                { Status: nameof(InvitationStatus.Activated) } => (InvitationRules.ActivatedReason, "Un trabajador del lote ya activó su cuenta."),
                { Status: not nameof(InvitationStatus.Sent) } => (InvitationRules.RevokedReason, "Una invitación del lote ya no está abierta."),
                { Channel: not Email } => (InvitationRules.NotByEmailReason, "Una invitación del lote no se envió por correo: vuelve a imprimirla o invita por correo."),
                _ => (null, null),
            };
            if (reason is not null)
            {
                return Error.Conflict(InvalidStateTransition, message!).WithReason(reason).WithReference(InvitationRules.InvitationReference, id);
            }
        }

        return await requests.RequestAsync(command.Author, employeeIds, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The checks of a request of invitations by e-mail and the request itself, shared by <see cref="InviteEmployeeHandler"/> and
/// <see cref="ResendInvitationsHandler"/>. All or none: e-mail is on (422 <c>InvitationChannelUnavailable</c>, D58) and the tenant accepted its data
/// processing agreement (409 <c>DpaNotAccepted</c>); under the lock of each worker (06 §1.4), each one exists (404) and is in the scope of the caller
/// (403); none is of the kiosk only (422 <c>EmployeeKioskOnly</c>), has a termination or already activated their account (409), has no e-mail (422
/// <c>EmployeeWithoutEmail</c>) or got an invitation by e-mail less than <see cref="InvitationRules.EmailInterval"/> ago (422 <c>InvitationSentRecently</c>). Then, per
/// worker, <see cref="InvitationEmailRequestedV1"/> in the outbox and the entry <c>InvitationRequested</c> in the audit log, in the transaction of the
/// command. Nothing about the invitation or the codes changes here: the worker host changes them when it sends.
/// </summary>
internal sealed class InvitationEmailRequests(
    OrganizationDbContext context,
    IEmployeeScopeFilter scopeFilter,
    INotificationRequests notifications,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider,
    IDpaStatus dpa)
{
    private const string Sent = nameof(InvitationStatus.Sent);
    private const string Email = nameof(ActivationChannel.Email);

    /// <summary>The 422 <c>InvitationChannelUnavailable</c> of a channel that is off in this environment.</summary>
    public static Error ChannelUnavailable(string message) => Error.BusinessRule(InvitationRules.ChannelUnavailableCode, message);

    /// <summary>What refuses the request before any worker is read: e-mail off (D58) or the data processing agreement not accepted (PRV-001).</summary>
    public async Task<Error?> RefusalBeforeLocksAsync(CancellationToken cancellationToken)
    {
        if (!notifications.EmailEnabled)
        {
            return ChannelUnavailable("El envío por correo todavía no está disponible en este ambiente: imprime el código de activación.");
        }

        return await DpaGuard.RefusalAsync(dpa, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Takes the lock of each worker in one order (404 for one that does not exist) and checks that each one is in the scope (403).</summary>
    public async Task<Error?> LockInScopeAsync(EmployeeScope scope, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        // The locks in one order, so two requests (or a request and a print) of the same workers never wait on each other in a cycle.
        foreach (var id in ids.Order())
        {
            if (!await EmploymentMoves.LockAsync(context, id, cancellationToken).ConfigureAwait(false))
            {
                return EmployeeRules.NotFound();
            }
        }

        foreach (var id in ids)
        {
            if (!await scope.IncludesAsync(EmployeeId.From(id), scopeFilter, cancellationToken).ConfigureAwait(false))
            {
                return EmployeeRules.OutOfScope();
            }
        }

        return null;
    }

    /// <summary>Checks the workers, already locked and in scope, and asks the worker host for their e-mails.</summary>
    public async Task<Result<RequestedInvitations>> RequestAsync(UserId author, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var workers = await context.Employees.AsNoTracking().Where(row => ids.Contains(row.Id))
            .Select(static row => new { row.Id, row.UsesKioskOnly, HasEmail = row.Email != null && row.Email != string.Empty })
            .ToDictionaryAsync(static row => row.Id, cancellationToken).ConfigureAwait(false);

        // The messages never name the worker (an Error carries no personal data: it may reach a log); the problem answers their id as employeeId.
        if (ids.FirstOrDefault(id => workers[id].UsesKioskOnly) is var kiosk && kiosk != Guid.Empty)
        {
            return Error.BusinessRule(InvitationRules.KioskOnlyCode, "Un trabajador del lote marca solo en el kiosco, sin correo ni celular: no tiene cuenta que activar.")
                .WithReference(InvitationRules.EmployeeReference, kiosk);
        }

        // A termination ends the last relation (a transfer always opens another); one on a later day counts too: the worker is leaving.
        var employments = (await context.Employments.AsNoTracking().Where(row => ids.Contains(row.EmployeeId)).ToListAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(static row => row.EmployeeId)
            .ToDictionary(static group => group.Key, static group => group.MaxBy(static row => row.HireDate)!);
        if (ids.FirstOrDefault(id => employments[id].TerminationDate is not null) is var terminated && terminated != Guid.Empty)
        {
            return Error.Conflict(InvalidStateTransition, "Un trabajador del lote está dado de baja: no recibe código de activación.")
                .WithReason(InvitationRules.TerminatedReason)
                .WithReference(InvitationRules.EmployeeReference, terminated);
        }

        var invitations = await context.Invitations.AsNoTracking().Where(row => ids.Contains(row.EmployeeId)).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (ids.FirstOrDefault(id => invitations.Exists(row => row.EmployeeId == id && row.Status == nameof(InvitationStatus.Activated))) is var activated
            && activated != Guid.Empty)
        {
            return Error.Conflict(InvalidStateTransition, "Un trabajador del lote ya activó su cuenta.")
                .WithReason(InvitationRules.ActivatedReason)
                .WithReference(InvitationRules.EmployeeReference, activated);
        }

        if (ids.FirstOrDefault(id => !workers[id].HasEmail) is var withoutEmail && withoutEmail != Guid.Empty)
        {
            return Error.BusinessRule(InvitationRules.WithoutEmailCode, "Un trabajador del lote no tiene correo: agrégalo a sus datos o imprime su código.")
                .WithReference(InvitationRules.EmployeeReference, withoutEmail);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var recent = now - InvitationRules.EmailInterval;
        if (ids.FirstOrDefault(id => invitations.Exists(row => row.EmployeeId == id && row.Status == Sent && row.Channel == Email && row.SentAtUtc > recent)) is var
                justSent
            && justSent != Guid.Empty)
        {
            return Error.BusinessRule(
                    InvitationRules.SentRecentlyCode,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Un trabajador del lote recibió su invitación por correo hace menos de {InvitationRules.EmailIntervalMinutes} minutos: espera antes de reenviarla."))
                .WithReference(InvitationRules.EmployeeReference, justSent);
        }

        foreach (var id in ids)
        {
            outbox.Add(new InvitationEmailRequestedV1(EmployeeId.From(id), author));
        }

        foreach (var id in ids)
        {
            await audit.RecordAsync(
                    new AuditRecord(OrganizationAudit.Actions.InvitationRequested, OrganizationAudit.Entities.Employee, id.ToString("D"))
                    {
                        Scope = new JsonObject { ["channel"] = Email },
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return new RequestedInvitations(Email, ids);
    }
}
