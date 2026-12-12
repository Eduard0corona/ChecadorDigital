using System.Text.Json;

namespace Jornada.Modules.Requests.Contracts.Approvals;

/// <summary>
/// What the module that owns a type of subject gives the approvals of Requests (ADR-020): the summary of a subject for the card of the inbox (07
/// API-Approvals <c>summary</c>). Implemented by that module, one for each <see cref="ApprovalSubjectType"/>; Requests never reads the tables of another
/// module (05 §3.4).
/// </summary>
public interface IApprovalSubjectProvider
{
    /// <summary>The type of subject it gives.</summary>
    ApprovalSubjectType SubjectType { get; }

    /// <summary>
    /// The summary of the subject in the tenant of the request, as a JSON object of the shape the owning module chooses: ids, enumerations, dates and
    /// instants, never free text or personal data (the inbox gets the name of the worker from Organization). Null when the subject does not exist.
    /// </summary>
    /// <param name="subjectId">The subject.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    ValueTask<JsonElement?> GetSummaryAsync(Guid subjectId, CancellationToken cancellationToken);
}
