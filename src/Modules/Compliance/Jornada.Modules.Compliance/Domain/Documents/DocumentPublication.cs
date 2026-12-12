using Jornada.Modules.Compliance.Domain.Privacy;

namespace Jornada.Modules.Compliance.Domain.Documents;

/// <summary>Why a draft cannot be published.</summary>
internal enum PublicationRefusal
{
    /// <summary>It can be published.</summary>
    None,

    /// <summary>Some mandatory section is missing (NRM-015 for the agreement, PRV-004 for the full notice).</summary>
    MissingSections,

    /// <summary>The employer has no data protection contact (PRV-036).</summary>
    MissingDataContact,
}

/// <summary>The conditions to publish a draft of the agreement (NRM-015) or of the privacy notice (PRV-004, PRV-036).</summary>
/// <remarks>
/// <c>SUPUESTO:</c> the simplified notice has no mandatory sections of its own: what it must say comes from the configuration (UX-002) and the link to the full
/// notice is added by the screen. It does need the data contact, which UX-002 shows.
/// </remarks>
internal static class DocumentPublication
{
    /// <summary>Whether a draft of the agreement can be published.</summary>
    /// <param name="markdown">The text of the draft.</param>
    public static PublicationRefusal Agreement(string markdown) =>
        DocumentSections.Check(markdown, DocumentSections.Agreement).IsComplete ? PublicationRefusal.None : PublicationRefusal.MissingSections;

    /// <summary>Whether a draft of the privacy notice can be published.</summary>
    /// <param name="kind">Which text it is.</param>
    /// <param name="markdown">The text of the draft.</param>
    /// <param name="hasDataContact">Whether its employer has a data protection contact.</param>
    public static PublicationRefusal PrivacyNotice(PrivacyNoticeKind kind, string markdown, bool hasDataContact)
    {
        if (kind == PrivacyNoticeKind.Full && !DocumentSections.Check(markdown, DocumentSections.FullPrivacyNotice).IsComplete)
        {
            return PublicationRefusal.MissingSections;
        }

        return hasDataContact ? PublicationRefusal.None : PublicationRefusal.MissingDataContact;
    }
}
