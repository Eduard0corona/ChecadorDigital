using System.Buffers.Text;
using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Tests.Agreements;

/// <summary>The answer of the worker to their agreement (RF-ADM-013, RN-161, BLK-F1-020 part 20f-1): what is validated and what enters their chain.</summary>
public sealed class MyAgreementTests
{
    private static readonly Guid Version = Guid.Parse("0193b0a1-0000-7000-8000-000000000001");
    private static readonly UserId Person = UserId.From(Guid.Parse("0193b0a1-0000-7000-8000-000000000002"));

    [Fact]
    public void RN_161_the_body_of_AgreementAccepted_carries_the_fields_of_06_with_the_bytes_in_Base64Url_and_no_evidence_for_an_act_of_the_person()
    {
        var hash = Enumerable.Range(0, 32).Select(static value => (byte)value).ToArray();
        var commitment = Enumerable.Range(0, 32).Select(static value => (byte)(255 - value)).ToArray();
        var act = new AgreementAcceptance { AgreementVersionId = Version, Action = "Declined", Channel = "Web", ContentSha256 = hash, IpCommitment = commitment };

        var body = AnswerAgreementHandler.Body(act);

        body.Select(static field => field.Key).Order(StringComparer.Ordinal).ShouldBe(
            ["action", "agreementVersionId", "channel", "contentSha256", "deviceId", "evidenceSha256", "ipCommitment"]);
        ((string?)body["agreementVersionId"], (string?)body["action"], (string?)body["channel"]).ShouldBe((Version.ToString("D"), "Declined", "Web"));
        ((string?)body["contentSha256"]).ShouldBe(Base64Url.EncodeToString(hash));
        ((string?)body["ipCommitment"]).ShouldBe(Base64Url.EncodeToString(commitment));
        body["evidenceSha256"].ShouldBeNull("only the paper registered by HR carries a scan");
        body["deviceId"].ShouldBeNull("the web has no device");
    }

    [Fact]
    public void RN_161_without_an_address_the_body_says_so_with_a_null_commitment()
    {
        var act = new AgreementAcceptance { AgreementVersionId = Version, Action = "Accepted", Channel = "Web", ContentSha256 = new byte[32] };

        var body = AnswerAgreementHandler.Body(act);

        body.ContainsKey("ipCommitment").ShouldBeTrue();
        body["ipCommitment"].ShouldBeNull();
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("abc", false)]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000", true)]
    [InlineData("ABCDEFabcdef0123456789ABCDEFabcdef0123456789ABCDEFabcdef01234567", true)]
    [InlineData("g000000000000000000000000000000000000000000000000000000000000000", false)]
    public void RF_ADM_013_the_answer_names_the_version_read_and_its_hash_as_64_hexadecimal_characters(string? hash, bool valid)
    {
        var validator = new AnswerAgreementValidator();

        var withVersion = validator.Validate(new AnswerAgreementCommand(Person, AgreementAction.Accepted, new AgreementAnswerDraft(Version, hash)));
        var withoutVersion = validator.Validate(new AnswerAgreementCommand(Person, AgreementAction.Declined, new AgreementAnswerDraft(null, hash)));

        Fields(withVersion).ShouldBe(valid ? [] : ["contentSha256"]);
        Fields(withoutVersion).ShouldBe(valid ? ["versionId"] : ["versionId", "contentSha256"]);
    }

    private static List<string> Fields(IReadOnlyList<Error> errors) =>
        [.. errors.SelectMany(static error => error.FieldErrors?.Keys ?? [])];
}
