using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Compliance.Domain.Documents;
using NodaTime;

namespace Jornada.Modules.Compliance.Domain.Agreements;

/// <summary>What a person did with a version of the agreement (06 ENT-AgreementAcceptance <c>Action</c>).</summary>
internal enum AgreementAction
{
    /// <summary>Accepted it, by themselves or on paper, CCT or internal regulation registered by HR.</summary>
    Accepted,

    /// <summary>
    /// Declined it: an explicit act of the person, recorded with <c>/me/agreement/decline</c> and chained as any other. Postponing the answer ("Ahora no"
    /// in the portal) is not a decline and records nothing (D14). Declining never blocks the punch (D15).
    /// </summary>
    Declined,
}

/// <summary>How an acceptance was given (06 ENT-AgreementAcceptance <c>Channel</c>, RN-168).</summary>
internal enum AgreementChannel
{
    /// <summary>In the mobile app, by the person.</summary>
    App,

    /// <summary>In the web portal, by the person.</summary>
    Web,

    /// <summary>On paper, with the scanned document, registered by HR.</summary>
    Paper,

    /// <summary>By a clause of the collective labor contract, registered by HR with its reference.</summary>
    Cct,

    /// <summary>By the internal work regulation, registered by HR with its reference.</summary>
    InternalRegulation,
}

/// <summary>The standing of a person before the agreement of their employer (06 ENT-EmployeeAgreementStatus <c>Status</c>, RN-168).</summary>
internal enum EmployeeAgreementStatus
{
    /// <summary>Never accepted a version.</summary>
    WithoutAgreement,

    /// <summary>Accepted a version and has nothing pending.</summary>
    Accepted,

    /// <summary>Accepted an earlier version and a substantial one is pending; their records stay tied to the accepted one (<c>NewerVersionPending</c>).</summary>
    PendingReacceptance,

    /// <summary>
    /// Declined the version pending with an explicit act (<c>/me/agreement/decline</c>); an earlier acceptance stays, and their records stay tied to it
    /// (RN-168). Postponing the answer records nothing and leaves the standing as it was.
    /// </summary>
    Declined,
}

/// <summary>An act of a person on a version of the agreement.</summary>
/// <param name="VersionId">The version.</param>
/// <param name="VersionNumber">Its number.</param>
/// <param name="Action">What they did.</param>
/// <param name="At">When, by the trusted time (06 <c>RecordedAtUtc</c>).</param>
internal sealed record AgreementAct(Guid VersionId, int VersionNumber, AgreementAction Action, Instant At);

/// <summary>The standing of a person, as the projection of 06 ENT-EmployeeAgreementStatus keeps it.</summary>
/// <param name="Status">Their state.</param>
/// <param name="AcceptedVersion">The last version they accepted; their records are tied to it (03 S-22).</param>
/// <param name="PendingVersion">The version they are asked to accept, if any.</param>
internal sealed record AgreementStanding(EmployeeAgreementStatus Status, Guid? AcceptedVersion, PublishedVersion? PendingVersion);

/// <summary>Why an act on the agreement is refused.</summary>
internal enum AgreementRefusal
{
    /// <summary>The act may be done.</summary>
    None,

    /// <summary>There is nothing to accept or decline: no version is pending (409 <c>InvalidStateTransition</c>).</summary>
    NothingPending,

    /// <summary>The version is not the one pending: only the exact version shown is accepted (UX-003; 409 <c>InvalidStateTransition</c>).</summary>
    NotThePendingVersion,

    /// <summary>The version pending was already declined (409 <c>InvalidStateTransition</c>).</summary>
    AlreadyDeclined,

    /// <summary>The channel cannot carry that act: the person declines only by themselves, and HR registers only paper, CCT or regulation.</summary>
    ChannelNotForAction,
}

/// <summary>
/// RN-168 and the machine of RN-189 for the acceptance of the agreement: the standing of a person from their acts and the published versions, whether an act
/// may be done, and which version was in force for them at an instant (the <c>NoAgreement</c> of RN-004).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> declining a version does not undo an earlier acceptance: whoever accepted v1 and declines v2 stays <c>Declined</c> with v1 accepted, and
/// their records stay tied to v1 (RN-168: "siguen ligados a la última versión aceptada"). Declining is not terminal: the person may accept the same version
/// later (UX-003: "Puedes hacerlo después desde Mis documentos"), and a new substantial version asks again.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> HR registers on paper, CCT or regulation only the version pending, the same rule as the person: the paper must carry the exact document
/// whose hash is kept.
/// </para>
/// </remarks>
internal static class AgreementStandings
{
    /// <summary>The standing of a person from their <paramref name="acts"/> and the published <paramref name="versions"/> of the agreement of their employer.</summary>
    /// <param name="acts">Their acts, in any order.</param>
    /// <param name="versions">The published versions of the agreement, in any order.</param>
    public static AgreementStanding Of(IReadOnlyCollection<AgreementAct> acts, IReadOnlyCollection<PublishedVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(versions);
        var ordered = acts.OrderBy(static act => act.At).ThenBy(static act => act.VersionNumber).ToList();
        var accepted = ordered.LastOrDefault(static act => act.Action == AgreementAction.Accepted);
        var pending = DocumentVersions.Pending(versions, accepted?.VersionNumber);
        if (pending is null)
        {
            return new(accepted is null ? EmployeeAgreementStatus.WithoutAgreement : EmployeeAgreementStatus.Accepted, accepted?.VersionId, null);
        }

        var status = ordered.LastOrDefault() is { Action: AgreementAction.Declined } last && last.VersionId == pending.Id
            ? EmployeeAgreementStatus.Declined
            : accepted is null ? EmployeeAgreementStatus.WithoutAgreement : EmployeeAgreementStatus.PendingReacceptance;
        return new(status, accepted?.VersionId, pending);
    }

