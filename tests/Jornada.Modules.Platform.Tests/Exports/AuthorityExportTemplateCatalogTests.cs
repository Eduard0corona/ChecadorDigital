using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Exports;
using Jornada.Modules.Platform.Domain.Regulatory;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Exports;

/// <summary>
/// Which template is in force on a day and which earlier ones a tenant may choose (RN-242, RF-AUT-006, UX-075), and how a version is numbered and
/// published: the platform changes the official format without a deployment, and nothing a tenant chose before disappears.
/// </summary>
public sealed class AuthorityExportTemplateCatalogTests
{
    private static readonly LocalDate Day = new(2027, 3, 10);

    private static readonly AuthorityExportTemplateVersion OwnV1 = Version("JORNADA-PROPIA", 1, new(1970, 1, 1), null);

    private static readonly AuthorityExportTemplateVersion Stps2027 = Version("STPS-2027", 1, new(2027, 1, 1), null);

    [Fact]
    public void Without_a_template_named_in_the_catalogue_the_own_format_is_in_force()
    {
        AuthorityExportTemplateCatalog.InForce([OwnV1, Stps2027], formatCode: null, Day).ShouldBe(OwnV1);
    }

    [Fact]
    public void The_template_the_catalogue_names_is_in_force_from_its_first_day()
    {
        AuthorityExportTemplateCatalog.InForce([OwnV1, Stps2027], "STPS-2027", Day).ShouldBe(Stps2027);
        AuthorityExportTemplateCatalog.InForce([OwnV1, Stps2027], "STPS-2027", new(2027, 1, 1)).ShouldBe(Stps2027);
    }

    [Fact]
    public void A_named_template_without_a_published_version_that_day_leaves_the_own_format()
    {
        var draft = Stps2027 with { Id = Guid.NewGuid(), Version = 2, ValidFrom = new(2026, 1, 1), Status = AuthorityExportTemplateStatus.Draft };
        var retired = Stps2027 with { Id = Guid.NewGuid(), Version = 3, ValidFrom = new(2026, 1, 1), Status = AuthorityExportTemplateStatus.Retired };

        AuthorityExportTemplateCatalog.InForce([OwnV1, Stps2027], "STPS-2027", new(2026, 12, 31)).ShouldBe(OwnV1);
        AuthorityExportTemplateCatalog.InForce([OwnV1, draft, retired], "STPS-2027", Day).ShouldBe(OwnV1);
        AuthorityExportTemplateCatalog.InForce([OwnV1], "STPS-2099", Day).ShouldBe(OwnV1);
    }

    [Fact]
    public void A_version_ends_the_day_before_its_valid_to_and_the_next_one_takes_over()
    {
        var first = Stps2027 with { ValidTo = new LocalDate(2027, 7, 1) };
        var second = Version("STPS-2027", 2, new(2027, 7, 1), null);

        AuthorityExportTemplateCatalog.InForce([OwnV1, first, second], "STPS-2027", new(2027, 6, 30)).ShouldBe(first);
        AuthorityExportTemplateCatalog.InForce([OwnV1, first, second], "STPS-2027", new(2027, 7, 1)).ShouldBe(second);
    }

    [Fact]
    public void Without_any_version_of_the_own_format_nothing_is_in_force_and_nothing_is_offered()
    {
        AuthorityExportTemplateCatalog.InForce([Stps2027], formatCode: null, Day).ShouldBeNull();
        AuthorityExportTemplateCatalog.Choices([Stps2027], formatCode: null, Day).ShouldBeEmpty();
    }

    [Fact]
    public void The_choices_are_the_one_in_force_then_the_earlier_published_ones_newest_first()
    {
        var ownV2 = Version("JORNADA-PROPIA", 2, new(2027, 2, 1), null);
        var future = Version("STPS-2028", 1, new(2028, 1, 1), null);
        var retired = Version("STPS-2026", 1, new(2026, 6, 1), null) with { Status = AuthorityExportTemplateStatus.Retired };
        var draft = Version("STPS-2027", 2, new(2027, 3, 1), null) with { Status = AuthorityExportTemplateStatus.Draft };

        AuthorityExportTemplateCatalog.Choices([OwnV1, ownV2, Stps2027, future, retired, draft], "STPS-2027", Day)
            .ShouldBe([Stps2027, ownV2, OwnV1]);
    }

    [Fact]
    public void A_new_draft_takes_the_next_version_of_its_code_in_any_status()
    {
        var retired = Stps2027 with { Id = Guid.NewGuid(), Version = 4, Status = AuthorityExportTemplateStatus.Retired };

        AuthorityExportTemplateCatalog.NextVersion([OwnV1, Stps2027, retired], "STPS-2027").ShouldBe(5);
        AuthorityExportTemplateCatalog.NextVersion([OwnV1, Stps2027], "STPS-prueba").ShouldBe(1);
        AuthorityExportTemplateCatalog.NextVersion([OwnV1], "jornada-propia").ShouldBe(1);
    }

