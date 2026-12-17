using Hangfire;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Identity.Activation;
using Jornada.Infrastructure.Jobs;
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
using Microsoft.Extensions.Logging;
using NodaTime;
using static Jornada.Modules.Organization.Employees.EmployeeVocabulary;

namespace Jornada.Modules.Organization.Invitations;

/// <summary>The jobs that send the invitations by e-mail of a tenant (<see cref="SendInvitationEmailJob"/>).</summary>
internal interface IInvitationEmailJobs
{
    /// <summary>Enqueues the e-mail of the invitation of a worker.</summary>
    /// <param name="tenant">The tenant of the worker.</param>
    /// <param name="employeeId">The worker.</param>
    /// <param name="requestedBy">Who asked.</param>
    /// <param name="requestedAtUtc">When it was asked (UTC).</param>
    void Enqueue(TenantId tenant, Guid employeeId, Guid requestedBy, DateTime requestedAtUtc);
}

/// <summary>The jobs on Hangfire, in the queue <c>notifications</c> (05 §9.2), each with its <see cref="TenantId"/> as argument (<c>TenantJobFilter</c>).</summary>
internal sealed class HangfireInvitationEmailJobs(IBackgroundJobClient client) : IInvitationEmailJobs
{
    public void Enqueue(TenantId tenant, Guid employeeId, Guid requestedBy, DateTime requestedAtUtc) =>
        client.Enqueue<SendInvitationEmailJob>(
            JornadaQueues.Notifications, job => job.RunAsync(tenant, employeeId, requestedBy, requestedAtUtc, CancellationToken.None));
}

/// <summary>
/// Gives each invitation by e-mail asked for (<see cref="InvitationEmailRequestedV1"/>, BLK-F1-009 part 9e) to the queue <c>notifications</c>. The arguments
/// of the job are ids and the instant of the request (the envelope of the message): never the address nor a code, which do not exist yet.
/// </summary>
internal sealed class InvitationEmailRequestedConsumer(IInvitationEmailJobs jobs) : IIntegrationEventConsumer<InvitationEmailRequestedV1>
{
    public Task HandleAsync(InvitationEmailRequestedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        jobs.Enqueue(context.TenantId, integrationEvent.EmployeeId.Value, integrationEvent.RequestedBy.Value, context.OccurredAt.ToDateTimeUtc());
        return Task.CompletedTask;
    }
}

/// <summary>
/// Sends the invitation of a worker by e-mail (RF-ADM-008, 05 §8.4 step 1, D58; BLK-F1-009 part 9e) in the queue <c>notifications</c>, inside its tenant
/// (<c>TenantJobFilter</c>), with <see cref="SendInvitationEmailCommand"/>: the code is issued, sent and forgotten in that one command, so it exists in clear
/// only in its memory. A provider that did not take the message (throttled or unavailable) rolls the command back and Hangfire retries the job
/// <see cref="Retries"/> times; each attempt issues a new code. A refused message, or a request with nothing to do, is logged without anything of the
/// worker and is not retried.
/// </summary>
internal sealed partial class SendInvitationEmailJob(IDispatcher dispatcher, ILogger<SendInvitationEmailJob> logger)
{
    /// <summary>How many times Hangfire retries an e-mail the provider did not take.</summary>
    public const int Retries = 3;

