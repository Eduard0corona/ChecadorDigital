using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Domain.Privacy;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Privacy;

/// <summary>The separate and revocable consents (RF-ADM-014) and the privacy notice shown before any capture (PRV-005, PRV-007).</summary>
public sealed class ConsentsTests
{
    private static readonly Instant Start = Instant.FromUtc(2027, 1, 4, 16, 0);

    [Fact]
    public void RF_ADM_014_location_and_communications_are_granted_and_revoked_separately()
    {
        var facts = new List<ConsentFact>();
        Consents.IsGranted(facts, ConsentPurpose.Location).ShouldBeFalse("never granted counts as not granted");
        Consents.Decide(facts, ConsentPurpose.Location, ConsentAction.Granted).ShouldBe(ConsentDecision.Record);

        facts.Add(new(ConsentPurpose.Location, ConsentAction.Granted, Start));
        Consents.IsGranted(facts, ConsentPurpose.Location).ShouldBeTrue();
        Consents.IsGranted(facts, ConsentPurpose.Communications).ShouldBeFalse();
        Consents.Decide(facts, ConsentPurpose.Location, ConsentAction.Granted).ShouldBe(ConsentDecision.Unchanged);
        Consents.Decide(facts, ConsentPurpose.Location, ConsentAction.Revoked).ShouldBe(ConsentDecision.Record);
        Consents.Decide(facts, ConsentPurpose.Communications, ConsentAction.Revoked).ShouldBe(ConsentDecision.Unchanged);

        facts.Add(new(ConsentPurpose.Location, ConsentAction.Revoked, Start.Plus(Duration.FromDays(1))));
        Consents.IsGranted(facts, ConsentPurpose.Location).ShouldBeFalse();
    }

    [Fact]
    public void The_last_event_decides_whatever_order_they_arrive_in()
    {
        var facts = new[]
        {
            new ConsentFact(ConsentPurpose.Communications, ConsentAction.Granted, Start.Plus(Duration.FromDays(2))),
            new ConsentFact(ConsentPurpose.Communications, ConsentAction.Revoked, Start.Plus(Duration.FromDays(1))),
            new ConsentFact(ConsentPurpose.Communications, ConsentAction.Granted, Start),
        };

        Consents.IsGranted(facts, ConsentPurpose.Communications).ShouldBeTrue();
    }

    [Fact]
    public void D11_biometrics_and_the_notice_shown_are_not_consents_a_person_grants_in_the_MVP()
    {
        Consents.Decide([], ConsentPurpose.Biometric, ConsentAction.Granted).ShouldBe(ConsentDecision.NotAConsent);
        Consents.Decide([], ConsentPurpose.PrivacyNoticeShown, ConsentAction.Granted).ShouldBe(ConsentDecision.NotAConsent);
        Consents.Decide([], ConsentPurpose.Location, ConsentAction.Shown).ShouldBe(ConsentDecision.NotAConsent);
        Consents.Revocable.ShouldBe([ConsentPurpose.Location, ConsentPurpose.Communications]);
    }

    [Fact]
    public void PRV_005_PRV_007_the_notice_is_shown_first_and_again_only_after_a_substantial_version()
    {
        var v1 = new PublishedVersion(Guid.NewGuid(), 1, DocumentVersionStatus.Superseded, true, Start);
        var v2 = new PublishedVersion(Guid.NewGuid(), 2, DocumentVersionStatus.Published, false, Start.Plus(Duration.FromDays(30)));
        var shownV1 = new ConsentFact(ConsentPurpose.PrivacyNoticeShown, ConsentAction.Shown, Start.Plus(Duration.FromDays(1)), NoticeVersionNumber: 1);

        Consents.NoticePending([], [v1, v2]).ShouldBe(v2, "before any capture");
        Consents.NoticePending([shownV1], [v1, v2]).ShouldBeNull("a minor change is notified");
        Consents.NoticePending([shownV1], [v1, v2 with { IsSubstantial = true }]).ShouldBe(v2 with { IsSubstantial = true });
        Consents.NoticePending([shownV1 with { NoticeVersionNumber = 2 }], [v1, v2 with { IsSubstantial = true }]).ShouldBeNull();
        Consents.NoticePending([new ConsentFact(ConsentPurpose.Location, ConsentAction.Granted, Start)], [v1, v2]).ShouldBe(v2);
    }
}
