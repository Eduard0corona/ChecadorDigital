namespace Jornada.Modules.Notifications.Contracts.NotificationRequests;

/// <summary>
/// What another module may ask of Notifications (05 §3.4: "nadie depende de él salvo por <c>INotificationRequests</c>"). Today only the e-mail of an
/// invitation to activate an account (RF-ADM-008, D58; BLK-F1-009 part 9e): Organization issues the code in the worker and hands it here, in memory, to go
/// out through the e-mail of the notifications (Azure Communication Services, its settings and its sender; ADR-013 decision 3), never through an adapter of
/// its own.
/// </summary>
/// <remarks>
/// SUPUESTO: a synchronous port, not an integration event. The e-mail carries the address and the code of the worker, which never travel in an event nor
/// reach the outbox (05 §3.5, PRV-002): the request lives only in the memory of the job that issued the code, and nothing of it is stored by
/// Notifications.
/// </remarks>
public interface INotificationRequests
{
    /// <summary>Whether e-mail is on in this environment (<c>Notifications:Email:Enabled</c>, D58). Off, nothing is sent.</summary>
    bool EmailEnabled { get; }

    /// <summary>
    /// Sends the e-mail of an activation code once, without retrying: whether to try again is for the caller, by the outcome. With e-mail off it sends
    /// nothing and answers <see cref="ActivationEmailOutcome.Disabled"/>. It may throw when the attempt is cancelled; its outcome is then unknown.
    /// </summary>
    /// <param name="email">The e-mail: who it goes to and the code.</param>
    /// <param name="cancellationToken">Cancels the attempt.</param>
    /// <returns>What became of it.</returns>
    Task<ActivationEmailOutcome> SendActivationEmailAsync(ActivationEmail email, CancellationToken cancellationToken);
}

/// <summary>
/// The e-mail of an activation code (05 §8.4 step 1, RF-ADM-008): where it goes and the code, in memory only. <see cref="ToString"/> hides both, so an
/// interpolation by mistake writes nothing of the worker nor the secret (08 PRV-029; invariant 9).
/// </summary>
/// <param name="OperationId">The id the provider gets for the attempt (ACS <c>Operation-Id</c>): the id of the row of the code, which names no person.</param>
/// <param name="Address">The e-mail of the worker (06 ENT-Employee <c>Email</c>, <b>DP</b>).</param>
/// <param name="Code">The code in its canonical form: 8 symbols of Crockford's base32 (<c>ActivationCodes</c>).</param>
public sealed record ActivationEmail(Guid OperationId, string Address, string Code)
{
    /// <summary>Never the address nor the code.</summary>
    public override string ToString() => $"{nameof(ActivationEmail)} {{ {nameof(OperationId)} = {OperationId:D} }}";
}

/// <summary>What became of the e-mail of an activation code.</summary>
public enum ActivationEmailOutcome
{
    /// <summary>The provider took it.</summary>
    Sent,

    /// <summary>The attempt broke after the message left: it may have arrived. Sending again could deliver two codes, the first one already revoked.</summary>
    Unknown,

    /// <summary>The provider did not take it for now (throttled or unavailable): it may be tried again later.</summary>
    NotSentRetry,

    /// <summary>The provider refused it (an address it does not accept, a sender out of service): trying again changes nothing.</summary>
    Rejected,

    /// <summary>E-mail is off in this environment (D58): nothing was sent.</summary>
    Disabled,
}