    /// <summary>Sends the e-mail, unless the request has nothing to do any more.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="employeeId">The worker.</param>
    /// <param name="requestedBy">Who asked.</param>
    /// <param name="requestedAtUtc">When it was asked (UTC): a sending of the invitation after it supersedes it.</param>
    /// <param name="cancellationToken">The stop of the worker.</param>
    /// <exception cref="InvitationEmailNotSentException">The provider did not take the message, or another sending ended first: Hangfire retries it.</exception>
    [AutomaticRetry(Attempts = Retries, DelaysInSeconds = [60, 300, 900], ExceptOn = [typeof(JobWithoutTenantException)])]
    public async Task RunAsync(TenantId tenant, Guid employeeId, Guid requestedBy, DateTime requestedAtUtc, CancellationToken cancellationToken)
    {
        var requestedAt = Instant.FromDateTimeUtc(DateTime.SpecifyKind(requestedAtUtc, DateTimeKind.Utc));
        var result = await dispatcher.Send(new SendInvitationEmailCommand(EmployeeId.From(employeeId), UserId.From(requestedBy), requestedAt), cancellationToken)
            .ConfigureAwait(false);
        if (result.IsSuccess)
        {
            LogOutcome(logger, result.Value);
            return;
        }

        if (result.Error!.Code == InvitationRules.EmailRejectedCode)
        {
            LogRejected(logger);
            return;
        }

        // The code only, never the message (05 §3.5, PRV-002).
        throw new InvitationEmailNotSentException($"The invitation by e-mail was not sent ({result.Error.Code}); Hangfire retries it.");
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Invitation by e-mail: {Outcome}.")]
    private static partial void LogOutcome(ILogger logger, InvitationEmailOutcome outcome);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Invitation by e-mail refused by the provider of e-mail: not retried, the invitation is unchanged.")]
    private static partial void LogRejected(ILogger logger);
}

/// <summary>The provider of e-mail did not take the invitation, or another sending of it ended first: the job is retried.</summary>
internal sealed class InvitationEmailNotSentException(string message) : Exception(message);

/// <summary>What an invitation by e-mail did.</summary>
internal enum InvitationEmailOutcome
{
    /// <summary>The provider took the e-mail: the invitation follows its code.</summary>
    Sent,

    /// <summary>The attempt broke after the e-mail left: it may have arrived, and the invitation follows its code.</summary>
    SentUnconfirmed,

    /// <summary>The invitation was sent or printed after the request: the later one stands, nothing is sent.</summary>
    Superseded,

    /// <summary>The worker no longer exists, is of the kiosk only, has no e-mail, has a termination or activated their account: nothing is sent.</summary>
    NotInvitable,

