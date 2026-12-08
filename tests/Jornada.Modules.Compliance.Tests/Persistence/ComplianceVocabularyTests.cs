using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Domain.Privacy;
using Jornada.Modules.Compliance.Persistence;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Persistence;

/// <summary>
/// The check constraints of the agreement, the notice and the consents come from the domain (BLK-F1-020 part 20b), so the database and part 20a keep one
/// rule: what the domain produces fits the table, and what the domain refuses the table refuses too.
/// </summary>
public sealed class ComplianceVocabularyTests
{
    private static readonly Instant Start = Instant.FromUtc(2027, 1, 4, 16, 0);

    [Fact]
    public void RN_189_a_version_row_is_born_published_so_it_never_takes_the_draft_status()
    {
        ComplianceVocabulary.VersionStatuses.ShouldBe(["Published", "Superseded", "Retired"]);
        ComplianceVocabulary.InForceStatus.ShouldBe(nameof(DocumentVersionStatus.Published));
    }

    [Fact]
    public void D15_the_channels_that_may_decline_are_exactly_those_the_domain_lets_decline()
    {
        var pending = new PublishedVersion(Guid.CreateVersion7(), 1, DocumentVersionStatus.Published, true, Start);
        var standing = new AgreementStanding(EmployeeAgreementStatus.WithoutAgreement, null, pending);
        var declinable = Enum.GetValues<AgreementChannel>()
            .Where(channel => AgreementStandings.Decide(standing, AgreementAction.Declined, channel, pending.Id) != AgreementRefusal.ChannelNotForAction)
            .Select(static channel => channel.ToString());

        ComplianceVocabulary.PersonalChannels.ShouldBe(declinable, ignoreOrder: true);
        ComplianceVocabulary.PersonalChannels.ShouldBe(["App", "Web"], ignoreOrder: true);
        ComplianceVocabulary.DeclinedCheck.ShouldBe("[Action] = 'Accepted' OR [Channel] IN ('App', 'Web')");
    }

    [Fact]
    public void RN_168_every_standing_the_domain_reaches_fits_the_shape_of_its_status_and_every_status_has_one()
    {
        // Three versions, the second one minor, the third retired or in force; and every sequence of up to three acts on them.
        var v1 = new PublishedVersion(Guid.CreateVersion7(), 1, DocumentVersionStatus.Superseded, true, Start);
        var v2 = new PublishedVersion(Guid.CreateVersion7(), 2, DocumentVersionStatus.Superseded, false, Start.Plus(Duration.FromDays(30)));
        PublishedVersion[][] catalogs =
        [
            [],
            [v1 with { Status = DocumentVersionStatus.Published }],
            [v1, v2 with { Status = DocumentVersionStatus.Published }],
            [v1, v2, new(Guid.CreateVersion7(), 3, DocumentVersionStatus.Published, true, Start.Plus(Duration.FromDays(60)))],
            [v1, v2, new(Guid.CreateVersion7(), 3, DocumentVersionStatus.Retired, true, Start.Plus(Duration.FromDays(60)))],
        ];
        var reached = new HashSet<EmployeeAgreementStatus>();
        foreach (var versions in catalogs)
        {
            var moves = versions.SelectMany(static version => new[] { (version, AgreementAction.Accepted), (version, AgreementAction.Declined) }).ToList();
            foreach (var acts in Sequences(moves, 3))
            {
                var standing = AgreementStandings.Of(
                    [.. acts.Select((move, index) => new AgreementAct(move.version.Id, move.version.Number, move.Item2, Start.Plus(Duration.FromDays(90 + index))))],
                    versions);
                var shape = ComplianceVocabulary.StandingShapes.Single(shape => shape.Status == standing.Status);
                Fits(shape.Accepted, standing.AcceptedVersion).ShouldBeTrue($"{standing}: the accepted version of {standing.Status}");
                Fits(shape.Pending, standing.PendingVersion?.Id).ShouldBeTrue($"{standing}: the pending version of {standing.Status}");
                if (standing.AcceptedVersion is { } accepted && standing.PendingVersion is { } pending)
                {
                    accepted.ShouldNotBe(pending.Id, "CK_EmployeeAgreementStatus_Versions");
                }

                reached.Add(standing.Status);
            }
        }

        reached.ShouldBe(Enum.GetValues<EmployeeAgreementStatus>(), ignoreOrder: true, "every status is reached, so every shape is checked against the domain");
        ComplianceVocabulary.StandingShapes.Select(static shape => shape.Status).ShouldBe(Enum.GetValues<EmployeeAgreementStatus>(), ignoreOrder: true);
    }

    [Fact]
    public void PRV_005_the_notice_shown_is_not_a_consent_and_every_consent_the_domain_records_is_granted_or_revoked()
    {
        foreach (var purpose in Enum.GetValues<ConsentPurpose>())
        {
            foreach (var action in Enum.GetValues<ConsentAction>())
            {
                var granted = new[] { new ConsentFact(purpose, ConsentAction.Granted, Start, Sequence: 1) };
                var recorded = Consents.Decide([], purpose, action) == ConsentDecision.Record || Consents.Decide(granted, purpose, action) == ConsentDecision.Record;
                if (recorded)
                {
                    purpose.ShouldNotBe(ConsentPurpose.PrivacyNoticeShown, "the notice shown is recorded by its own command, never as a consent");
                    action.ShouldNotBe(ConsentAction.Shown, $"{purpose}: a consent is granted or revoked");
                }
            }
        }

        ComplianceVocabulary.ConsentShapeCheck.ShouldBe(
            "([Purpose] = 'PrivacyNoticeShown' AND [Action] = 'Shown' AND [PrivacyNoticeVersionId] IS NOT NULL) "
            + "OR ([Purpose] <> 'PrivacyNoticeShown' AND [Action] <> 'Shown')");
    }

    [Fact]
    public void the_vocabulary_of_each_column_is_its_enumeration_of_the_domain()
    {
        ComplianceVocabulary.AgreementActions.ShouldBe(["Accepted", "Declined"]);
        ComplianceVocabulary.AgreementChannels.ShouldBe(["App", "Web", "Paper", "Cct", "InternalRegulation"]);
        ComplianceVocabulary.StandingStatuses.ShouldBe(["WithoutAgreement", "Accepted", "PendingReacceptance", "Declined"]);
        ComplianceVocabulary.NoticeKinds.ShouldBe(["Full", "Simplified"]);
        ComplianceVocabulary.ConsentPurposes.ShouldBe(["PrivacyNoticeShown", "Location", "Biometric", "Communications"]);
        ComplianceVocabulary.ConsentActions.ShouldBe(["Shown", "Granted", "Revoked"]);
        ComplianceVocabulary.DraftLengthCheck("DraftMarkdown").ShouldBe($"[DraftMarkdown] IS NULL OR LEN([DraftMarkdown]) <= {DocumentTemplate.MaxLength}");
    }

    private static bool Fits(bool? shape, Guid? version) => shape switch
    {
        true => version is not null,
        false => version is null,
        null => true,
    };

    private static IEnumerable<List<T>> Sequences<T>(IReadOnlyList<T> moves, int length)
    {
        yield return [];
        if (length == 0)
        {
            yield break;
        }

        foreach (var move in moves)
        {
            foreach (var rest in Sequences(moves, length - 1))
            {
                yield return [move, .. rest];
            }
        }
    }
}
