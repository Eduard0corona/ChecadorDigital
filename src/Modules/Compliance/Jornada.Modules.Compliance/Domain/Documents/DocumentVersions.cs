using NodaTime;

namespace Jornada.Modules.Compliance.Domain.Documents;

/// <summary>The state of a version of the agreement or the privacy notice (06 ENT-TimeRecordingAgreementVersion <c>Status</c>, RN-189).</summary>
internal enum DocumentVersionStatus
{
    /// <summary>Being written; the only state that may be edited.</summary>
    Draft,

    /// <summary>The version in force of its document; at most one per document.</summary>
    Published,

    /// <summary>A later version was published.</summary>
    Superseded,

    /// <summary>Withdrawn by the administrator without a successor.</summary>
    Retired,
}

/// <summary>What is done to a version (RN-189).</summary>
internal enum DocumentVersionAction
{
    /// <summary>Change the text of a draft.</summary>
    Edit,

    /// <summary>Publish a draft (<c>TenantAdmin</c>).</summary>
    Publish,

    /// <summary>The system marks the version in force as superseded when another one is published.</summary>
    Supersede,

    /// <summary>Withdraw the version in force (<c>TenantAdmin</c>).</summary>
    Retire,
}

/// <summary>A published version as the standing of a person reads it: its number, when it was published and whether it changes something substantial.</summary>
/// <param name="Id">The version.</param>
/// <param name="Number">Its number within its document (06 <c>VersionNumber</c>), increasing.</param>
/// <param name="Status">Its state; <see cref="DocumentVersionStatus.Draft"/> never reaches here.</param>
/// <param name="IsSubstantial">Whether those who accepted or saw an earlier version must accept or see this one (PRV-007).</param>
/// <param name="PublishedAt">When it was published.</param>
internal sealed record PublishedVersion(Guid Id, int Number, DocumentVersionStatus Status, bool IsSubstantial, Instant PublishedAt);

/// <summary>The life of a version of a document (RN-189) and which version a person still has to accept or see (PRV-007).</summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> when a version is published, the administrator says whether the change is substantial (UX-097: "¿Es un cambio sustancial? Todas las
/// personas tendrán que aceptarlo de nuevo."; PRV-007: a substantial change asks to accept again, a minor one is notified). RN-189 passes every acceptance to
/// <c>PendingReacceptance</c> on any new version; here only a substantial one does. Whoever accepted an earlier version keeps it after a minor one, and their
/// records stay tied to the last version they accepted (03 S-22). Whoever never accepted is asked for the version in force. The first version of a document is
/// always substantial, since there is nothing before it. 06 has no column for it: <c>IsSubstantial</c> is a proposal of this part.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> retiring the version in force leaves nothing to accept, and the acceptances already given stay as the evidence of the records made under
/// them: a retired agreement does not turn those records into "no acordados".
/// </para>
/// </remarks>
internal static class DocumentVersions
{
    /// <summary>Whether <paramref name="action"/> may be done to a version in <paramref name="status"/>.</summary>
    /// <param name="status">The state of the version.</param>
    /// <param name="action">What is done to it.</param>
    public static bool Allows(DocumentVersionStatus status, DocumentVersionAction action) => (status, action) switch
    {
        (DocumentVersionStatus.Draft, DocumentVersionAction.Edit) => true,
        (DocumentVersionStatus.Draft, DocumentVersionAction.Publish) => true,
        (DocumentVersionStatus.Published, DocumentVersionAction.Supersede) => true,
        (DocumentVersionStatus.Published, DocumentVersionAction.Retire) => true,
        _ => false,
    };

    /// <summary>The state a version reaches by <paramref name="action"/>; <paramref name="action"/> must be allowed (<see cref="Allows"/>).</summary>
    /// <param name="status">The state of the version.</param>
    /// <param name="action">What is done to it.</param>
    public static DocumentVersionStatus After(DocumentVersionStatus status, DocumentVersionAction action) => Allows(status, action)
        ? action switch
        {
            DocumentVersionAction.Edit => DocumentVersionStatus.Draft,
            DocumentVersionAction.Publish => DocumentVersionStatus.Published,
            DocumentVersionAction.Supersede => DocumentVersionStatus.Superseded,
            _ => DocumentVersionStatus.Retired,
        }
        : throw new InvalidOperationException($"A version in {status} cannot be the object of {action} (RN-189).");

    /// <summary>The version in force of a document: the one <see cref="DocumentVersionStatus.Published"/>, if any.</summary>
    /// <param name="versions">The published versions of the document, in any order.</param>
    public static PublishedVersion? InForce(IReadOnlyCollection<PublishedVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions.SingleOrDefault(static version => version.Status == DocumentVersionStatus.Published);
    }

    /// <summary>
    /// The version a person still has to accept or see: the one in force, unless the last version they accepted or saw (<paramref name="lastNumber"/>) is that
    /// one or no substantial version came after it. Null when there is nothing to accept or see.
    /// </summary>
    /// <param name="versions">The published versions of the document, in any order.</param>
    /// <param name="lastNumber">The number of the last version the person accepted or saw; null if none.</param>
    public static PublishedVersion? Pending(IReadOnlyCollection<PublishedVersion> versions, int? lastNumber)
    {
        var current = InForce(versions);
        if (current is null || lastNumber is not { } last)
        {
            return current;
        }

        return versions.Any(version => version.Number > last && version.Number <= current.Number && version.IsSubstantial) ? current : null;
    }
}
