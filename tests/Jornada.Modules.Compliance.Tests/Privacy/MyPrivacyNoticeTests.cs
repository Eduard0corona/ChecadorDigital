using System.Buffers.Text;
using Jornada.Modules.Compliance.Domain.Privacy;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Compliance.PrivacyNotices;
using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Tests.Privacy;

/// <summary>
/// The privacy notice and the consents of the worker (RF-ADM-014, PRV-005, BLK-F1-020 part 20f-2): what is validated, what enters their chain and how their
/// events read as the state of a consent.
/// </summary>
public sealed class MyPrivacyNoticeTests
{
    private static readonly Guid Version = Guid.Parse("0193b0a1-0000-7000-8000-000000000011");
    private static readonly UserId Person = UserId.From(Guid.Parse("0193b0a1-0000-7000-8000-000000000012"));
    private static readonly DateTime At = new(2026, 12, 8, 17, 30, 0, 125, DateTimeKind.Utc);
    private static readonly string ValidHash = new('a', 64);

    [Fact]
    public void RF_ADM_014_the_body_of_ConsentRecorded_carries_the_fields_of_06_with_the_hash_in_Base64Url()
    {
        var hash = Enumerable.Range(0, 32).Select(static value => (byte)value).ToArray();
        var row = new ConsentEvent { Purpose = "Location", Action = "Granted", PrivacyNoticeVersionId = Version, ContentSha256 = hash };

        var body = MyPrivacyNotices.Body(row);

        body.Select(static field => field.Key).Order(StringComparer.Ordinal).ShouldBe(["action", "contentSha256", "noticeVersionId", "purpose"]);
        ((string?)body["purpose"], (string?)body["action"], (string?)body["noticeVersionId"]).ShouldBe(("Location", "Granted", Version.ToString("D")));
        ((string?)body["contentSha256"]).ShouldBe(Base64Url.EncodeToString(hash));
    }

    [Fact]
    public void RF_ADM_014_the_state_of_a_consent_is_its_last_grant_or_revocation_in_the_order_of_the_chain_even_in_the_same_millisecond()
    {
        // In the same millisecond, with the last event of the chain (seq 5) in the middle and in two orders, so neither the first nor the last row decides
        // by chance (nor the first of a tie): the state, and what the domain decides with, follow LedgerSeq.
        List<ConsentEvent> arrived = [Event("Location", "Granted", seq: 3), Event("Location", "Revoked", seq: 5), Event("Communications", "Granted", seq: 4)];
        foreach (var events in new[] { arrived, [arrived[2], arrived[1], arrived[0]] })
        {
            var location = MyPrivacyNotices.Consent(events, ConsentPurpose.Location);
            var communications = MyPrivacyNotices.Consent(events, ConsentPurpose.Communications);
            var facts = MyPrivacyNotices.Facts(events);

            (location.Purpose, location.Granted, location.PrivacyNoticeVersionId).ShouldBe(("Location", false, Version));
            location.ChangedAt.ShouldBe("2026-12-08T17:30:00.125Z");
            facts.Select(static fact => fact.Sequence).ShouldBe(events.Select(static row => row.LedgerSeq), "each fact carries its place in the chain");
            (communications.Granted, Consents.IsGranted(facts, ConsentPurpose.Communications)).ShouldBe((true, true));
            Consents.IsGranted(facts, ConsentPurpose.Location).ShouldBeFalse("the revocation is the last event of the chain");
            Consents.Decide(facts, ConsentPurpose.Location, ConsentAction.Granted).ShouldBe(ConsentDecision.Record);
        }
    }

    [Fact]
    public void RF_ADM_014_a_consent_never_granted_or_revoked_is_not_granted_and_has_no_date()
    {
        var consent = MyPrivacyNotices.Consent([Event("Location", "Granted", seq: 1)], ConsentPurpose.Communications);

        (consent.Purpose, consent.Granted, consent.ChangedAt, consent.PrivacyNoticeVersionId).ShouldBe(("Communications", false, null, null));
    }

    [Theory]
    [InlineData("Location", true, true, "")]
    [InlineData("Communications", true, true, "")]
    [InlineData("Location", false, false, "")]
    [InlineData("Communications", false, true, "")]
    [InlineData("Location", true, false, "body")]
    [InlineData("Biometric", true, true, "purpose")]
    [InlineData("PrivacyNoticeShown", false, false, "purpose")]
    [InlineData("location", false, false, "purpose")]
    [InlineData("Biometric", true, false, "purpose,body")]
    public void RF_ADM_014_only_location_and_communications_are_granted_or_revoked_and_a_grant_names_the_full_notice_read(
        string purpose, bool grant, bool withReading, string expected)
    {
        var reading = withReading ? new NoticeReadingDraft(Version, ValidHash) : null;
        var command = new ChangeConsentCommand(Person, purpose, grant ? ConsentAction.Granted : ConsentAction.Revoked, reading);

        var errors = new ChangeConsentValidator().Validate(command);

        Fields(errors).ShouldBe(expected.Length == 0 ? [] : expected.Split(','));
    }

    [Fact]
    public void D11_the_refusal_of_biometrics_says_it_comes_in_phase_2()
    {
        var errors = new ChangeConsentValidator().Validate(new ChangeConsentCommand(Person, "Biometric", ConsentAction.Granted, new NoticeReadingDraft(Version, ValidHash)));

        errors.Single().FieldErrors!["purpose"].Single().ShouldContain("Fase 2");
    }

    [Theory]
    [InlineData(true, "0000000000000000000000000000000000000000000000000000000000000000", "")]
    [InlineData(true, "ABCDEFabcdef0123456789ABCDEFabcdef0123456789ABCDEFabcdef01234567", "")]
    [InlineData(true, "abc", "contentSha256")]
    [InlineData(false, null, "versionId,contentSha256")]
    public void PRV_005_the_acknowledgement_names_the_version_seen_and_its_hash_as_64_hexadecimal_characters(bool withVersion, string? hash, string expected)
    {
        var command = new AcknowledgePrivacyNoticeCommand(Person, new NoticeReadingDraft(withVersion ? Version : null, hash));

        var errors = new AcknowledgePrivacyNoticeValidator().Validate(command);

        Fields(errors).ShouldBe(expected.Length == 0 ? [] : expected.Split(','));
    }

    [Fact]
    public void PRV_005_an_acknowledgement_without_a_body_is_refused()
    {
        Fields(new AcknowledgePrivacyNoticeValidator().Validate(new AcknowledgePrivacyNoticeCommand(Person, null))).ShouldBe(["body"]);
    }

    private static ConsentEvent Event(string purpose, string action, long seq) => new()
    {
        Purpose = purpose,
        Action = action,
        PrivacyNoticeVersionId = Version,
        ContentSha256 = new byte[32],
        LedgerSeq = seq,
        RecordedAtUtc = At,
    };

    private static List<string> Fields(IReadOnlyList<Error> errors) =>
        [.. errors.SelectMany(static error => error.FieldErrors?.Keys ?? [])];
}