    [Fact]
    public void Only_a_draft_is_published_and_never_over_another_version_of_its_code()
    {
        var overlapping = Version("STPS-2027", 2, new(2027, 6, 1), null) with { Status = AuthorityExportTemplateStatus.Draft };
        var after = overlapping with { ValidFrom = new LocalDate(2027, 7, 1) };
        var before = overlapping with { ValidFrom = new LocalDate(2026, 1, 1), ValidTo = new LocalDate(2027, 1, 1) };
        var otherCode = overlapping with { Code = "STPS-prueba" };
        var closed = Stps2027 with { ValidTo = new LocalDate(2027, 7, 1) };

        AuthorityExportTemplateCatalog.PublishProblem([OwnV1, Stps2027], overlapping).ShouldBe(
            "Su vigencia se traslapa con la versión 1 publicada de STPS-2027: en cada día un código tiene a lo más una versión vigente.");
        AuthorityExportTemplateCatalog.PublishProblem([OwnV1, closed], overlapping).ShouldNotBeNull();
        AuthorityExportTemplateCatalog.PublishProblem([OwnV1, closed], after).ShouldBeNull();
        AuthorityExportTemplateCatalog.PublishProblem([OwnV1, Stps2027], before).ShouldBeNull();
        AuthorityExportTemplateCatalog.PublishProblem([OwnV1, Stps2027], otherCode).ShouldBeNull();
        AuthorityExportTemplateCatalog.PublishProblem([OwnV1, Stps2027 with { Status = AuthorityExportTemplateStatus.Retired }], overlapping).ShouldBeNull();
        AuthorityExportTemplateCatalog.PublishProblem([OwnV1], Stps2027).ShouldBe("Solo se publica un borrador: una versión publicada o retirada no cambia.");
    }

    [Theory]
    [InlineData("Draft", "Published", true)]
    [InlineData("Draft", "Retired", true)]
    [InlineData("Published", "Retired", true)]
    [InlineData("Published", "Draft", false)]
    [InlineData("Retired", "Published", false)]
    [InlineData("Retired", "Draft", false)]
    [InlineData("Draft", "Draft", false)]
    public void A_version_moves_forward_only(string from, string to, bool allowed) =>
        AuthorityExportTemplateCatalog.CanMove(Enum.Parse<AuthorityExportTemplateStatus>(from), Enum.Parse<AuthorityExportTemplateStatus>(to)).ShouldBe(allowed);

    [Theory]
    [InlineData("null")]
    [InlineData("\"STPS-2027\"")]
    [InlineData("\"STPS-prueba\"")]
    [InlineData("\"JORNADA-PROPIA\"")]
    public void The_official_format_is_null_or_the_code_of_a_template(string value)
    {
        RegulatoryShapes.Problem(LegalParameterKeys.AuthorityExportFormat, Json(value)).ShouldBeNull();
        AuthorityExportTemplateCatalog.FormatCode(Json(value)).ShouldBe(value == "null" ? null : value.Trim('"'));
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"STPS 2027\"")]
    [InlineData("\"-STPS\"")]
    [InlineData("\"Ñ-2027\"")]
    [InlineData("\"STPS-2027\\n\"")] // A final line feed: "$" would accept it and the template would fall silently to the own format (MINOR of #296).
    [InlineData("\"STPS-2027\\r\\n\"")]
    [InlineData("\"\\nSTPS-2027\"")]
    [InlineData("{\"code\":\"STPS-2027\"}")]
    [InlineData("1")]
    [InlineData("true")]
    public void Any_other_official_format_is_rejected_before_its_approvals(string value) =>
        RegulatoryShapes.Problem(LegalParameterKeys.AuthorityExportFormat, Json(value)).ShouldNotBeNull();

    [Theory]
    [InlineData("STPS-2027\n")]
    [InlineData("STPS-2027\r\n")]
    [InlineData("STPS-2027 ")]
    public void The_code_of_a_new_template_has_nothing_after_it(string code) => AuthorityExportTemplateCatalog.IsCode(code).ShouldBeFalse();

    [Fact]
    public void A_code_has_at_most_64_characters() =>
        RegulatoryShapes.Problem(LegalParameterKeys.AuthorityExportFormat, Json($"\"{new string('A', 65)}\"")).ShouldNotBeNull();

    private static AuthorityExportTemplateVersion Version(string code, int version, LocalDate from, LocalDate? to) =>
        new(Guid.NewGuid(), code, version, from, to, AuthorityExportTemplateStatus.Published);

    private static JsonElement Json(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
