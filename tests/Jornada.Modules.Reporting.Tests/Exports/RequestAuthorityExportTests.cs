using Jornada.Application.Authorization;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// What the request of an authority export decides without the database (BLK-F1-029 part 29e): the shape of the body, the template it goes with (RN-242:
/// the one in force or an earlier one) and what <c>FiltersJson</c> keeps.
/// </summary>
public sealed class RequestAuthorityExportTests
{
    private static readonly AuthorityExportTemplateChoice InForce = new(Guid.CreateVersion7(), "STPS-2027", 2, new LocalDate(2027, 6, 1), null, InForce: true);

    private static readonly AuthorityExportTemplateChoice Earlier = new(Guid.CreateVersion7(), "STPS-2027", 1, new LocalDate(2027, 1, 1), new LocalDate(2027, 6, 1), false);

    private static readonly AuthorityExportTemplateChoice Own = new(Guid.CreateVersion7(), "JORNADA-PROPIA", 1, new LocalDate(1970, 1, 1), null, false);

    private static readonly AuthorityExportTemplateChoice[] Choices = [InForce, Earlier, Own];

    private static readonly AuthorityExportDraft Valid = new(
        Guid.CreateVersion7(), null, null, "2027-01-01", "2027-06-30", null, "Inspection", "Orden STPS/123/2027", null, null);

    [Fact]
    public void A_request_needs_its_employer_and_its_dates_written_as_the_API_writes_them()
    {
        Validate(Valid).ShouldBeEmpty();
        Validate(Valid with { EmployerId = null, From = null, To = "30/06/2027" }).ShouldBe(["employerId", "from", "to"]);
        Validate(Valid with { From = "2027-1-1", To = "2027-02-30" }).ShouldBe(["from", "to"], "not padded, a day that does not exist");
    }

    [Fact]
    public void A_template_named_has_a_code_and_a_version_from_one()
    {
        Validate(Valid with { Template = new("STPS-2027", 1) }).ShouldBeEmpty();
        Validate(Valid with { Template = new("STPS-2027", null) }).ShouldBeEmpty("the newest of that code");
        Validate(Valid with { Template = new(" ", 0) }).ShouldBe(["template.code", "template.version"]);
        Validate(Valid with { Template = new(new string('A', 65), 1) }).ShouldBe(["template.code"]);
    }

    [Fact]
    public void RN_242_without_a_template_the_one_in_force_and_with_one_that_version_or_an_earlier_one()
    {
        RequestAuthorityExportHandler.Template(Choices, null).ShouldBe(InForce);
        RequestAuthorityExportHandler.Template(Choices, new("STPS-2027", 1)).ShouldBe(Earlier);
        RequestAuthorityExportHandler.Template(Choices, new("STPS-2027", null)).ShouldBe(InForce, "the newest of the code");
        RequestAuthorityExportHandler.Template(Choices, new(" JORNADA-PROPIA ", 1)).ShouldBe(Own);
        RequestAuthorityExportHandler.Template(Choices, new("STPS-2027", 3)).ShouldBeNull("a version the catalogue does not offer today");
        RequestAuthorityExportHandler.Template(Choices, new("stps-2027", 2)).ShouldBeNull("the code is exact");
        RequestAuthorityExportHandler.Template([Earlier, Own], null).ShouldBeNull("nothing in force");
    }

    [Fact]
    public void The_filters_keep_identifiers_and_dates_only()
    {
        var employer = Guid.CreateVersion7();
        var site = Guid.CreateVersion7();
        var worker = Guid.CreateVersion7();
        var request = new AuthorityExportRequest(
            employer, [site], [worker], new LocalDate(2027, 1, 1), new LocalDate(2027, 6, 30), ExportReasonCode.Lawsuit, "Expediente 45/2027", true, false, "El juicio la pide");

        var filters = RequestAuthorityExportHandler.Filters(request).ToJsonString();

        filters.ShouldBe(
            $$$"""{"employerId":"{{{employer:D}}}","workSiteIds":["{{{site:D}}}"],"employeeIds":["{{{worker:D}}}"],"from":"2027-01-01","to":"2027-06-30","includeSensitive":{"coordinates":true,"selfies":false}}""");
        filters.ShouldNotContain("Expediente");
        filters.ShouldNotContain("juicio");
    }

    private static string[] Validate(AuthorityExportDraft draft) =>
        [
            .. new RequestAuthorityExportValidator()
                .Validate(new RequestAuthorityExportCommand(UserId.From(Guid.CreateVersion7()), EmployeeScope.WholeTenant, draft))
                .SelectMany(static error => error.FieldErrors!.Keys),
        ];
}
