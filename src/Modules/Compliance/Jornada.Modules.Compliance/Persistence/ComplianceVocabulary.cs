using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Domain.Privacy;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// The check constraints of the agreement, the privacy notice and the consents (BLK-F1-020 part 20b), written from the domain of part 20a, so a row the
/// domain refuses cannot be inserted either, whoever writes it.
/// </summary>
internal static class ComplianceVocabulary
{
    /// <summary>The statuses a version row takes: every one but <see cref="DocumentVersionStatus.Draft"/>, since a version is born published.</summary>
    public static IReadOnlyList<string> VersionStatuses { get; } =
        [.. Enum.GetValues<DocumentVersionStatus>().Where(static status => status != DocumentVersionStatus.Draft).Select(static status => status.ToString())];

    /// <summary>The status of the version in force: the filter of the index that keeps at most one per document (<see cref="DocumentVersions.InForce"/>).</summary>
    public const string InForceStatus = nameof(DocumentVersionStatus.Published);

    /// <summary>06 ENT-PrivacyNotice <c>Kind</c>.</summary>
    public static IReadOnlyList<string> NoticeKinds { get; } = Enum.GetNames<PrivacyNoticeKind>();

    /// <summary>06 ENT-AgreementAcceptance <c>Action</c>.</summary>
    public static IReadOnlyList<string> AgreementActions { get; } = Enum.GetNames<AgreementAction>();

    /// <summary>06 ENT-AgreementAcceptance <c>Channel</c>.</summary>
    public static IReadOnlyList<string> AgreementChannels { get; } = Enum.GetNames<AgreementChannel>();

    /// <summary>The channels through which the person acts by themselves (<see cref="AgreementStandings.IsByThePerson"/>).</summary>
    public static IReadOnlyList<string> PersonalChannels { get; } =
        [.. Enum.GetValues<AgreementChannel>().Where(AgreementStandings.IsByThePerson).Select(static channel => channel.ToString())];

    /// <summary>06 ENT-EmployeeAgreementStatus <c>Status</c>.</summary>
    public static IReadOnlyList<string> StandingStatuses { get; } = Enum.GetNames<EmployeeAgreementStatus>();

    /// <summary>06 ENT-ConsentEvent <c>Purpose</c>.</summary>
    public static IReadOnlyList<string> ConsentPurposes { get; } = Enum.GetNames<ConsentPurpose>();

    /// <summary>06 ENT-ConsentEvent <c>Action</c>.</summary>
    public static IReadOnlyList<string> ConsentActions { get; } = Enum.GetNames<ConsentAction>();

    /// <summary>06 §1.4, block <c>[E]</c>: a person acted.</summary>
    public const string UserActor = "User";

    /// <summary>06 §1.4, block <c>[E]</c>: a kiosk acted (it shows the notice to whoever uses it for the first time, UX-062).</summary>
    public const string KioskActor = "Kiosk";

    /// <summary>
    /// <c>CK_AgreementAcceptance_Declined</c>: the person declines only by themselves (D15; <see cref="AgreementStandings.Decide"/> refuses it through the
    /// channels of HR).
    /// </summary>
    public static string DeclinedCheck { get; } =
        $"[Action] = '{nameof(AgreementAction.Accepted)}' OR [Channel] IN ({Quoted(PersonalChannels)})";

    /// <summary>
    /// <c>CK_AgreementAcceptance_Evidence</c>: what the person does by themselves carries no evidence of HR; the paper carries the scan or, until the
    /// attachments exist, its description; the CCT and the regulation carry their clause (RN-168). Only the app has a device.
    /// </summary>
    public static string EvidenceCheck { get; } =
        $"([Channel] IN ({Quoted(PersonalChannels)}) AND [ExternalReference] IS NULL AND [EvidenceAttachmentId] IS NULL) "
        + $"OR ([Channel] = '{nameof(AgreementChannel.Paper)}' AND ([ExternalReference] IS NOT NULL OR [EvidenceAttachmentId] IS NOT NULL)) "
        + $"OR ([Channel] IN ('{nameof(AgreementChannel.Cct)}', '{nameof(AgreementChannel.InternalRegulation)}') AND [ExternalReference] IS NOT NULL)";

    /// <summary><c>CK_AgreementAcceptance_DeviceId</c>: only the app has a device.</summary>
    public static string DeviceCheck { get; } = $"[DeviceId] IS NULL OR [Channel] = '{nameof(AgreementChannel.App)}'";

    /// <summary>
    /// The versions each status has (<see cref="AgreementStandings.Of"/>): whether the last one accepted and the one pending are there (true), are not
    /// (false) or may be (null). Without an agreement nothing was accepted; accepted with nothing pending; a reacceptance pending after an accepted one; a
    /// decline of the version pending, accepted before or not.
    /// </summary>
    public static IReadOnlyList<(EmployeeAgreementStatus Status, bool? Accepted, bool? Pending)> StandingShapes { get; } =
    [
        (EmployeeAgreementStatus.WithoutAgreement, false, null),
        (EmployeeAgreementStatus.Accepted, true, false),
        (EmployeeAgreementStatus.PendingReacceptance, true, true),
        (EmployeeAgreementStatus.Declined, null, true),
    ];

    /// <summary><c>CK_EmployeeAgreementStatus_Shape</c>: <see cref="StandingShapes"/>.</summary>
    public static string StandingShapeCheck { get; } = string.Join(
        " OR ",
        StandingShapes.Select(static shape => $"([Status] = '{shape.Status}'{Has("AcceptedVersionId", shape.Accepted)}{Has("PendingVersionId", shape.Pending)})"));

    /// <summary>
    /// <c>CK_ConsentEvent_Shape</c>: the notice shown is the only event with <see cref="ConsentAction.Shown"/> and always names its version; a consent is
    /// granted or revoked (<see cref="Consents.Decide"/>).
    /// </summary>
    public static string ConsentShapeCheck { get; } =
        $"([Purpose] = '{nameof(ConsentPurpose.PrivacyNoticeShown)}' AND [Action] = '{nameof(ConsentAction.Shown)}' AND [PrivacyNoticeVersionId] IS NOT NULL) "
        + $"OR ([Purpose] <> '{nameof(ConsentPurpose.PrivacyNoticeShown)}' AND [Action] <> '{nameof(ConsentAction.Shown)}')";

    /// <summary>
    /// <c>CK_ConsentEvent_Actor</c>: a person acts with their user; a kiosk only shows the notice, and names itself as the device. The system never records
    /// a consent.
    /// </summary>
    public static string ConsentActorCheck { get; } =
        $"([ActorKind] = '{UserActor}' AND [ActorUserId] IS NOT NULL) "
        + $"OR ([ActorKind] = '{KioskActor}' AND [Purpose] = '{nameof(ConsentPurpose.PrivacyNoticeShown)}' AND [DeviceId] IS NOT NULL)";

    /// <summary>The longest text of a draft (<see cref="DocumentTemplate.MaxLength"/>).</summary>
    public static string DraftLengthCheck(string column) => $"[{column}] IS NULL OR LEN([{column}]) <= {DocumentTemplate.MaxLength}";

    /// <summary>The values as a list of SQL literals.</summary>
    public static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));

    // The condition on a nullable column: present, absent, or nothing when it may be either.
    private static string Has(string column, bool? present) => present switch
    {
        true => $" AND [{column}] IS NOT NULL",
        false => $" AND [{column}] IS NULL",
        null => string.Empty,
    };
}
