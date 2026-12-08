using Jornada.Modules.Compliance.Domain.Documents;
using NodaTime;

namespace Jornada.Modules.Compliance.Domain.Privacy;

/// <summary>What a consent event is about (06 ENT-ConsentEvent <c>Purpose</c>).</summary>
internal enum ConsentPurpose
{
    /// <summary>The privacy notice was shown (PRV-005); it is not a consent: the record of the workday does not rest on consent (08 S-04).</summary>
    PrivacyNoticeShown,

    /// <summary>Informative location, separate and revocable (RF-ADM-014, PRV-006).</summary>
    Location,

    /// <summary>Biometrics: Phase 2 (RF-VER-006, D11); refused in the MVP.</summary>
    Biometric,

    /// <summary>Communications, separate and revocable (RF-ADM-014).</summary>
    Communications,
}

/// <summary>What happened (06 ENT-ConsentEvent <c>Action</c>).</summary>
internal enum ConsentAction
{
    /// <summary>The notice was shown (only with <see cref="ConsentPurpose.PrivacyNoticeShown"/>).</summary>
    Shown,

    /// <summary>The person granted the consent.</summary>
    Granted,

    /// <summary>The person revoked it.</summary>
    Revoked,
}

/// <summary>A consent event of a person.</summary>
/// <param name="Purpose">What it is about.</param>
/// <param name="Action">What happened.</param>
/// <param name="At">When, by the trusted time.</param>
/// <param name="Sequence">
/// Its place in the chain of the person (<c>LedgerSeq</c>), which orders their events: the trusted time of the server can go back (an NTP adjustment, two
/// instances with slightly different clocks), so a later event can carry an earlier time.
/// </param>
/// <param name="NoticeVersionNumber">With <see cref="ConsentPurpose.PrivacyNoticeShown"/>, the number of the version shown; otherwise null.</param>
internal sealed record ConsentFact(ConsentPurpose Purpose, ConsentAction Action, Instant At, long Sequence, int? NoticeVersionNumber = null);

/// <summary>What a request to grant or revoke a consent leads to.</summary>
internal enum ConsentDecision
{
    /// <summary>A new event is recorded.</summary>
    Record,

    /// <summary>The consent is already in that state: nothing is recorded and the answer is the current state.</summary>
    Unchanged,

    /// <summary>The purpose cannot be granted or revoked in the MVP, or is not a consent (400 <c>ValidationFailed</c>).</summary>
    NotAConsent,
}

/// <summary>
/// The consents of RF-ADM-014 (separate and revocable: informative location and communications; biometrics in Phase 2) and the privacy notice shown before
/// any capture (PRV-005, PRV-007).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> granting a consent already granted, or revoking one not granted, records nothing and answers with the current state, so a repeated tap
/// does not fill the chain with events that change nothing. A consent never granted counts as not granted.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the notice is shown again only when a substantial version comes after the last one shown (PRV-007: a minor change is notified, not shown
/// again as a step), with the same rule as the agreement (<see cref="DocumentVersions.Pending"/>).
/// </para>
/// </remarks>
internal static class Consents
{
    /// <summary>The purposes a person can grant or revoke in the MVP.</summary>
    public static readonly IReadOnlyList<ConsentPurpose> Revocable = [ConsentPurpose.Location, ConsentPurpose.Communications];

    /// <summary>
    /// Whether <paramref name="purpose"/> is granted after <paramref name="facts"/>: its last grant or revocation in the order of the chain
    /// (<see cref="ConsentFact.Sequence"/>), never of the clock.
    /// </summary>
    /// <param name="facts">The consent events of the person, in any order.</param>
    /// <param name="purpose">The purpose.</param>
    public static bool IsGranted(IReadOnlyCollection<ConsentFact> facts, ConsentPurpose purpose)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return facts.Where(fact => fact.Purpose == purpose && fact.Action is ConsentAction.Granted or ConsentAction.Revoked)
            .MaxBy(static fact => fact.Sequence)?.Action == ConsentAction.Granted;
    }

    /// <summary>What a request to <paramref name="action"/> the consent of <paramref name="purpose"/> leads to.</summary>
    /// <param name="facts">The consent events of the person, in any order.</param>
    /// <param name="purpose">The purpose.</param>
    /// <param name="action">Grant or revoke.</param>
    public static ConsentDecision Decide(IReadOnlyCollection<ConsentFact> facts, ConsentPurpose purpose, ConsentAction action)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!Revocable.Contains(purpose) || action is not (ConsentAction.Granted or ConsentAction.Revoked))
        {
            return ConsentDecision.NotAConsent;
        }

        return IsGranted(facts, purpose) == (action == ConsentAction.Granted) ? ConsentDecision.Unchanged : ConsentDecision.Record;
    }

    /// <summary>The version of the privacy notice the person must see before any capture, if any (PRV-005, PRV-007).</summary>
    /// <param name="facts">The consent events of the person, in any order.</param>
    /// <param name="versions">The published versions of the notice of their employer, in any order.</param>
    public static PublishedVersion? NoticePending(IReadOnlyCollection<ConsentFact> facts, IReadOnlyCollection<PublishedVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var last = facts.Where(static fact => fact.Purpose == ConsentPurpose.PrivacyNoticeShown && fact.NoticeVersionNumber is not null)
            .Select(static fact => fact.NoticeVersionNumber)
            .Max();
        return DocumentVersions.Pending(versions, last);
    }
}
