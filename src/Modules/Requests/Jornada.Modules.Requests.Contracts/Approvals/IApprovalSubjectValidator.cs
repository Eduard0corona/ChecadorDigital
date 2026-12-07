using System.Text.Json;
using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Contracts.Approvals;

/// <summary>A decision about a subject, as the approver asks for it, before Requests keeps it.</summary>
/// <param name="SubjectId">The subject.</param>
/// <param name="Decision">What the approver decides.</param>
/// <param name="Changes">The <c>changes</c> of an approval with changes (07 API-Approvals), an object; null without changes.</param>
public sealed record ApprovalSubjectDecision(Guid SubjectId, ApprovalDecision Decision, JsonElement? Changes);

/// <summary>What the module that owns the subject answers about a decision (<see cref="IApprovalSubjectValidator"/>).</summary>
/// <param name="Refusal">Why the module will not apply it, as the error of the API; null when it will.</param>
/// <param name="Changes">
/// The <c>changes</c> the module validated, written again in its canonical form (the names of 07 in camelCase, only the values it reads, each in its
/// format of 07); null without changes or with a refusal. Requests keeps and publishes this text, never the body as it was sent: what is kept is what was
/// validated (ADR-020: the typed <c>changes</c>; 05 §3.4 rule 7: no free text in the events).
/// </param>
public sealed record ApprovalSubjectVerdict(Error? Refusal, string? Changes)
{
    /// <summary>The module will apply a decision without changes.</summary>
    public static ApprovalSubjectVerdict Admitted { get; } = new(null, null);

    /// <summary>The module will apply a decision with <paramref name="changes"/>, in its canonical form.</summary>
    /// <param name="changes">The canonical <c>changes</c>.</param>
    public static ApprovalSubjectVerdict AdmittedWith(string changes)
    {
        ArgumentException.ThrowIfNullOrEmpty(changes);
        return new(null, changes);
    }

    /// <summary>The module will not apply the decision.</summary>
    /// <param name="refusal">Why not.</param>
    public static ApprovalSubjectVerdict Refused(Error refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        return new(refusal, null);
    }
}

/// <summary>
/// What the module that owns a type of subject checks before Requests keeps a decision about it (ADR-020 <c>IApprovalSubjectValidator</c>: "revalida el
/// sujeto antes de aplicar la decisión"): that the subject still waits for the approval and that the <c>changes</c>, if any, have the shape of the type
/// and leave the subject valid. Implemented by that module, one for each <see cref="ApprovalSubjectType"/>; it reads only its own tables, in the tenant of
/// the request, and saves nothing.
/// </summary>
public interface IApprovalSubjectValidator
{
    /// <summary>The type of subject it checks.</summary>
    ApprovalSubjectType SubjectType { get; }

    /// <summary>
    /// Admitted when the module will apply the decision, with the canonical form of its <c>changes</c> if it has any; otherwise refused with why not, as
    /// the error of the API (a field of <c>changes</c>, a subject that no longer waits, a rule of the module). The messages are in es-MX and never carry
    /// the values sent.
    /// </summary>
    /// <param name="decision">The decision.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    ValueTask<ApprovalSubjectVerdict> ValidateAsync(ApprovalSubjectDecision decision, CancellationToken cancellationToken);
}
