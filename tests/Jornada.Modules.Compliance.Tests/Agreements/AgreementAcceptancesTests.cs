using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Jornada.Application.Authorization;
using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Tests.Agreements;

/// <summary>The acceptance that HR registers on paper, by the CCT or by the RIT (RN-189, BLK-F1-020 part 20g): what is validated and what enters the chain.</summary>
public sealed class AgreementAcceptancesTests
{
    private const string Hash = "ABCDEFabcdef0123456789ABCDEFabcdef0123456789ABCDEFabcdef01234567";
    private static readonly Guid Version = Guid.Parse("0193b0a1-0000-7000-8000-000000000001");
    private static readonly UserId Person = UserId.From(Guid.Parse("0193b0a1-0000-7000-8000-000000000002"));
    private static readonly Guid Employee = Guid.Parse("0193b0a1-0000-7000-8000-000000000003");

    [Theory]
    [InlineData("Paper", true)]
    [InlineData("Cct", true)]
    [InlineData("InternalRegulation", true)]
    [InlineData("Web", false)]
    [InlineData("App", false)]
    [InlineData("paper", false)]
    [InlineData(" Paper", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RN_189_HR_registers_only_its_own_channels_written_exactly_as_their_names(string? channel, bool registered)
    {
        var parsed = AgreementAcceptances.ChannelOf(channel);

        if (registered)
        {
            parsed.ShouldNotBeNull().ToString().ShouldBe(channel);
        }
        else
        {
            parsed.ShouldBeNull();
        }
    }

    [Fact]
    public void RN_189_the_reference_is_kept_without_spaces_at_the_ends_and_in_NFC_so_the_same_text_has_the_same_hash()
    {
        var decomposed = "Cláusula 12 del CCT";

        AgreementAcceptances.Reference($"  {decomposed}\t ").ShouldBe("Cláusula 12 del CCT".Normalize(NormalizationForm.FormC));
        AgreementAcceptances.EvidenceHash(AgreementAcceptances.Reference(decomposed)!)
            .ShouldBe(AgreementAcceptances.EvidenceHash(AgreementAcceptances.Reference("Cláusula 12 del CCT")!));
        AgreementAcceptances.EvidenceHash("Cláusula 12 del CCT").ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes("Cláusula 12 del CCT")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Papel firmado\narchivo 3")]
    [InlineData("Papel firmado\u0000")]
    public void RN_189_a_blank_reference_or_one_of_several_lines_is_not_kept(string? reference) =>
        AgreementAcceptances.Reference(reference).ShouldBeNull();

    [Fact]
    public void RN_189_the_reference_has_up_to_200_characters_after_trimming()
    {
        AgreementAcceptances.Reference(new string('a', AgreementAcceptances.ReferenceLength)).ShouldNotBeNull();
        AgreementAcceptances.Reference($" {new string('a', AgreementAcceptances.ReferenceLength)} ").ShouldNotBeNull();
        AgreementAcceptances.Reference(new string('a', AgreementAcceptances.ReferenceLength + 1)).ShouldBeNull();
    }

    [Theory]
    [InlineData(true, "Paper", "Expediente 14, archivo de RH", Hash, "")]
    [InlineData(true, "InternalRegulation", "Artículo 31 del reglamento interior", Hash, "")]
    [InlineData(false, "Paper", "Expediente 14", Hash, "versionId")]
    [InlineData(true, "Web", "Expediente 14", Hash, "channel")]
    [InlineData(true, null, "Expediente 14", Hash, "channel")]
    [InlineData(true, "Cct", null, Hash, "externalReference")]
    [InlineData(true, "Cct", "  ", Hash, "externalReference")]
    [InlineData(true, "Cct", "Cláusula\n12", Hash, "externalReference")]
    [InlineData(true, "Cct", "Cláusula 12", "abc", "contentSha256")]
    [InlineData(true, "Cct", "Cláusula 12", null, "contentSha256")]
    [InlineData(false, "App", "", "", "versionId,channel,externalReference,contentSha256")]
    public void RN_189_the_registration_names_the_version_a_channel_of_HR_a_reference_in_one_line_and_the_hash_of_the_text(
        bool withVersion, string? channel, string? reference, string? hash, string fields)
    {
        var command = new RecordAgreementAcceptanceCommand(
            Person, EmployeeScope.WholeTenant, Employee, new AgreementAcceptanceDraft(withVersion ? Version : null, channel, reference, hash));

        var errors = new RecordAgreementAcceptanceValidator().Validate(command);

        string.Join(',', errors.SelectMany(static error => error.FieldErrors?.Keys ?? [])).ShouldBe(fields);
    }

    [Fact]
    public void RN_161_what_HR_registers_carries_as_evidence_the_SHA_256_of_its_reference_with_no_device()
    {
        var act = new AgreementAcceptance
        {
            AgreementVersionId = Version,
            Action = "Accepted",
            Channel = "Paper",
            ContentSha256 = new byte[32],
            ExternalReference = "Expediente 14, archivo de RH",
        };

        var body = AnswerAgreementHandler.Body(act);

        ((string?)body["channel"]).ShouldBe("Paper");
        ((string?)body["evidenceSha256"]).ShouldBe(Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes("Expediente 14, archivo de RH"))));
        body["deviceId"].ShouldBeNull();
    }
}
