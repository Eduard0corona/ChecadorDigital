using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Dpa;
using Jornada.Modules.Compliance.Persistence;

namespace Jornada.Modules.Compliance.Tests.Dpa;

/// <summary>
/// The text of each version of the data processing agreement never changes (PRV-001): a tenant accepted that exact text, so a change to it is a new version,
/// which every tenant accepts again (BLK-F1-020 part 20c).
/// </summary>
public sealed class DpaDocumentTests
{
    [Fact]
    public void PRV_001_the_text_of_a_version_is_pinned_by_its_hash_so_a_new_text_needs_a_new_version()
    {
        // Changing the text without changing Version fails here: write the new text as a new version and pin its hash.
        (DpaDocument.Version, Convert.ToHexStringLower(DpaDocument.ContentSha256.AsSpan()))
            .ShouldBe(("2026-12", "2382945a385c19ef028611cc2925468d72ebb93fd725a5e2c6017985210b76db"));
    }

    [Fact]
    public void PRV_001_the_text_is_canonical_and_its_hash_is_that_of_the_text_served()
    {
        DpaDocument.Content.ShouldBe(DocumentTemplate.Canonical(DpaDocument.Content));
        DpaDocument.Content.ShouldNotContain('\r');
        DpaDocument.ContentSha256.ShouldBe(DocumentTemplate.Sha256(DpaDocument.Content));
        DpaDocument.Content.ShouldContain("Pendiente de revisión legal (PA-02)");
        DpaDocument.Version.Length.ShouldBeLessThanOrEqualTo(16);
    }

    [Fact]
    public void PRV_001_an_acceptance_names_the_version_and_the_hash_read_and_who_signs()
    {
        var hash = Convert.ToHexStringLower(DpaDocument.ContentSha256.AsSpan());
        DpaRules.Errors(new AcceptDpaDraft(DpaDocument.Version, hash, "Ana Pérez", "Representante legal")).ShouldBeEmpty();
        DpaRules.Errors(new AcceptDpaDraft(DpaDocument.Version, hash.ToUpperInvariant(), "Ana Pérez", "Representante legal")).ShouldBeEmpty();

        Fields(DpaRules.Errors(null)).ShouldBe(["body"]);
        Fields(DpaRules.Errors(new AcceptDpaDraft(null, null, null, null))).ShouldBe(["version", "contentSha256", "signatoryName", "signatoryRole"]);
        Fields(DpaRules.Errors(new AcceptDpaDraft(" ", hash[..63], " ", "\t"))).ShouldBe(["version", "contentSha256", "signatoryName", "signatoryRole"]);
        Fields(DpaRules.Errors(new AcceptDpaDraft(DpaDocument.Version, new string('g', 64), "Ana", "RH"))).ShouldBe(["contentSha256"]);

        var name = new string('a', ComplianceDbContext.SignatoryNameMaxLength);
        var role = new string('b', ComplianceDbContext.SignatoryRoleMaxLength);
        DpaRules.Errors(new AcceptDpaDraft(DpaDocument.Version, hash, $" {name} ", $" {role} ")).ShouldBeEmpty();
        Fields(DpaRules.Errors(new AcceptDpaDraft(DpaDocument.Version, hash, name + "a", role + "b"))).ShouldBe(["signatoryName", "signatoryRole"]);
    }

    private static string[] Fields(IReadOnlyList<SharedKernel.Error> errors) => [.. errors.SelectMany(static error => error.FieldErrors?.Keys ?? [])];
}
