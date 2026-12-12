using System.Text.Json;
using Jornada.Modules.Platform.Exports;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Exports;

/// <summary>
/// The shape of a new version of an authority export template (BLK-F1-029 part 29c-2; RF-AUT-006, RN-242): checked when it is saved, every problem with
/// its field, and every problem of the definition with its path (UX-121).
/// </summary>
public sealed class CreateAuthorityExportTemplateValidatorTests
{
    private const string Definition =
        """{ "schema": "jornada-export-template/v1", "files": [{ "name": "jornadas", "dataset": "workdays", "format": "csv", "columns": [{ "field": "employee.number", "header": "Número" }] }] }""";

    private static readonly UserId Author = UserId.From(Guid.Parse("0193c000-0000-7000-8000-000000000001", System.Globalization.CultureInfo.InvariantCulture));

    private static readonly Guid Set = Guid.Parse("0193c000-0000-7000-8000-000000000002", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void A_version_with_its_code_validity_set_and_a_definition_the_generator_fills_has_no_problems() =>
        Validate(Draft()).ShouldBeEmpty();

    [Theory]
    [InlineData("STPS-2027")]
    [InlineData("STPS-prueba")]
    [InlineData("JORNADA-PROPIA")]
    public void A_code_of_letters_digits_and_hyphens_passes(string code) => Validate(Draft(code: code)).ShouldBeEmpty();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-STPS")]
    [InlineData("STPS 2027")]
    [InlineData("STPS_2027")]
    [InlineData("SÍ")]
    public void A_missing_or_malformed_code_is_a_problem_of_the_code(string? code) => Fields(Draft(code: code)).ShouldBe(["code"]);

    [Fact]
    public void A_code_longer_than_64_characters_is_a_problem_of_the_code()
    {
        Validate(Draft(code: new string('A', 64))).ShouldBeEmpty();
        Fields(Draft(code: new string('A', 65))).ShouldBe(["code"]);
    }

    [Theory]
    [InlineData(null, null, "validFrom")]
    [InlineData("2027-02-30", null, "validFrom")]
    [InlineData("27-01-01", null, "validFrom")]
    [InlineData("2027-01-01", "2027-01-01", "validTo")]
    [InlineData("2027-01-01", "2026-12-31", "validTo")]
    [InlineData("2027-01-01", "2028-1-1", "validTo")]
    public void A_validity_that_is_not_a_non_empty_half_open_range_of_iso_dates_is_a_problem(string? from, string? to, string field) =>
        Fields(Draft(from: from, to: to)).ShouldBe([field]);

    [Fact]
    public void A_validity_with_its_end_is_accepted() => Validate(Draft(from: "2027-01-01", to: "2027-01-02")).ShouldBeEmpty();

    [Fact]
    public void Without_its_version_of_the_catalogue_it_is_a_problem_of_the_set()
    {
        Fields(With("STPS-2027", "2027-01-01", null, null, Definition)).ShouldBe(["parameterSetId"]);
        Fields(With("STPS-2027", "2027-01-01", null, Guid.Empty, Definition)).ShouldBe(["parameterSetId"]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"jornada-export-template/v1\"")]
    public void A_definition_that_is_not_an_object_is_a_problem_of_the_definition(string definition) =>
        Validate(Draft(definition: definition)).ShouldHaveSingleItem().FieldErrors!["definition"]
            .ShouldBe(["Falta la definición: un objeto con su esquema y sus archivos."]);

    [Fact]
    public void A_missing_definition_is_a_problem_of_the_definition() =>
        Fields(new CreateAuthorityExportTemplateCommand(Author, new AuthorityExportTemplateDraft("STPS-2027", "2027-01-01", null, Set, default))).ShouldBe(["definition"]);

    [Fact]
    public void Each_problem_of_the_definition_comes_with_its_path()
    {
        var errors = Validate(Draft(definition: """{ "schema": "jornada-export-template/v1", "files": [{ "name": "jornadas", "dataset": "workdays", "format": "csv", "columns": [{ "field": "employee.salary", "header": "=1" }] }] }"""));

        errors.Select(static error => error.FieldErrors!.Single().Key).ShouldBe(["definition", "definition"]);
        errors.Select(static error => error.FieldErrors!.Single().Value.Single()).ShouldBe(
            [
                "files[0].columns[0].field: el campo \"employee.salary\" no existe en este conjunto de datos.",
                "files[0].columns[0].header: el encabezado no puede empezar con =, +, - ni @.",
            ]);
        errors.ShouldAllBe(static error => error.Code == ErrorCodes.ValidationFailed);
    }

    [Fact]
    public void Every_field_is_checked_at_once()
    {
        Fields(new CreateAuthorityExportTemplateCommand(Author, new AuthorityExportTemplateDraft(null, null, null, null, default)))
            .ShouldBe(["code", "validFrom", "parameterSetId", "definition"]);
        Validate(new CreateAuthorityExportTemplateCommand(Author, null!)).ShouldHaveSingleItem().FieldErrors!.Keys.ShouldBe(["body"]);
    }

    private static CreateAuthorityExportTemplateCommand Draft(string? code = "STPS-2027", string? from = "2027-01-01", string? to = null, string definition = Definition) =>
        With(code, from, to, Set, definition);

    private static CreateAuthorityExportTemplateCommand With(string? code, string? from, string? to, Guid? set, string definition)
    {
        using var document = JsonDocument.Parse(definition);
        return new CreateAuthorityExportTemplateCommand(Author, new AuthorityExportTemplateDraft(code, from, to, set, document.RootElement.Clone()));
    }

    private static IReadOnlyList<Error> Validate(CreateAuthorityExportTemplateCommand command) => new CreateAuthorityExportTemplateValidator().Validate(command);

    private static IEnumerable<string> Fields(CreateAuthorityExportTemplateCommand command) =>
        Validate(command).Select(static error => error.FieldErrors.ShouldNotBeNull().Single().Key);
}
