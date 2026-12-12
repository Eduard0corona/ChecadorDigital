namespace Jornada.Modules.Organization.Contracts.Dpa;

/// <summary>
/// What the guard of PRV-001 asks before a worker's data enters the tenant (05 §3.5: <c>DpaAccepted</c>): whether the tenant in scope accepted the version
/// in force of the data processing agreement. The registration, the rehiring and the invitations of Organization ask it first and refuse with 409
/// <see cref="DpaNotAccepted"/> (07 §1.2) while the answer is no.
/// </summary>
/// <remarks>
/// Organization declares it and Compliance, which owns the agreement (<c>compl.DpaAcceptance</c>), implements it: 05 §3.4 lets Compliance consume the
/// contracts of Organization, not the other way round (the precedent of <c>IApprovalSubjectProvider</c>). Without Compliance in the host, Organization
/// answers no and nobody registers workers (it fails closed).
/// </remarks>
public interface IDpaStatus
{
    /// <summary>The code of the refusal (07 §1.2: "Invitar o dar de alta sin DPA aceptado").</summary>
    public const string DpaNotAccepted = "DpaNotAccepted";

    /// <summary>Whether the tenant in scope accepted the version in force.</summary>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    ValueTask<bool> IsAcceptedAsync(CancellationToken cancellationToken);
}