    /// <summary>
    /// The standing of a person just before <paramref name="moment"/> (04 §2.2 <c>AgreementStatus</c>, MET-045; BLK-F1-032 part 32b-1): <see cref="Of"/>
    /// over their acts recorded before it and the versions published before it, the last of those being the one in force then.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> 06 keeps when a version was published, not when it was retired. A version retired today counts as retired at every moment, as the
    /// projection reads it (<c>compl.EmployeeAgreementStatus</c>): before its retirement, whoever accepted an earlier version reads <c>Accepted</c> and not
    /// <c>PendingReacceptance</c> or <c>Declined</c>. A superseded version is in force until the next one is published, which 06 does keep.
    /// </remarks>
    /// <param name="acts">Their acts, in any order.</param>
    /// <param name="versions">The published versions of the agreement of their employer, as they are now, in any order.</param>
    /// <param name="moment">The moment: what happened at it or after it does not count.</param>
    public static AgreementStanding Before(IReadOnlyCollection<AgreementAct> acts, IReadOnlyCollection<PublishedVersion> versions, Instant moment)
    {
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(versions);
        var published = versions.Where(version => version.PublishedAt < moment).ToList();
        var last = published.MaxBy(static version => version.Number);
        List<PublishedVersion> then =
        [
            .. published.Select(version => version.Status == DocumentVersionStatus.Retired
                ? version
                : version with { Status = version == last ? DocumentVersionStatus.Published : DocumentVersionStatus.Superseded }),
        ];
        return Of([.. acts.Where(act => act.At < moment)], then);
    }

    /// <summary>The status of a standing with the names of the contract of Compliance (<see cref="AgreementStatus"/>).</summary>
    /// <param name="status">The status.</param>
    public static AgreementStatus Contract(EmployeeAgreementStatus status) => status switch
    {
        EmployeeAgreementStatus.WithoutAgreement => AgreementStatus.WithoutAgreement,
        EmployeeAgreementStatus.Accepted => AgreementStatus.Accepted,
        EmployeeAgreementStatus.PendingReacceptance => AgreementStatus.PendingReacceptance,
        EmployeeAgreementStatus.Declined => AgreementStatus.Declined,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown status of the agreement."),
    };

    /// <summary>Whether <paramref name="action"/> on <paramref name="versionId"/> by <paramref name="channel"/> may be done in <paramref name="standing"/>.</summary>
    /// <param name="standing">The standing of the person now.</param>
    /// <param name="action">What is done.</param>
    /// <param name="channel">How.</param>
    /// <param name="versionId">The version it is done on.</param>
    public static AgreementRefusal Decide(AgreementStanding standing, AgreementAction action, AgreementChannel channel, Guid versionId)
    {
        ArgumentNullException.ThrowIfNull(standing);
        if (action == AgreementAction.Declined && !IsByThePerson(channel))
        {
            return AgreementRefusal.ChannelNotForAction;
        }

        if (standing.PendingVersion is not { } pending)
        {
            return AgreementRefusal.NothingPending;
        }

        if (pending.Id != versionId)
        {
            return AgreementRefusal.NotThePendingVersion;
        }

        return action == AgreementAction.Declined && standing.Status == EmployeeAgreementStatus.Declined ? AgreementRefusal.AlreadyDeclined : AgreementRefusal.None;
    }

    /// <summary>
    /// Whether the person acts through <paramref name="channel"/> by themselves (the app or the web portal); the other channels are registered by HR with
    /// their evidence (RN-168).
    /// </summary>
    /// <param name="channel">The channel.</param>
    public static bool IsByThePerson(AgreementChannel channel) => channel is AgreementChannel.App or AgreementChannel.Web;

    /// <summary>
    /// The version of the agreement in force for a person at <paramref name="instant"/>: the last one they accepted at or before it, whatever came after.
    /// Null when they had accepted none: their records of that moment are "no acordados" (RN-168, <c>NoAgreement</c>). The rule is the one of the
    /// contract that Attendance ties each workday with (<see cref="AgreementAcceptanceHistory.InForceAt"/>, part 20h), so both read it the same way.
    /// </summary>
    /// <param name="acts">Their acts, in any order.</param>
    /// <param name="instant">The moment of the record.</param>
    public static Guid? InForceAt(IReadOnlyCollection<AgreementAct> acts, Instant instant) => History(acts).InForceAt(instant)?.AgreementVersionId;

    /// <summary>The acceptances among the <paramref name="acts"/> of a person, as the contract of Compliance gives them (<see cref="IComplianceQueries"/>).</summary>
    /// <param name="acts">Their acts, in any order; the declines are left out.</param>
    public static AgreementAcceptanceHistory History(IEnumerable<AgreementAct> acts)
    {
        ArgumentNullException.ThrowIfNull(acts);
        return new(acts.Where(static act => act.Action == AgreementAction.Accepted)
            .Select(static act => new AcceptedAgreementVersion(act.VersionId, act.VersionNumber, act.At)));
    }
}
