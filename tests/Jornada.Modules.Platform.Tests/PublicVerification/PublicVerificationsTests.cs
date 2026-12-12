using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.Modules.Platform.PublicVerification;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.PublicVerification;

/// <summary>
/// The rules of the public registry of verification (06 ENT-PublicVerificationRecord; BLK-F1-031 part 31d): the form of a code, the name of the employer
/// a third party may read, what the consumer of <see cref="RegisterPublicVerificationV1"/> keeps, and when a record vouches for its document.
/// </summary>
public sealed class PublicVerificationsTests
{
    private static readonly RegisterPublicVerificationV1 Command = new(
        "V7Q2-K9M4-XP3D",
        Guid.Parse("0199e000-0000-7000-8000-0000000000f1"),
        PublicVerificationKind.AuthorityExport,
        new byte[32],
        "Comercial del Norte, S.A. de C.V.",
        9,
        Instant.FromUtc(2027, 3, 9, 18, 0, 6) + Duration.FromTicks(1_234_567));

    [Theory]
    [InlineData("V7Q2-K9M4-XP3D", true)]
    [InlineData("0000-ZZZZ-9ABH", true)]
    [InlineData("v7q2-k9m4-xp3d", false)] // lower case: the page of verification normalizes what a person types, the registry does not
    [InlineData("V7Q2-K9M4-XP3U", false)] // U, I, L and O are not in Crockford's base32
    [InlineData("V7Q2-K9M4-XP3I", false)]
    [InlineData("V7Q2-K9M4-XP3L", false)]
    [InlineData("V7Q2-K9M4-XP3O", false)]
    [InlineData("V7Q2K9M4XP3D", false)]
    [InlineData("V7Q2-K9M4-XP3", false)]
    [InlineData("V7Q2-K9M4-XP3D-", false)]
    [InlineData("V7Q2-K9M4-XP3D\n", false)]
    [InlineData(" V7Q2-K9M4-XP3D", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_code_has_the_form_a_document_prints(string? code, bool isCode) => PublicVerifications.IsCode(code).ShouldBe(isCode);

    [Theory]
    [InlineData("Comercial del Norte, S.A. de C.V.", "CNO010101AB1", "Comercial del Norte, S.A. de C.V.")] // persona moral: 12 characters
    [InlineData("Ana Torres López", "TOLA800101AB1", null)] // persona física: 13 characters, and its name is personal data
    [InlineData("Comercial del Norte, S.A. de C.V.", "CNO010101AB", null)] // any other RFC: conservatively, no name
    [InlineData("Comercial del Norte, S.A. de C.V.", null, null)]
    [InlineData("   ", "CNO010101AB1", null)]
    [InlineData(null, "CNO010101AB1", null)]
    public void Only_the_legal_name_of_a_persona_moral_reaches_the_registry(string? legalName, string? rfc, string? shown) =>
        PublicVerifications.EmployerLegalName(legalName, rfc).ShouldBe(shown);

    [Fact]
    public void A_name_longer_than_the_column_never_reaches_the_registry_cut()
    {
        PublicVerifications.EmployerLegalName(new string('A', 254), "CNO010101AB1").ShouldBe(new string('A', 254));
        PublicVerifications.EmployerLegalName(new string('A', 255), "CNO010101AB1").ShouldBeNull();
    }

    [Fact]
    public void The_registry_keeps_a_command_in_form_with_its_tenant_its_instant_to_the_millisecond_and_no_expiry_nor_revocation()
    {
        RegisterPublicVerificationConsumer.IsInForm(Command).ShouldBeTrue();
        RegisterPublicVerificationConsumer.IsInForm(Command with { EmployerLegalName = null }).ShouldBeTrue("a persona física: \"Patrón registrado\"");
        RegisterPublicVerificationConsumer.IsInForm(Command with { RecordCount = 0 }).ShouldBeTrue("a package without rows is still a package");

        var tenant = Guid.Parse("0199a000-0000-7000-8000-00000000000a");
        var row = RegisterPublicVerificationConsumer.Row(Command, tenant);
        (row.Code, row.TenantId, row.ExportJobId, row.Kind, row.EmployerLegalName, row.RecordCount)
            .ShouldBe((Command.Code, tenant, Command.ExportJobId, "AuthorityExport", Command.EmployerLegalName, 9));
        row.ManifestSha256.ShouldBe(Command.ManifestSha256.ToArray());
        row.GeneratedAtUtc.ShouldBe(new DateTime(2027, 3, 9, 18, 0, 6, 123, DateTimeKind.Utc));
        (row.ExpiresAtUtc, row.RevokedAtUtc).ShouldBe((null, null));
    }

    [Fact]
    public void A_command_the_registry_cannot_keep_is_out_of_form()
    {
        RegisterPublicVerificationV1[] refused =
        [
            Command with { Code = "v7q2-k9m4-xp3d" },
            Command with { Code = "V7Q2-K9M4-XP3D-0" },
            Command with { ExportJobId = Guid.Empty },
            Command with { Kind = (PublicVerificationKind)42 },
            Command with { ManifestSha256 = new byte[31] },
            Command with { ManifestSha256 = ReadOnlyMemory<byte>.Empty },
            Command with { EmployerLegalName = string.Empty },
            Command with { EmployerLegalName = " " },
            Command with { EmployerLegalName = new string('A', 255) },
            Command with { RecordCount = -1 },
        ];
        refused.ShouldAllBe(static command => !RegisterPublicVerificationConsumer.IsInForm(command));
    }

    [Fact]
    public void A_record_vouches_for_its_document_until_it_is_revoked_or_expires()
    {
        var generated = Instant.FromUtc(2027, 3, 9, 18, 0);
        var now = Instant.FromUtc(2027, 4, 1, 0, 0);
        var entry = new PublicVerificationEntry("V7Q2-K9M4-XP3D", Guid.CreateVersion7(), PublicVerificationKind.AuthorityExport, new byte[32], null, 9, generated, null, null);

        entry.IsInForceAt(now).ShouldBeTrue("no expiry and no revocation: as long as its export");
        (entry with { RevokedAt = generated + Duration.FromDays(1) }).IsInForceAt(now).ShouldBeFalse();
        (entry with { ExpiresAt = now }).IsInForceAt(now).ShouldBeFalse();
        (entry with { ExpiresAt = now + Duration.FromMilliseconds(1) }).IsInForceAt(now).ShouldBeTrue();
    }
}