    /// <summary>E-mail is off in the worker (D58): nothing is sent.</summary>
    EmailOff,
}

/// <summary>Sends the invitation of a worker by e-mail (the job of <see cref="InvitationEmailRequestedV1"/>).</summary>
/// <param name="Employee">The worker.</param>
/// <param name="RequestedBy">Who asked: the invitation is stamped with them.</param>
/// <param name="RequestedAt">When it was asked.</param>
internal sealed record SendInvitationEmailCommand(EmployeeId Employee, UserId RequestedBy, Instant RequestedAt) : ICommand<InvitationEmailOutcome>;

/// <summary>
/// Under the lock of the worker (06 §1.4), checks again what the API checked (e-mail on, the data processing agreement, the worker exists, is not of the
/// kiosk only, has an e-mail, has no termination and did not activate) and that no sending of the invitation came after the request; then revokes the open
/// codes and issues a new one (<see cref="ActivationChannel.Email"/>, with the employee number in force today), moves the open invitation to e-mail with
/// one more reminder (or opens one), stamped with who asked, and sends the e-mail through Notifications (<see cref="INotificationRequests"/>) with the code
/// in memory. Only when the provider took it (or may have) does the command keep the code and the invitation and record <c>InvitationSent</c>, after the
/// e-mail, so the head of the audit log is not held while the provider answers.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the e-mail goes inside the transaction of the command. If the provider takes it and the commit then fails, the worker gets a code that
/// does not exist, and the retry sends another one; the opposite (a code kept whose e-mail never left) would leave the invitation <c>Sent</c> without an
/// e-mail. A message refused (<see cref="ActivationEmailOutcome.Rejected"/>) rolls back too, and the invitation stays as it was (<c>PREGUNTA ABIERTA</c>:
/// how human resources learn it).
/// </para>
/// <para>The code is never logged, audited, published nor returned: the audit entry carries the id of its row, as for a printed sheet.</para>
/// </remarks>
internal sealed class SendInvitationEmailHandler(
    OrganizationDbContext context,
    IActivationCodeIssuer issuer,
    INotificationRequests notifications,
    IAuditTrail audit,
    TimeProvider timeProvider,
    IClock clock,
    IDpaStatus dpa)
    : ICommandHandler<SendInvitationEmailCommand, InvitationEmailOutcome>
{
    private const string Sent = nameof(InvitationStatus.Sent);
    private const string Email = nameof(ActivationChannel.Email);

    public async Task<Result<InvitationEmailOutcome>> Handle(SendInvitationEmailCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!notifications.EmailEnabled)
        {
            return InvitationEmailOutcome.EmailOff;
        }

        var id = command.Employee.Value;
        if (await DpaGuard.RefusalAsync(dpa, cancellationToken).ConfigureAwait(false) is not null
            || !await EmploymentMoves.LockAsync(context, id, cancellationToken).ConfigureAwait(false))
        {
            return InvitationEmailOutcome.NotInvitable;
        }

        var worker = await context.Employees.AsNoTracking().Where(row => row.Id == id)
            .Select(static row => new { row.UsesKioskOnly, row.Email })
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        var employments = await context.Employments.AsNoTracking().Where(row => row.EmployeeId == id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var invitations = await context.Invitations.Where(row => row.EmployeeId == id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (worker.UsesKioskOnly
            || string.IsNullOrWhiteSpace(worker.Email)
            || employments.MaxBy(static row => row.HireDate)!.TerminationDate is not null
            || invitations.Exists(static row => row.Status == nameof(InvitationStatus.Activated)))
        {
            return InvitationEmailOutcome.NotInvitable;
        }

        var invitation = invitations.Find(static row => row.Status == Sent);
        if (invitation is not null && Instant.FromDateTimeUtc(DateTime.SpecifyKind(invitation.SentAtUtc, DateTimeKind.Utc)) > command.RequestedAt)
        {
            return InvitationEmailOutcome.Superseded;
        }

        var today = (await PrintInvitationsHandler.TodayOfAsync(context, clock, [id], cancellationToken).ConfigureAwait(false))[id];
        var inForce = PrintInvitationsHandler.NumberInForce(employments, today);
        if (!ActivationCodes.TryNormalizeEmployeeNumber(inForce, out var number) || number != inForce)
        {
            throw new InvalidOperationException("An employee number outside the rule of EmployeeVocabulary.EmployeeNumber().");
        }

        var now = timeProvider.GetUtcNow();
        var issued = await issuer.IssueAsync(id, number, ActivationChannel.Email, now.UtcDateTime, cancellationToken).ConfigureAwait(false);
        if (invitation is null)
        {
            invitation = new Invitation
            {
                Id = Guid.CreateVersion7(now),
                EmployeeId = id,
                Status = Sent,
                CreatedAtUtc = now.UtcDateTime,
                CreatedByUserId = command.RequestedBy,
            };
            context.Invitations.Add(invitation);
        }
        else
        {
            invitation.ReminderCount++;
            StructureWrites.Stamp(context, invitation, command.RequestedBy, timeProvider);
        }

        invitation.Channel = Email;
        invitation.ActivationCodeId = issued.Id;
        invitation.SentAtUtc = now.UtcDateTime;
        invitation.ExpiresAtUtc = issued.ExpiresAtUtc;
        var changes = OrganizationAudit.Invitation.Changes(context.Entry(invitation));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            // The lock of the worker serializes the sendings; the filtered unique key of the open invitations is the second barrier. The retry finds the
            // other sending, which came after the request, and sends nothing.
            return Error.Conflict(InvalidStateTransition, "Otro envío de la invitación del trabajador terminó antes.");
        }

        var outcome = await notifications.SendActivationEmailAsync(new ActivationEmail(issued.Id, worker.Email!, issued.Code), cancellationToken)
            .ConfigureAwait(false);
        switch (outcome)
        {
            case ActivationEmailOutcome.Sent or ActivationEmailOutcome.Unknown:
                await audit.RecordAsync(OrganizationAudit.Actions.InvitationSent, OrganizationAudit.Entities.Invitation, invitation.Id, changes, cancellationToken)
                    .ConfigureAwait(false);
                return outcome == ActivationEmailOutcome.Sent ? InvitationEmailOutcome.Sent : InvitationEmailOutcome.SentUnconfirmed;
            case ActivationEmailOutcome.Rejected:
                return Error.BusinessRule(InvitationRules.EmailRejectedCode, "El proveedor de correo rechazó la invitación.");
            default:
                return Error.Failure(InvitationRules.EmailNotSentCode, "El proveedor de correo no tomó la invitación por ahora.");
        }
    }
}
