namespace Jornada.Modules.Compliance.Domain.Privacy;

/// <summary>Which text of the privacy notice a version carries (06 ENT-PrivacyNotice <c>Kind</c>).</summary>
internal enum PrivacyNoticeKind
{
    /// <summary>The full notice of art. 15 LFPDPPP (PRV-004), downloadable.</summary>
    Full,

    /// <summary>The simplified notice shown before any capture, with the link to the full one (PRV-005, UX-002).</summary>
    Simplified,
}
