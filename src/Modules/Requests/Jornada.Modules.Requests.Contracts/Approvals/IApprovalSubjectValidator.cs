using System.Text.Json;
using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Contracts.Approvals;

/// <summary>A decision about a subject, as the approver asks for it, before Requests keeps it.</summary>
/// <param name="SubjectId">The subject.</param>
/// <param name="Decision">What the approver decides.</param>
/// <param name="Changes">The <c>changes</c> of an approval with changes (07 API-Approvals), an object; null without changes.</param>
public sealed record ApprovalSubjectDecision(Guid SubjectId, ApprovalDecision Decision, JsonElement? Changes);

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
    /// Null when the module will apply the decision; otherwise why not, as the error of the API (a field of <c>changes</c>, a subject that no longer waits,
    /// a rule of the module). The messages are in es-MX and never carry the values sent.
    /// </summary>
    /// <param name="decision">The decision.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    ValueTask<Error?> ValidateAsync(ApprovalSubjectDecision decision, CancellationToken cancellationToken);
}
